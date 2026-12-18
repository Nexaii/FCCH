using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FCCH.Common;
using FCCH.Diagnostics;
using FCCH.Localization;

namespace FCCH.Managers.Organizer
{
    public class OrgService : IDisposable
    {
        private readonly OrgValidator _validator;
        private readonly OrgExecutor _executor;
        private readonly ChestManager _chestManager;
        private readonly MoveManager _moveManager;
        private readonly Configuration _config;
        private readonly Action<IEnumerable<InventoryType>> _onTabsRefreshRequested;
        private readonly Action<InventoryType> _onViewTabRequested;

        private bool _sortActive;
        private bool _sortDraining;
        private int _sortPass;
        private int _sortMoveTotal;
        private InventoryType _sortTab;
        private OrgSortOrder _sortOrder;
        private bool _sortDescending;
        private HashSet<OrgFilterCategory> _sortFilters = new();

        private bool _mergeActive;
        private bool _mergeDraining;
        private bool _mergeRechecked;
        private int _mergeMoveTotal;
        private InventoryType _mergeTab;

        private const int SortMaxPasses = 2;

        public bool IsSortRunning => _sortActive;
        public bool IsMergeRunning => _mergeActive;

        public OrgJobRequest CurrentRequest { get; private set; } = new();
        public OrgCheckResult? LastCheck { get; private set; }
        public OrgJobStatus JobStatus => _executor.Status;
        public string StatusMessage => _executor.StatusMessage;
        public int TotalMoves => _executor.TotalMoves;
        public int CompletedMoves => _executor.CompletedMoves;

        public event Action OnJobCompleted
        {
            add => _executor.OnJobCompleted += value;
            remove => _executor.OnJobCompleted -= value;
        }

        public OrgService(ChestManager chestManager, MoveManager moveManager, Configuration config, Action<IEnumerable<InventoryType>> onTabsRefreshRequested, Action<InventoryType> onViewTabRequested)
        {
            _chestManager = chestManager;
            _moveManager = moveManager;
            _config = config;
            _onTabsRefreshRequested = onTabsRefreshRequested;
            _onViewTabRequested = onViewTabRequested;
            _validator = new OrgValidator(chestManager, config);
            _executor = new OrgExecutor(chestManager, moveManager);
            _executor.OnJobCompleted += HandleJobCompleted;
        }

        public static bool IsItemPage(InventoryType tab)
            => tab >= InventoryType.FreeCompanyPage1 && tab <= InventoryType.FreeCompanyPage5;

        public bool CanSortTab(InventoryType tab)
            => IsItemPage(tab) && _chestManager.GetChestAccess(tab) == Constants.FCPermissions.FullAccess;

        public OrgCheckResult CheckSort(InventoryType tab, OrgSortOrder order, bool descending, HashSet<OrgFilterCategory> filters)
        {
            var result = new OrgCheckResult();

            if (!CanSortTab(tab))
            {
                result.StatusMessage = IsItemPage(tab) ? Strings.Org_NoModifyAccess : Strings.Org_SortItemTabsOnly;
                return result;
            }

            _chestManager.ScanFCChest();

            var slots = _chestManager.CachedItems.Where(x => x.Page == tab).ToList();
            var predicate = OrgFilters.GetMultiPredicate(filters);
            var filtered = slots.Where(predicate).ToList();

            result.StackCount = filtered.Count;
            result.PreviewItems = filtered
                .GroupBy(x => x.ItemId)
                .Select(g => new OrgPreviewItem
                {
                    ItemId = g.Key,
                    ItemName = GetItemName(g.Key),
                    CategoryName = OrgFilters.GetCategoryName(g.Key),
                    Quantity = (uint)g.Sum(x => x.Quantity),
                    WillMerge = g.Count() > 1,
                    IsSelected = true
                })
                .OrderBy(x => x.ItemName)
                .ToList();

            result.IsValid = filtered.Count > 0;
            result.StatusMessage = result.IsValid ? "Ready" : Strings.Org_NoMatch;
            LastCheck = result;
            return result;
        }

        public bool RunSort(InventoryType tab, OrgSortOrder order, bool descending, HashSet<OrgFilterCategory> filters)
        {
            if (!CanSortTab(tab))
            {
                Chat.Warn(IsItemPage(tab) ? Loc.GameText(nameof(Strings.Org_NoModifyAccess)) : Loc.GameText(nameof(Strings.Org_SortItemTabsOnly)));
                return false;
            }

            _chestManager.ScanFCChest();

            var moves = SortPlanner.Plan(tab, TabSlots(tab), order, descending, filters);
            if (moves.Count == 0)
            {
                Chat.Result(Loc.GameText(nameof(Strings.Chat_TabSorted)));
                return false;
            }

            if (moves.Count > SortPlanner.MoveCap)
            {
                Chat.Warn(Loc.GameFormat(nameof(Strings.Chat_SortAborted), moves.Count, SortPlanner.MoveCap));
                return false;
            }

            _moveManager.Clear();
            _moveManager.SuppressCompletionSound = true;
            _moveManager.SuppressBatchSummary = true;
            _onViewTabRequested(tab);

            _sortActive = true;
            _sortDraining = false;
            _sortPass = 1;
            _sortMoveTotal = moves.Count;
            _sortTab = tab;
            _sortOrder = order;
            _sortDescending = descending;
            _sortFilters = new HashSet<OrgFilterCategory>(filters);

            foreach (var move in moves)
                _moveManager.Enqueue(move);

            Log.Verbose($"Queued {moves.Count} sort moves.");
            return true;
        }

