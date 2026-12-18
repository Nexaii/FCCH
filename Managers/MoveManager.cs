using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FCCH.Models;
using FCCH.Common;
using FCCH.Localization;
using FCCH.Diagnostics;

namespace FCCH.Managers
{
    public unsafe class MoveManager : IDisposable
    {
        private readonly Configuration _configuration;
        private readonly ChestManager _chestManager;
        public Queue<MoveOperation> MoveQueue { get; private set; } = new();
        private readonly HashSet<(InventoryType, uint, InventoryType, uint, uint)> _queuedOps = new();

        public long LastActionMs { get; private set; }
        public bool IsProcessing => MoveQueue.Count > 0 || _inFlight.HasValue;
        public bool ProcessedThisFrame { get; private set; } = false;
        public bool SuppressCompletionSound { get; set; } = false;
        public bool SuppressBatchSummary { get; set; } = false;
        public int TotalQueued { get; private set; } = 0;
        public int CompletedCount { get; private set; } = 0;
        public int RefusedCount { get; private set; } = 0;
        public int SkippedByBlockCount { get; private set; } = 0;

        private (int Succeeded, int Total, int Refused, int Blocked, bool Suppressed, IReadOnlyList<uint> NotMoved)? _lastBatch;

        private const int RefusalThreshold = 5;
        private readonly Dictionary<InventoryType, int> _consecutiveRefusalsByTab = new();
        private readonly HashSet<InventoryType> _blockedTabs = new();

        public Common.RefusalWatch? RefusalWatcher { get; set; }
        private (MoveOperation Op, uint ItemId, int Quantity, DateTime SentUtc)? _inFlight;
        private readonly HashSet<(InventoryType, uint, InventoryType, uint, uint)> _retriedOps = new();
        private readonly List<uint> _notMoved = new();
#if DEBUG
        public int DropNextSends { get; set; }
#endif

        private delegate int InventoryManagerMoveItemDelegate(InventoryManager* manager, InventoryType srcInv, ushort srcSlot, InventoryType dstInv, ushort dstSlot, int quantity);
        private InventoryManagerMoveItemDelegate? _invManagerMoveItem;
        private const string InvManagerMoveItemSig = "48 89 5C 24 10 48 89 6C 24 18 56 57 41 55 41 56 41 57 48 83 EC 30 8D BA 60 F0 FF FF 45 0F BF E8 8D 82 FC EF FF FF 41 8B E9 44 8B FA 4C 8B F1";
        private const string ChestBusyCheckSig = "41 38 86 ?? ?? ?? ?? 74 ?? 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 8B C8 48 8B 10 FF 52 ?? 48 8B C8 BA 45 07 00 00";
        private const int BusyTimeoutMs = 10000;
        private int _chestBusyOffset;
        private long _busySinceMs;

        public MoveManager(Configuration config, ChestManager chestManager)
        {
            _configuration = config;
            _chestManager = chestManager;
            ResolveInvManagerMoveItem();
            ResolveChestBusyOffset();
        }

