using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FCCH.Common;
using FCCH.Models;
using FCCH.Diagnostics;
using FCCH.Localization;
using static FCCH.Common.ItemHelper;

namespace FCCH.Managers.Organizer
{
    public unsafe class OrgExecutor
    {
        private enum ExecutorState
        {
            Idle,
            Withdrawing,
            WaitingForSort,
            Depositing,
            WaitingForScan,
            Verifying,
            Completed,
            Failed
        }

        private readonly ChestManager _chestManager;
        private readonly MoveManager _moveManager;

        private ExecutorState _state = ExecutorState.Idle;
        private OrgCheckResult? _currentJob;
        private int _withdrawIndex;
        private int _depositIndex;
        private long _lastMoveMs;
        private long _scanWaitStartMs;
        private long _sortWaitStartMs;
        private const int MoveDelayMs = 150;
        private const int ScanWaitMs = 1500;
        private const int SortWaitMs = 750;

        private InventoryType _lastSrcInv;
        private uint _lastSrcSlot;
        private uint _lastSrcItemId;
        private uint _lastSrcOriginalQty;
        private uint _lastMovedQty;

        private (ExecutorState State, int WithdrawIndex, int DepositIndex)? _lastLoggedTick;
        private (InventoryType Type, uint Slot, uint Quantity)? _lastLoggedGhost;

        public OrgJobStatus Status => _state switch
        {
            ExecutorState.Idle => OrgJobStatus.Idle,
            ExecutorState.Completed => OrgJobStatus.Completed,
            ExecutorState.Failed => OrgJobStatus.Failed,
            _ => OrgJobStatus.Running
        };

        public string StatusMessage { get; private set; } = "";
        public int TotalMoves => (_currentJob?.WithdrawMoves?.Count ?? 0) + (_currentJob?.DepositMoves?.Count ?? 0);
        public int CompletedMoves => _withdrawIndex + _depositIndex;

        public event Action? OnJobCompleted;

        public OrgExecutor(ChestManager chestManager, MoveManager moveManager)
        {
            _chestManager = chestManager;
            _moveManager = moveManager;
        }

        private void DebugLog(string msg) => Log.Debug(msg, "OrgExecutor");

        public bool StartJob(OrgCheckResult checkResult)
        {
            DebugLog($"StartJob called. CurrentState={_state}");
            if (_state != ExecutorState.Idle && _state != ExecutorState.Completed && _state != ExecutorState.Failed)
            {
                StatusMessage = Strings.Org_JobRunning;
                DebugLog($"StartJob rejected: {StatusMessage}");
                return false;
            }

            if (!checkResult.IsValid)
            {
                StatusMessage = Loc.Format(nameof(Strings.Org_CheckInvalid), checkResult.StatusMessage);
                return false;
            }

            _currentJob = checkResult;
            _withdrawIndex = 0;
            _depositIndex = 0;
            _state = ExecutorState.Withdrawing;
            _lastMoveMs = 0;
            _moveManager.SuppressCompletionSound = true;
            _moveManager.SuppressBatchSummary = true;

            _lastSrcInv = InventoryType.Invalid;
            _lastSrcSlot = 0;
            _lastSrcItemId = 0;
            _lastSrcOriginalQty = 0;
            _lastMovedQty = 0;
            _lastLoggedTick = null;
            _lastLoggedGhost = null;

            StatusMessage = "Starting job...";
            DebugLog($"Job started. Withdraws={_currentJob.WithdrawMoves?.Count ?? 0}, Deposits={_currentJob.DepositMoves?.Count ?? 0}");

            return true;
        }

        public void Cancel()
        {
            if (_state == ExecutorState.Idle) return;

            _state = ExecutorState.Idle;
            _moveManager.Clear();
            _moveManager.SuppressCompletionSound = false;
            _moveManager.SuppressBatchSummary = false;
            StatusMessage = "Job cancelled.";
        }

        public void Update()
        {
            if (_state == ExecutorState.Idle || _state == ExecutorState.Completed || _state == ExecutorState.Failed)
                return;

            var addon = Common.ChestAddon.GetOpen();
            if (addon == null)
            {
                _state = ExecutorState.Failed;
                StatusMessage = Strings.Org_ChestClosed;
                DebugLog("FAILED: FC Chest closed unexpectedly.");
                return;
            }

            if (Environment.TickCount64 - _lastMoveMs < MoveDelayMs)
            {
                return;
            }

            if (_moveManager.IsProcessing)
            {
                return;
            }

            var tick = (_state, _withdrawIndex, _depositIndex);
            if (_lastLoggedTick != tick)
            {
                _lastLoggedTick = tick;
                DebugLog($"Update tick: State={_state}, WithdrawIdx={_withdrawIndex}, DepositIdx={_depositIndex}");
            }

            switch (_state)
            {
                case ExecutorState.Withdrawing:
                    ProcessWithdraw();
                    break;
                case ExecutorState.WaitingForSort:
                    ProcessSort();
                    break;
                case ExecutorState.Depositing:
                    ProcessDeposit();
                    break;
                case ExecutorState.WaitingForScan:
                    ProcessScanWait();
                    break;
                case ExecutorState.Verifying:
                    ProcessVerify();
                    break;
            }
        }