        public void UpdateSortWatch()
        {
            if (!_sortActive) return;

            if (_moveManager.IsProcessing)
            {
                _sortDraining = true;
                return;
            }

            if (!_sortDraining) return;

            _sortDraining = false;

            var moves = SortPlanner.Plan(_sortTab, TabSlots(_sortTab), _sortOrder, _sortDescending, _sortFilters);
            if (moves.Count == 0)
            {
                FinishSort(success: true);
                return;
            }

            if (_sortPass >= SortMaxPasses)
            {
                Chat.Warn(Loc.GameText(nameof(Strings.Chat_SortIncomplete)));
                FinishSort(success: false);
                return;
            }

            _sortPass++;
            _sortDraining = true;
            _sortMoveTotal += moves.Count;
            foreach (var move in moves)
                _moveManager.Enqueue(move);
        }

        public void CancelSort()
        {
            if (!_sortActive) return;
            _moveManager.Clear();
            FinishSort(success: false);
        }

        private void FinishSort(bool success)
        {
            _sortActive = false;
            _sortDraining = false;
            _moveManager.SuppressCompletionSound = false;
            _moveManager.SuppressBatchSummary = false;

            if (success)
            {
                Chat.Result(Loc.GameFormat(nameof(Strings.Chat_Sorted), GameTabName(_sortTab), _sortMoveTotal));
                Common.SoundHelper.PlayCompletionSound(_config);
                _onTabsRefreshRequested(new[] { _sortTab });
            }
        }

        public bool RunMerge(InventoryType tab)
        {
            if (!CanSortTab(tab))
            {
                Chat.Warn(IsItemPage(tab) ? Loc.GameText(nameof(Strings.Org_NoModifyAccess)) : Loc.GameText(nameof(Strings.Org_MergeItemTabsOnly)));
                return false;
            }

            _chestManager.ScanFCChest();

            var moves = SortPlanner.PlanMergeOnly(tab, TabSlots(tab));
            if (moves.Count == 0)
            {
                Chat.Result(Loc.GameText(nameof(Strings.Chat_StacksMerged)));
                return false;
            }

            if (moves.Count > SortPlanner.MoveCap)
            {
                Chat.Warn(Loc.GameFormat(nameof(Strings.Chat_MergeAborted), moves.Count, SortPlanner.MoveCap));
                return false;
            }

            _moveManager.Clear();
            _moveManager.SuppressCompletionSound = true;
            _moveManager.SuppressBatchSummary = true;
            _onViewTabRequested(tab);

            _mergeActive = true;
            _mergeDraining = false;
            _mergeRechecked = false;
            _mergeMoveTotal = moves.Count;
            _mergeTab = tab;

            foreach (var move in moves)
                _moveManager.Enqueue(move);

            Log.Verbose($"Queued {moves.Count} merge moves.");
            return true;
        }

        public void UpdateMergeWatch()
        {
            if (!_mergeActive) return;

            if (_moveManager.IsProcessing)
            {
                _mergeDraining = true;
                return;
            }

            if (!_mergeDraining) return;

            _mergeDraining = false;

            var moves = SortPlanner.PlanMergeOnly(_mergeTab, TabSlots(_mergeTab));
            if (moves.Count == 0)
            {
                FinishMerge(success: true);
                return;
            }

            if (_mergeRechecked)
            {
                Chat.Warn(Loc.GameText(nameof(Strings.Chat_MergeIncomplete)));
                FinishMerge(success: false);
                return;
            }

            _mergeRechecked = true;
            _mergeDraining = true;
            _mergeMoveTotal += moves.Count;
            foreach (var move in moves)
                _moveManager.Enqueue(move);
        }

        public void CancelMerge()
        {
            if (!_mergeActive) return;
            _moveManager.Clear();
            FinishMerge(success: false);
        }

        private void FinishMerge(bool success)
        {
            _mergeActive = false;
            _mergeDraining = false;
            _moveManager.SuppressCompletionSound = false;
            _moveManager.SuppressBatchSummary = false;

            if (success)
            {
                Chat.Result(Loc.GameFormat(nameof(Strings.Chat_Merged), GameTabName(_mergeTab), _mergeMoveTotal));
                Common.SoundHelper.PlayCompletionSound(_config);
                _onTabsRefreshRequested(new[] { _mergeTab });
            }
        }