        private void ResolveInvManagerMoveItem()
        {
            try
            {
                if (Plugin.SigScanner.TryScanText(InvManagerMoveItemSig, out var ptr))
                {
                    _invManagerMoveItem = Marshal.GetDelegateForFunctionPointer<InventoryManagerMoveItemDelegate>(ptr);
                    Log.Info($"[MoveManager] InventoryManager_MoveItem resolved at 0x{ptr:X16}");
                }
                else
                {
                    Log.Warning("[MoveManager] InventoryManager_MoveItem signature mismatch.");
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[MoveManager] Failed to resolve InventoryManager_MoveItem.");
            }
        }

        private void ResolveChestBusyOffset()
        {
            if (!Plugin.SigScanner.TryScanText(ChestBusyCheckSig, out var hit))
            {
                Log.Warning("[MoveManager] Chest busy flag signature mismatch; chest moves can be refused (LogMessage 1861).");
                return;
            }

            var offset = *(int*)(hit + 3);
            if (offset <= 0 || offset >= sizeof(InventoryManager))
            {
                Log.Warning($"[MoveManager] Chest busy flag offset 0x{offset:X} is outside InventoryManager; chest moves can be refused (LogMessage 1861).");
                return;
            }

            _chestBusyOffset = offset;
            Log.Info($"[MoveManager] Chest busy flag at +0x{offset:X}");
        }

        public void Enqueue(MoveOperation op)
        {
            var key = (op.SrcInv, op.SrcSlot, op.DstInv, op.DstSlot, op.ItemId);
            if (_queuedOps.Contains(key)) return;
            _queuedOps.Add(key);
            MoveQueue.Enqueue(op);
            TotalQueued++;
        }

        public void Update()
        {
            ProcessedThisFrame = false;
            if (MoveQueue.Count == 0 && !_inFlight.HasValue) return;

            if (IsGameInventoryBusy())
            {
                if (_busySinceMs == 0) _busySinceMs = Environment.TickCount64;
                else if (Environment.TickCount64 - _busySinceMs > BusyTimeoutMs) StopStuckBatch();
                return;
            }

            _busySinceMs = 0;

            if (_inFlight is { } inFlight)
            {
                _inFlight = null;
                SettleInFlightMove(inFlight);
                return;
            }

            if (Environment.TickCount64 - LastActionMs < _configuration.MoveDelayInMs) return;
            ProcessNextMove();
        }

        private void SettleInFlightMove((MoveOperation Op, uint ItemId, int Quantity, DateTime SentUtc) inFlight)
        {
            var (op, itemId, quantity, sentUtc) = inFlight;
            var guardTab = GuardTabFor(op);

            var container = _chestManager.GetContainer(op.SrcInv);
            var slot = container == null ? null : container->GetInventorySlot((int)op.SrcSlot);

            if (slot == null)
            {
                DebugLog($"[Move/Check] Source {op.SrcInv}:{op.SrcSlot} unreadable; counted as moved.");
                CompletedCount++;
                NoteSuccess(guardTab);
            }
            else if (slot->ItemId != itemId || slot->Quantity != quantity)
            {
                CompletedCount++;
                NoteSuccess(guardTab);
            }
            else
            {
                var logId = RefusalWatcher != null && RefusalWatcher.ConsumeRefusalSince(sentUtc) ? RefusalWatcher.LastRefusalLogId : 0;
                var (cause, retry) = ClassifyMiss(logId);

                if (!retry)
                {
                    DebugLog($"[Move/Refused] LogMessage#{logId} on {guardTab} ({cause})");
                    CompletedCount++;
                    NoteRefusal(guardTab);
                }
                else if (_retriedOps.Add((op.SrcInv, op.SrcSlot, op.DstInv, op.DstSlot, op.ItemId)))
                {
                    DebugLog($"[Move/Retry] {op.Amount}x Item#{op.ItemId} ({cause})");
                    PushFront(op);
                }
                else
                {
                    DebugLog($"[Move/NotMoved] {op.Amount}x Item#{op.ItemId} ({cause})");
                    if (!_notMoved.Contains(op.ItemId)) _notMoved.Add(op.ItemId);
                }
            }

            EmitBatchSummaryIfDrained();
        }

        private static (string Cause, bool Retry) ClassifyMiss(uint logId) => logId switch
        {
            0 or 1860 => ("silent miss", true),
            1861 => ("busy", true),
            1873 or 1874 => ("another player", true),
            1869 or 1870 or 1871 or 3490 => ("known full", false),
            1862 or 1863 or 1865 or 1866 or 3145 or 4315 => ("not allowed", false),
            _ => ("no reason", true),
        };

        private void PushFront(MoveOperation op)
        {
            var rebuilt = new Queue<MoveOperation>(MoveQueue.Count + 1);
            rebuilt.Enqueue(op);
            while (MoveQueue.Count > 0)
                rebuilt.Enqueue(MoveQueue.Dequeue());
            MoveQueue = rebuilt;
        }

        private bool IsGameInventoryBusy()
        {
            var manager = InventoryManager.Instance();
            if (manager == null) return true;

            var ops = manager->PendingOperations;
            for (var i = 0; i < ops.Length; i++)
            {
                if (!ops[i].IsEmpty) return true;
            }

            return _chestBusyOffset > 0 && *((byte*)manager + _chestBusyOffset) != 0;
        }

        private void StopStuckBatch()
        {
            Clear();
            Chat.Warn(Loc.GameText(nameof(Strings.Chat_StoppedStuck)));
            Log.Warning("[MoveManager] Chest stayed busy for 10 s; batch stopped.");
        }

        private void ProcessNextMove()
        {
            if (MoveQueue.Count == 0) return;

            var op = MoveQueue.Dequeue();
            _queuedOps.Remove((op.SrcInv, op.SrcSlot, op.DstInv, op.DstSlot, op.ItemId));

            var guardTab = GuardTabFor(op);
            if (_blockedTabs.Contains(guardTab))
            {
                SkippedByBlockCount++;
                LastActionMs = Environment.TickCount64;
                EmitBatchSummaryIfDrained();
                return;
            }

            var invManager = InventoryManager.Instance();
            if (invManager == null)
            {
                EmitBatchSummaryIfDrained();
                return;
            }

            var srcContainer = invManager->GetInventoryContainer(op.SrcInv);
            var dstContainer = invManager->GetInventoryContainer(op.DstInv);

            if (srcContainer == null)
            {
                DebugLog($"[ExecuteMove] Source container {op.SrcInv} is null. Skipping.");
                EmitBatchSummaryIfDrained();
                return;
            }
            if (dstContainer == null && !(op.ItemId == 1 && op.IsNativeMove))
            {
                DebugLog($"[ExecuteMove] Destination container {op.DstInv} is null. Skipping.");
                EmitBatchSummaryIfDrained();
                return;
            }

            DebugLog($"{op.Amount}x Item#{op.ItemId} ({op.SrcInv}:{op.SrcSlot} -> {op.DstInv}:{op.DstSlot}) Native={op.IsNativeMove}");
            
            if (_configuration.LowerQualityOnDeposit && IsFCPage(op.DstInv) && !IsFCPage(op.SrcInv))
            {
                var container = invManager->GetInventoryContainer(op.SrcInv);
                if (container != null)
                {
                    var item = container->GetInventorySlot((int)op.SrcSlot);
                    if (item != null && (item->Flags & InventoryItem.ItemFlags.HighQuality) != 0)
                    {
                        AgentInventoryContext.Instance()->LowerItemQuality(item, op.SrcInv, (int)op.SrcSlot, 0);
                        DebugLog($"[LowerQuality] Item#{op.ItemId} lowered, re-queuing for next tick");
                        PushFront(op);
                        LastActionMs = Environment.TickCount64;
                        return;
                    }
                }
            }

            try
            {
                uint srcItemId = 0;
                var srcQuantity = 0;
                if (op.ItemId != 1)
                {
                    var srcSlotPtr = srcContainer->GetInventorySlot((int)op.SrcSlot);
                    if (srcSlotPtr == null || srcSlotPtr->ItemId == 0)
                    {
                        DebugLog($"[Skip] Source slot {op.SrcInv}:{op.SrcSlot} is empty or unavailable.");
                        EmitBatchSummaryIfDrained();
                        return;
                    }
                    srcItemId = srcSlotPtr->ItemId;
                    srcQuantity = srcSlotPtr->Quantity;
                }

                var checkedMove = _chestBusyOffset > 0 && !op.SortSwap && op.ItemId != 1;
                var sentUtc = DateTime.UtcNow;

#if DEBUG
                if (checkedMove && DropNextSends > 0)
                {
                    DropNextSends--;
                    DebugLog($"[Move/Dropped] {op.Amount}x Item#{op.ItemId} (dropnext)");
                }
                else if (!DispatchMove(invManager, op))
#else
                if (!DispatchMove(invManager, op))
#endif
                {
                    EmitBatchSummaryIfDrained();
                    return;
                }

                LastActionMs = Environment.TickCount64;
                ProcessedThisFrame = true;

                if (checkedMove)
                {
                    _inFlight = (op, srcItemId, srcQuantity, sentUtc);
                    return;
                }

                CompletedCount++;

                if (RefusalWatcher != null && RefusalWatcher.ConsumeRefusalSince(sentUtc))
                {
                    DebugLog($"[Move/Refused] LogMessage#{RefusalWatcher.LastRefusalLogId} on {guardTab}");
                    NoteRefusal(guardTab);
                }
                else
                {
                    NoteSuccess(guardTab);
                }
                EmitBatchSummaryIfDrained();
            }
            catch (Exception ex)
            {
                Log.Error(ex, $"[Move] Transaction aborted for Item#{op.ItemId}");
                DebugLog($"[Error] Move failed: {ex.Message}");
                EmitBatchSummaryIfDrained();
            }
        }

        private bool DispatchMove(InventoryManager* invManager, MoveOperation op)
        {
            if (op.SortSwap)
            {
                int swapRc = invManager->MoveItemSlot(op.SrcInv, (ushort)op.SrcSlot, op.DstInv, (ushort)op.DstSlot, true);
                DebugLog($"[Move/SortSwap] Item#{op.ItemId} ({op.SrcInv}:{op.SrcSlot} -> {op.DstInv}:{op.DstSlot}) rc={swapRc}");
                return true;
            }

            if (_invManagerMoveItem != null)
            {
                int rc = _invManagerMoveItem(invManager, op.SrcInv, (ushort)op.SrcSlot, op.DstInv, (ushort)op.DstSlot, (int)op.Amount);
                DebugLog($"[Move/InvMgr] {op.Amount}x Item#{op.ItemId} ({op.SrcInv}:{op.SrcSlot} -> {op.DstInv}:{op.DstSlot}) rc={rc}");
                return true;
            }

            if (op.IsNativeMove)
            {
                Log.Error($"[Move] Native delegate missing - refusing quantity move for Item#{op.ItemId}.");
                return false;
            }

            invManager->MoveItemSlot(op.SrcInv, (ushort)op.SrcSlot, op.DstInv, (ushort)op.DstSlot, true);
            DebugLog($"[Move/Slot-Fallback] Item#{op.ItemId} ({op.SrcInv}:{op.SrcSlot} -> {op.DstInv}:{op.DstSlot})");
            return true;
        }

        private bool IsFCPage(InventoryType type)
        {
            return type == InventoryType.FreeCompanyPage1 ||
                   type == InventoryType.FreeCompanyPage2 ||
                   type == InventoryType.FreeCompanyPage3 ||
                   type == InventoryType.FreeCompanyPage4 ||
                   type == InventoryType.FreeCompanyPage5 ||
                   type == InventoryType.FreeCompanyGil ||
                   type == InventoryType.FreeCompanyCrystals;
        }
        
        private void DebugLog(string msg) => Log.Debug(msg, "Move");
        
        public void Clear()
        {
            MoveQueue.Clear();
            _queuedOps.Clear();
            TotalQueued = 0;
            CompletedCount = 0;
            RefusedCount = 0;
            SkippedByBlockCount = 0;
            _consecutiveRefusalsByTab.Clear();
            _blockedTabs.Clear();
            _busySinceMs = 0;
            _inFlight = null;
            _retriedOps.Clear();
            _notMoved.Clear();
        }

        private static InventoryType GuardTabFor(in MoveOperation op)
        {
            return IsFCPageStatic(op.DstInv) ? op.DstInv : op.SrcInv;
        }

        private static bool IsFCPageStatic(InventoryType type)
        {
            return type == InventoryType.FreeCompanyPage1 ||
                   type == InventoryType.FreeCompanyPage2 ||
                   type == InventoryType.FreeCompanyPage3 ||
                   type == InventoryType.FreeCompanyPage4 ||
                   type == InventoryType.FreeCompanyPage5 ||
                   type == InventoryType.FreeCompanyGil ||
                   type == InventoryType.FreeCompanyCrystals;
        }

        private void BlockTabAndPrune(InventoryType tab)
        {
            if (!_blockedTabs.Add(tab)) return;
            Chat.Warn(Loc.GameFormat(nameof(Strings.Chat_StoppedRefusals), TabLabel(tab), RefusalThreshold));

            int dropped = 0;
            var kept = new Queue<MoveOperation>();
            while (MoveQueue.Count > 0)
            {
                var q = MoveQueue.Dequeue();
                if (GuardTabFor(q) == tab) { dropped++; _queuedOps.Remove((q.SrcInv, q.SrcSlot, q.DstInv, q.DstSlot, q.ItemId)); continue; }
                kept.Enqueue(q);
            }
            MoveQueue = kept;
            SkippedByBlockCount += dropped;
        }

        private static string TabLabel(InventoryType t) => t switch
        {
            >= InventoryType.FreeCompanyPage1 and <= InventoryType.FreeCompanyPage5
                => Loc.GameFormat(nameof(Strings.Org_Tab), (int)(t - InventoryType.FreeCompanyPage1) + 1),
            InventoryType.FreeCompanyCrystals => Loc.GameText(nameof(Strings.Settings_TabCrystals)),
            InventoryType.FreeCompanyGil => Loc.GameText(nameof(Strings.General_Gil)),
            _ => t.ToString(),
        };

        private void NoteSuccess(InventoryType tab)
        {
            if (_consecutiveRefusalsByTab.ContainsKey(tab)) _consecutiveRefusalsByTab[tab] = 0;
        }

        private void NoteRefusal(InventoryType tab)
        {
            RefusedCount++;
            int n = _consecutiveRefusalsByTab.TryGetValue(tab, out var v) ? v + 1 : 1;
            _consecutiveRefusalsByTab[tab] = n;
            if (n >= RefusalThreshold) BlockTabAndPrune(tab);
        }

        public (int Succeeded, int Total, int Refused, int Blocked, bool Suppressed, IReadOnlyList<uint> NotMoved)? TakeLastBatch()
        {
            var batch = _lastBatch;
            _lastBatch = null;
            return batch;
        }

        private void EmitBatchSummaryIfDrained()
        {
            if (MoveQueue.Count != 0 || _inFlight.HasValue) return;
            if (TotalQueued == 0) return;
            int succeeded = CompletedCount - RefusedCount;
            if (succeeded < 0) succeeded = 0;
            _lastBatch = (succeeded, TotalQueued, RefusedCount, SkippedByBlockCount, SuppressBatchSummary, _notMoved.ToArray());
            TotalQueued = 0;
            CompletedCount = 0;
            RefusedCount = 0;
            SkippedByBlockCount = 0;
            _retriedOps.Clear();
            _notMoved.Clear();
        }

        public void Dispose()
        {
            MoveQueue.Clear();
            _queuedOps.Clear();
            TotalQueued = 0;
            CompletedCount = 0;
            _invManagerMoveItem = null;
        }
    }
}