        private void ProcessWithdraw()
        {
            if (_currentJob?.WithdrawMoves == null || _withdrawIndex >= _currentJob.WithdrawMoves.Count)
            {
                StatusMessage = "Withdraw complete. Waiting for player to sort inventory...";
                DebugLog($"Withdraw phase complete. {_withdrawIndex} moves processed.");
                _state = ExecutorState.WaitingForSort;
                _sortWaitStartMs = Environment.TickCount64;
                return;
            }

            var move = _currentJob.WithdrawMoves[_withdrawIndex];
            StatusMessage = $"Withdrawing {_withdrawIndex + 1}/{_currentJob.WithdrawMoves.Count}";
            DebugLog($"Withdraw[{_withdrawIndex}]: Item#{move.ItemId} x{move.Amount} from {move.SrcInv}:{move.SrcSlot}");

            _moveManager.Enqueue(move);
            _withdrawIndex++;
            _lastMoveMs = Environment.TickCount64;
        }

        private void ProcessSort()
        {
            if (Environment.TickCount64 - _sortWaitStartMs < SortWaitMs) return;

            DebugLog("Transitioning to Deposit phase.");
            _state = ExecutorState.Depositing;
            StatusMessage = "Beginning deposit phase...";
        }

        private void ProcessDeposit()
        {
            if (_currentJob?.DepositMoves == null || _depositIndex >= _currentJob.DepositMoves.Count)
            {
                _state = ExecutorState.WaitingForScan;
                _scanWaitStartMs = Environment.TickCount64;
                StatusMessage = "Waiting for sync...";
                DebugLog($"Deposit complete. Transitioning to WaitingForScan.");
                return;
            }

            var move = _currentJob.DepositMoves[_depositIndex];
            StatusMessage = $"Depositing {_depositIndex + 1}/{_currentJob.DepositMoves.Count}";

            var types = new[]
            {
                InventoryType.Inventory1,
                InventoryType.Inventory2,
                InventoryType.Inventory3,
                InventoryType.Inventory4
            };

            var actualMove = FindActualPlayerSlot(move.ItemId, move.Amount, types);
            if (actualMove.HasValue)
            {
                DebugLog($"Deposit[{_depositIndex}]: Item#{move.ItemId} x{move.Amount} from {actualMove.Value.Type}:{actualMove.Value.Slot} to {move.DstInv}:{move.DstSlot}");
                
                _lastSrcInv = actualMove.Value.Type;
                _lastSrcSlot = actualMove.Value.Slot;
                _lastSrcItemId = move.ItemId;
                _lastMovedQty = move.Amount;
                var container = _chestManager.GetContainer(_lastSrcInv);
                if (container != null)
                {
                    var item = ResolveItem(container->GetInventorySlot((int)_lastSrcSlot));
                    if (item != null) _lastSrcOriginalQty = (uint)item->Quantity;
                }

                var correctedMove = new MoveOperation
                {
                    SrcInv = actualMove.Value.Type,
                    SrcSlot = actualMove.Value.Slot,
                    DstInv = move.DstInv,
                    DstSlot = move.DstSlot,
                    ItemId = move.ItemId,
                    Amount = move.Amount,
                    IsNativeMove = true
                };
                _moveManager.Enqueue(correctedMove);
            }
            else
            {
                DebugLog($"Deposit[{_depositIndex}] FAILED: Could not find Item#{move.ItemId} x{move.Amount} in player inventory.");
                StatusMessage = $"Could not find Item#{move.ItemId} in player inventory.";
            }

            _depositIndex++;
            _lastMoveMs = Environment.TickCount64;
        }