        private List<ChestManager.ScannedSlot> TabSlots(InventoryType tab)
            => _chestManager.CachedItems.Where(x => x.Page == tab).ToList();

        private static string GetItemName(uint itemId) => Common.ItemNames.Get(itemId);

        private void HandleJobCompleted()
        {
            DebugLog("Job completed. Refreshing affected tabs.");
            var moved = LastCheck?.DepositMoves?.Count ?? 0;
            Chat.Result(moved > 0
                ? Loc.GameFormat(nameof(Strings.Chat_OrgMoved), moved, GameTabName(CurrentRequest.DestTab))
                : Loc.GameText(nameof(Strings.Chat_OrgCompleted)));
            LastCheck = null;
            _onTabsRefreshRequested(new[] { CurrentRequest.SourceTab, CurrentRequest.DestTab });
            Common.SoundHelper.PlayCompletionSound(_config);
        }

        private void DebugLog(string msg) => Log.Debug(msg, "Organizer");

        public OrgCheckResult Check()
        {
            DebugLog($"Check: {CurrentRequest.Mode} from {CurrentRequest.SourceTab} to {CurrentRequest.DestTab}, Filters={CurrentRequest.Filters.Count}");
            _chestManager.ScanFCChest();
            LastCheck = _validator.Check(CurrentRequest);
            DebugLog($"CheckResult: Valid={LastCheck.IsValid}, Items={LastCheck.PreviewItems.Count}, WithdrawMoves={LastCheck.WithdrawMoves?.Count ?? 0}, DepositMoves={LastCheck.DepositMoves?.Count ?? 0}");
            if (!LastCheck.IsValid)
                DebugLog($"CheckFailed: {LastCheck.StatusMessage}");
            return LastCheck;
        }

        public bool Run()
        {
            DebugLog("Run() called");
            if (LastCheck == null || !LastCheck.IsValid)
            {
                DebugLog("No valid check, re-checking...");
                LastCheck = Check();
            }

            if (!LastCheck.IsValid)
            {
                DebugLog($"Run aborted: {LastCheck.StatusMessage}");
                return false;
            }

            DebugLog($"Starting executor with {LastCheck.WithdrawMoves?.Count ?? 0} withdraws, {LastCheck.DepositMoves?.Count ?? 0} deposits");
            var started = _executor.StartJob(LastCheck);
            if (started)
            {
                var view = IsItemPage(CurrentRequest.DestTab) ? CurrentRequest.DestTab
                    : IsItemPage(CurrentRequest.SourceTab) ? CurrentRequest.SourceTab
                    : InventoryType.Invalid;
                if (view != InventoryType.Invalid)
                    _onViewTabRequested(view);
            }
            return started;
        }

        public void Cancel()
        {
            DebugLog("Job cancelled by user");
            _executor.Cancel();
        }

        public void AbortForClosedChest()
        {
            DebugLog("Job aborted because chest closed");
            _executor.Cancel();
            if (_sortActive) FinishSort(success: false);
            if (_mergeActive) FinishMerge(success: false);
            LastCheck = null;
        }

        public void Update()
        {
            _executor.Update();
        }

        public void Reset()
        {
            _executor.Reset();
            LastCheck = null;
        }

        private static readonly Loc.Cached<int>[] TabNames = [new(), new(), new(), new(), new()];

        private static string GameTabName(InventoryType page)
            => Loc.GameFormat(nameof(Strings.Org_Tab), (int)(page - InventoryType.FreeCompanyPage1) + 1);

        public static string GetTabDisplayName(InventoryType type)
        {
            if (type == InventoryType.Inventory1)
                return Strings.Org_PlayerInventory;

            int index = (int)(type - InventoryType.FreeCompanyPage1);
            return TabNames[index].Get(nameof(Strings.Org_Tab), index + 1);
        }

        public static InventoryType[] GetAvailableTabs()
        {
            return new[]
            {
                InventoryType.Inventory1,
                InventoryType.FreeCompanyPage1,
                InventoryType.FreeCompanyPage2,
                InventoryType.FreeCompanyPage3,
                InventoryType.FreeCompanyPage4,
                InventoryType.FreeCompanyPage5
            };
        }

        public void Dispose()
        {
            try { _executor.Cancel(); } catch (Exception ex) { Log.Error(ex, "[OrgService] Executor cancel during dispose threw."); }
            if (_sortActive) FinishSort(success: false);
            if (_mergeActive) FinishMerge(success: false);
            _executor.OnJobCompleted -= HandleJobCompleted;
            LastCheck = null;
        }
    }
}