        private (InventoryType Type, uint Slot)? FindActualPlayerSlot(uint itemId, uint requiredAmount, InventoryType[] types)
        {
            bool IsGhost(InventoryType type, uint slot, uint currentQty)
            {
                if (type == _lastSrcInv && slot == _lastSrcSlot && itemId == _lastSrcItemId)
                {
                    if (_lastMovedQty >= _lastSrcOriginalQty && currentQty == _lastSrcOriginalQty)
                    {
                        var ghost = (type, slot, currentQty);
                        if (_lastLoggedGhost != ghost)
                        {
                            _lastLoggedGhost = ghost;
                            DebugLog($"Ignoring Ghost Slot {type}:{slot} (Qty {currentQty}). Waiting for memory update.");
                        }
                        return true;
                    }
                }
                return false;
            }

            foreach (var type in types)
            {
                var container = _chestManager.GetContainer(type);
                if (container == null) continue;

                for (uint i = 0; i < container->Size; i++)
                {
                    var item = ResolveItem(container->GetInventorySlot((int)i));
                    if (item != null && item->ItemId == itemId && item->Quantity == requiredAmount)
                    {
                        if (!IsGhost(type, i, (uint)item->Quantity)) return (type, i);
                    }
                }
            }

            foreach (var type in types)
            {
                var container = _chestManager.GetContainer(type);
                if (container == null) continue;

                for (uint i = 0; i < container->Size; i++)
                {
                    var item = ResolveItem(container->GetInventorySlot((int)i));
                    if (item != null && item->ItemId == itemId && item->Quantity > requiredAmount)
                    {
                        if (!IsGhost(type, i, (uint)item->Quantity)) return (type, i);
                    }
                }
            }

            foreach (var type in types)
            {
                var container = _chestManager.GetContainer(type);
                if (container == null) continue;

                for (uint i = 0; i < container->Size; i++)
                {
                    var item = ResolveItem(container->GetInventorySlot((int)i));
                    if (item != null && item->ItemId == itemId && item->Quantity > 0)
                    {
                       if (!IsGhost(type, i, (uint)item->Quantity)) return (type, i);
                    }
                }
            }
            return null;
        }

        private void ProcessScanWait()
        {
            if (Environment.TickCount64 - _scanWaitStartMs >= ScanWaitMs)
            {
                _chestManager.ScanFCChest();
                _state = ExecutorState.Verifying;
                StatusMessage = "Verifying...";
                DebugLog("Scan wait complete. Transitioning to Verifying.");
            }
        }

        private void ProcessVerify()
        {
            if (_currentJob?.ExpectedCounts == null || _currentJob.ExpectedCounts.Count == 0)
            {
                _state = ExecutorState.Completed;
                StatusMessage = "Job completed successfully.";
                DebugLog("No expected counts to verify. Job COMPLETED.");
                _moveManager.SuppressCompletionSound = false;
                _moveManager.SuppressBatchSummary = false;
                OnJobCompleted?.Invoke();
                return;
            }

            var depositMoves = _currentJob.DepositMoves;
            var destTab = (depositMoves != null && depositMoves.Count > 0) ? depositMoves[0].DstInv : InventoryType.Invalid;
            var destItems = _chestManager.CachedItems
                .Where(x => x.Page == destTab)
                .ToList();

            var actualCounts = new Dictionary<uint, uint>();
            foreach (var slot in destItems)
            {
                if (actualCounts.ContainsKey(slot.ItemId))
                    actualCounts[slot.ItemId] += slot.Quantity;
                else
                    actualCounts[slot.ItemId] = slot.Quantity;
            }

            var mismatches = new List<(uint ItemId, uint Expected, uint Actual)>();
            foreach (var expected in _currentJob.ExpectedCounts)
            {
                uint actual = actualCounts.TryGetValue(expected.Key, out var val) ? val : 0;
                if (actual < expected.Value - 1)
                {
                    mismatches.Add((expected.Key, expected.Value, actual));
                }
            }

            if (mismatches.Count > 0)
            {
                _state = ExecutorState.Failed;
                var first = mismatches[0];
                StatusMessage = Loc.Format(nameof(Strings.Org_VerifyFailed), first.ItemId, first.Expected, first.Actual);
                DebugLog($"Verification FAILED. Mismatches: {string.Join(", ", mismatches.Select(m => $"Item#{m.ItemId}: expected {m.Expected}, found {m.Actual}"))}");
                _moveManager.SuppressCompletionSound = false;
                _moveManager.SuppressBatchSummary = false;
            }
            else
            {
                _state = ExecutorState.Completed;
                StatusMessage = "Job completed successfully.";
                DebugLog($"Verification passed. Job COMPLETED.");
                _moveManager.SuppressCompletionSound = false;
                _moveManager.SuppressBatchSummary = false;
                OnJobCompleted?.Invoke();
            }
        }

        public void Reset()
        {
            _state = ExecutorState.Idle;
            _currentJob = null;
            _withdrawIndex = 0;
            _depositIndex = 0;
            StatusMessage = "";
        }
    }
}
