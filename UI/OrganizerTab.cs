using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FCCH.Managers;
using FCCH.Managers.Organizer;
using FCCH.Common;
using FCCH.Diagnostics;
using FCCH.Localization;

namespace FCCH.UI
{
    public class OrganizerTab : IDisposable
    {
        private readonly OrgService _service;
        private readonly Configuration _config;
        private readonly ChestHelper _helper;

        private int _selectedModeIndex = 0;
        private int _selectedSourceIndex = 1;
        private int _selectedDestIndex = 2;
        private HashSet<OrgFilterCategory> _selectedFilters = new() { OrgFilterCategory.AllItems };
        private int _selectedSortIndex = 0;
        private bool _sortDescending = false;
        private bool _wasChestOpen = false;
        private int _chestClosedFrames = 0;
        private const int ChestCloseThreshold = 3;
        private readonly Loc.Cached<string> _includeTooltip = new();
        private readonly Loc.Cached<int> _previewHeader = new();
        private readonly Loc.Cached<int, int> _runningStatus = new();
        private readonly Loc.Cached<string> _messageStatus = new();
        private readonly Loc.Cached<int> _readyStatus = new();
        private readonly Loc.Cached<int> _playerSlots = new();
        private readonly Loc.Cached<int> _destSlots = new();

        public OrganizerTab(OrgService service, Configuration config, ChestHelper helper)
        {
            _service = service;
            _config = config;
            _helper = helper;
            SyncRequestFromUI();
        }

        private void SyncRequestFromUI()
        {
            var tabs = OrgService.GetAvailableTabs();
            _service.CurrentRequest.Mode = _selectedModeIndex switch
            {
                0 => OrgOperationMode.Move,
                _ => OrgOperationMode.Sort
            };
            _service.CurrentRequest.SourceTab = tabs[_selectedSourceIndex];

            if (_service.CurrentRequest.Mode == OrgOperationMode.Sort)
                _service.CurrentRequest.DestTab = tabs[_selectedSourceIndex];
            else
                _service.CurrentRequest.DestTab = tabs[_selectedDestIndex];

            _service.CurrentRequest.Filters = new HashSet<OrgFilterCategory>(_selectedFilters);
            _service.CurrentRequest.SortOrder = Enum.GetValues<OrgSortOrder>()[_selectedSortIndex];
            _service.CurrentRequest.SortDescending = _sortDescending;
        }

        public void Draw()
        {
            var tabs = OrgService.GetAvailableTabs();
            var filterCategories = Enum.GetValues<OrgFilterCategory>();
            var sortOrders = Enum.GetValues<OrgSortOrder>();
            var check = _service.LastCheck;
            var status = _service.JobStatus;
            var style = ImGui.GetStyle();

            bool isMove = _selectedModeIndex == 0;
            bool isSort = _selectedModeIndex == 1;

            if (_selectedSourceIndex == 0)
            {
                _selectedSourceIndex = 1;
                if (_selectedDestIndex == 1) _selectedDestIndex = 2;
            }

            float footerHeight = ImGui.GetFrameHeight() * 2 + style.ItemSpacing.Y;

            float previewHeight = ImGui.GetContentRegionAvail().Y * 0.37f;
            if (previewHeight < 100) previewHeight = 100;

            float settingsHeight = ImGui.GetContentRegionAvail().Y - footerHeight - previewHeight - style.ItemSpacing.Y * 2;

            if (ImGui.BeginChild("SettingsPane", new Vector2(0, settingsHeight), true))
            {
                if (ImGui.BeginTable("ModeTable", 2, ImGuiTableFlags.None))
                {
                    ImGui.TableSetupColumn("Col1", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("Col2", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableNextRow();

                    ImGui.TableNextColumn();
                    Vector4 moveBg = isMove ? style.Colors[(int)ImGuiCol.TabActive] : style.Colors[(int)ImGuiCol.FrameBg];
                    ImGui.PushStyleColor(ImGuiCol.Button, moveBg);
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, style.Colors[(int)ImGuiCol.TabHovered]);
                    if (status == OrgJobStatus.Running) ImGui.BeginDisabled();
                    if (ImGui.Button($"{Strings.Org_Move}##move", new Vector2(-1, 30)))
                    {
                        _selectedModeIndex = 0;
                        SyncAndInvalidate();
                    }
                    if (status == OrgJobStatus.Running) ImGui.EndDisabled();
                    ImGui.PopStyleColor(2);
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) TextFit.ShowTooltip(status == OrgJobStatus.Running ? Strings.Org_InProgress : Strings.Org_MoveHelp);

                    ImGui.TableNextColumn();
                    Vector4 sortBg = isSort ? style.Colors[(int)ImGuiCol.TabActive] : style.Colors[(int)ImGuiCol.FrameBg];
                    ImGui.PushStyleColor(ImGuiCol.Button, sortBg);
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, style.Colors[(int)ImGuiCol.TabHovered]);
                    if (status == OrgJobStatus.Running) ImGui.BeginDisabled();
                    if (ImGui.Button($"{Strings.Org_Sort}##sort", new Vector2(-1, 30)))
                    {
                        _selectedModeIndex = 1;
                        SyncAndInvalidate();
                    }
                    if (status == OrgJobStatus.Running) ImGui.EndDisabled();
                    ImGui.PopStyleColor(2);
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) TextFit.ShowTooltip(status == OrgJobStatus.Running ? Strings.Org_InProgress : Strings.Org_SortHelp);

                    ImGui.EndTable();
                }

                ImGui.Spacing();

                ImGui.SetNextItemOpen(true, ImGuiCond.Always);
                ImGui.CollapsingHeader($"{Strings.Org_TransferSettings}###{nameof(Strings.Org_TransferSettings)}", ImGuiTreeNodeFlags.Leaf);
                if (ImGui.BeginTable("TransferTable", 4, ImGuiTableFlags.None))
                {
                    float firstLabelWidth = Math.Max(ImGui.CalcTextSize(Strings.Org_TabLabel).X, ImGui.CalcTextSize(Strings.Org_From).X);
                    ImGui.TableSetupColumn("L1", ImGuiTableColumnFlags.WidthFixed, Math.Max(50, firstLabelWidth));
                    ImGui.TableSetupColumn("D1", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("L2", ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Org_To, 30));
                    ImGui.TableSetupColumn("D2", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableNextRow();

                    if (isSort)
                    {
                        ImGui.TableNextColumn();
                        ImGui.AlignTextToFramePadding();
                        ImGui.TextUnformatted(Strings.Org_TabLabel);
                        ImGui.TableNextColumn();
                        ImGui.SetNextItemWidth(-1);
                        if (ImGui.BeginCombo("##TargetTab", OrgService.GetTabDisplayName(tabs[_selectedSourceIndex])))
                        {
                            for (int i = 1; i < tabs.Length; i++)
                            {
                                if (ImGui.Selectable(OrgService.GetTabDisplayName(tabs[i]), i == _selectedSourceIndex))
                                {
                                    _selectedSourceIndex = i;
                                    _selectedDestIndex = i;
                                    SyncAndInvalidate();
                                }
                            }
                            ImGui.EndCombo();
                        }
                        if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Org_TabHelp);
                        ImGui.TableNextColumn();
                        ImGui.TableNextColumn();
                    }
                    else
                    {
                        ImGui.TableNextColumn();
                        ImGui.AlignTextToFramePadding();
                        ImGui.TextUnformatted(Strings.Org_From);
                        ImGui.TableNextColumn();
                        ImGui.SetNextItemWidth(-1);
                        if (ImGui.BeginCombo("##FromTab", OrgService.GetTabDisplayName(tabs[_selectedSourceIndex])))
                        {
                            for (int i = 1; i < tabs.Length; i++)
                            {
                                if (ImGui.Selectable(OrgService.GetTabDisplayName(tabs[i]), i == _selectedSourceIndex))
                                {
                                    _selectedSourceIndex = i;
                                    if (_selectedDestIndex == _selectedSourceIndex)
                                    {
                                        for (int j = 1; j < tabs.Length; j++)
                                        {
                                            if (j != _selectedSourceIndex)
                                            {
                                                _selectedDestIndex = j;
                                                break;
                                            }
                                        }
                                    }
                                    SyncAndInvalidate();
                                }
                            }
                            ImGui.EndCombo();
                        }
                        if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Org_FromHelp);

                        ImGui.TableNextColumn();
                        ImGui.AlignTextToFramePadding();
                        ImGui.TextUnformatted(Strings.Org_To);
                        ImGui.TableNextColumn();
                        ImGui.SetNextItemWidth(-1);
                        if (ImGui.BeginCombo("##ToTab", OrgService.GetTabDisplayName(tabs[_selectedDestIndex])))
                        {
                            for (int i = 1; i < tabs.Length; i++)
                            {
                                bool isSource = (i == _selectedSourceIndex);
                                if (isSource) ImGui.BeginDisabled();
                                if (ImGui.Selectable(OrgService.GetTabDisplayName(tabs[i]), i == _selectedDestIndex))
                                {
                                    _selectedDestIndex = i;
                                    SyncAndInvalidate();
                                }
                                if (isSource) ImGui.EndDisabled();
                            }
                            ImGui.EndCombo();
                        }
                        if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Org_ToHelp);
                    }
                    ImGui.EndTable();
                }

                ImGui.Spacing();

                ImGui.SetNextItemOpen(true, ImGuiCond.Always);
                ImGui.CollapsingHeader($"{Strings.Org_Filter}###{nameof(Strings.Org_Filter)}", ImGuiTreeNodeFlags.Leaf);
                
                var sortedCategories = new List<OrgFilterCategory> { OrgFilterCategory.AllItems };
                var otherCats = filterCategories.Where(c => c != OrgFilterCategory.AllItems).OrderBy(c => GetFilterShortName(c)).ToList();
                sortedCategories.AddRange(otherCats);

                if (ImGui.BeginTable("FilterGrid", 4, ImGuiTableFlags.None))
                {
                    ImGui.TableSetupColumn("C1", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("C2", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("C3", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("C4", ImGuiTableColumnFlags.WidthStretch);

                    for (int i = 0; i < sortedCategories.Count; i++)
                    {
                        if (i % 4 == 0) ImGui.TableNextRow();
                        ImGui.TableNextColumn();

                        var cat = sortedCategories[i];
                        bool isChecked = _selectedFilters.Contains(cat);
                        string label = GetFilterShortName(cat);

                        if (ImGui.Checkbox($"{label}##F{i}", ref isChecked))
                        {
                            if (cat == OrgFilterCategory.AllItems)
                            {
                                _selectedFilters.Clear();
                                _selectedFilters.Add(OrgFilterCategory.AllItems);
                            }
                            else
                            {
                                if (isChecked)
                                {
                                    _selectedFilters.Remove(OrgFilterCategory.AllItems);
                                    _selectedFilters.Add(cat);
                                }
                                else
                                {
                                    _selectedFilters.Remove(cat);
                                }
                                if (_selectedFilters.Count == 0) _selectedFilters.Add(OrgFilterCategory.AllItems);
                            }
                            SyncAndInvalidate();
                        }
                        if (ImGui.IsItemHovered()) TextFit.ShowTooltip(_includeTooltip.Get(nameof(Strings.Org_Include), label));
                    }
                    ImGui.EndTable();
                }

                ImGui.Spacing();

                ImGui.SetNextItemOpen(true, ImGuiCond.Always);
                ImGui.CollapsingHeader($"{Strings.Org_SortOrder}###{nameof(Strings.Org_SortOrder)}", ImGuiTreeNodeFlags.Leaf);

                var sortOptions = new[] {
                    (Value: OrgSortOrder.ByCategory, Label: Strings.Org_SortCategory),
                    (Value: OrgSortOrder.ById, Label: Strings.Org_SortId),
                    (Value: OrgSortOrder.ByName, Label: Strings.Org_SortName),
                    (Value: OrgSortOrder.ByQuantity, Label: Strings.Org_SortQty)
                };

                if (ImGui.BeginTable("OrderLayout", 2, ImGuiTableFlags.None))
                {
                    ImGui.TableSetupColumn("ComboCol", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("RevCol", ImGuiTableColumnFlags.WidthFixed, Math.Max(80, TextFit.Checkbox(Strings.Org_Reverse)));
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();

                    OrgSortOrder currentOrder = sortOrders[_selectedSortIndex];
                    string currentLabel = sortOptions.FirstOrDefault(x => x.Value == currentOrder).Label ?? currentOrder.ToString();

                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.BeginCombo("##SortCombo", currentLabel))
                    {
                        foreach (var opt in sortOptions)
                        {
                            bool isSelected = opt.Value == currentOrder;
                            if (ImGui.Selectable(opt.Label, isSelected))
                            {
                                _selectedSortIndex = Array.IndexOf(sortOrders, opt.Value);
                                SyncAndInvalidate();
                            }
                        }
                        ImGui.EndCombo();
                    }
                    if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Org_SortOrderHelp);

                    ImGui.TableNextColumn();
                    if (ImGui.Checkbox($"{Strings.Org_Reverse}##reverse", ref _sortDescending))
                    {
                        SyncAndInvalidate();
                    }
                    if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Org_ReverseHelp);

                    ImGui.EndTable();
                }

            }
            ImGui.EndChild();

            ImGui.Spacing();

            int previewCount = check?.StackCount ?? 0;
            if (ImGui.BeginChild("PreviewPane", new Vector2(0, previewHeight), true))
            {
                ImGui.SetNextItemOpen(true, ImGuiCond.Always);
                ImGui.CollapsingHeader($"{_previewHeader.Get(nameof(Strings.Org_Preview), previewCount)}###{nameof(Strings.Org_Preview)}", ImGuiTreeNodeFlags.Leaf);

                if (ImGui.BeginTable("PreviewTable", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY))
                {
                    ImGui.TableSetupScrollFreeze(0, 1);
                    ImGui.TableSetupColumn(Strings.Org_HeaderItemName, ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn(Strings.Org_HeaderQty, ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Org_HeaderQty, 50));
                    ImGui.TableSetupColumn(Strings.Org_HeaderCategory, ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Org_HeaderCategory, 100));
                    ImGui.TableHeadersRow();

                    if (check != null && check.PreviewItems.Count > 0)
                    {
                        foreach (var item in check.PreviewItems)
                        {
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn();
                            string mergeTag = item.WillMerge ? " (M)" : "";
                            ItemNameDisplay.Text(item.ItemId, item.ItemName, _config, mergeTag, item.WillMerge ? Strings.Org_WillMerge : null);

                            ImGui.TableNextColumn();
                            ImGui.Text($"{item.Quantity}");

                            ImGui.TableNextColumn();
                            ImGui.TextDisabled(item.CategoryName);
                        }
                    }
                    else
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.TextDisabled(Strings.Org_ClickCheck);
                        ImGui.TableNextColumn();
                        ImGui.TableNextColumn();
                    }
                    ImGui.EndTable();
                }
            }
            ImGui.EndChild();

            if (ImGui.BeginTable("FooterTable", 2, ImGuiTableFlags.None))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Button", ImGuiTableColumnFlags.WidthFixed, ActionButtonWidth());
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                if (_service.IsSortRunning)
                {
                    ImGui.TextUnformatted(Strings.Org_StatusSorting);
                }
                else if (status == OrgJobStatus.Running)
                {
                    ImGui.TextUnformatted(_runningStatus.Get(nameof(Strings.Org_StatusRunning), _service.CompletedMoves, _service.TotalMoves));
                }
                else if (status == OrgJobStatus.Completed)
                {
                    ImGui.TextColored(new Vector4(0.2f, 0.8f, 0.2f, 1.0f), Strings.Org_StatusCompleted);
                }
                else if (status == OrgJobStatus.Failed)
                {
                    ImGui.TextColored(new Vector4(0.8f, 0.2f, 0.2f, 1.0f), _messageStatus.Get(nameof(Strings.Org_Status), _service.StatusMessage));
                }
                else if (check != null && check.IsValid)
                {
                    ImGui.TextColored(new Vector4(0.2f, 0.8f, 0.2f, 1.0f), _readyStatus.Get(nameof(Strings.Org_StatusReady), check.StackCount));
                    if (!isSort)
                    {
                        ImGui.SameLine();
                        var pColor = check.PlayerBufferOK ? new Vector4(0.5f, 0.8f, 0.5f, 1.0f) : new Vector4(0.8f, 0.5f, 0.5f, 1.0f);
                        var dColor = check.DestCapacityOK ? new Vector4(0.5f, 0.8f, 0.5f, 1.0f) : new Vector4(0.8f, 0.5f, 0.5f, 1.0f);
                        ImGui.TextColored(pColor, _playerSlots.Get(nameof(Strings.Org_PlayerSlots), check.PlayerFreeSlots));
                        if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Org_PlayerSlotsHelp);
                        ImGui.SameLine();
                        ImGui.TextColored(dColor, _destSlots.Get(nameof(Strings.Org_DestSlots), check.DestFreeSlots));
                        if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Org_DestSlotsHelp);
                    }
                }
                else if (check != null)
                {
                    ImGui.TextColored(new Vector4(0.8f, 0.2f, 0.2f, 1.0f), _messageStatus.Get(nameof(Strings.Org_Status), check.StatusMessage));
                }
                else
                {
                    ImGui.TextDisabled(Strings.Org_StatusNotChecked);
                }

                ImGui.TableNextColumn();
                bool isRunning = status == OrgJobStatus.Running || _service.IsSortRunning;
                bool conflict = !isSort && (_selectedSourceIndex == _selectedDestIndex);
                var gate = _helper.CanStartUserAction();
                bool blocked = !gate.CanRun && !isRunning;
                bool canRun = !conflict && check != null && check.IsValid;
                string buttonLabel = isRunning ? Strings.Org_Cancel : (canRun ? GetActionLabel() : Strings.Org_Check);

                if (conflict || blocked) ImGui.BeginDisabled();
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, isRunning ? new Vector4(0.8f, 0.2f, 0.2f, 1.0f) : style.Colors[(int)ImGuiCol.TabHovered]);
                if (ImGui.Button(buttonLabel, new Vector2(-1, 30)))
                {
                    if (isRunning)
                    {
                        if (_service.IsSortRunning) _service.CancelSort();
                        else _service.Cancel();
                    }
                    else if (canRun)
                    {
                        if (isSort)
                            _helper.TryStartUserAction(() => _service.RunSort(_service.CurrentRequest.SourceTab, _service.CurrentRequest.SortOrder, _service.CurrentRequest.SortDescending, _service.CurrentRequest.Filters));
                        else
                            _helper.TryStartUserAction(() => _service.Run());
                    }
                    else
                    {
                        if (isSort)
                            _helper.TryStartUserAction(() => _service.CheckSort(_service.CurrentRequest.SourceTab, _service.CurrentRequest.SortOrder, _service.CurrentRequest.SortDescending, _service.CurrentRequest.Filters));
                        else
                            _helper.TryStartUserAction(() => _service.Check());
                    }
                }
                ImGui.PopStyleColor();
                if (conflict || blocked) ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    if (conflict) TextFit.ShowTooltip(Strings.Org_SameTabHelp);
                    else if (blocked) TextFit.ShowTooltip(gate.Reason);
                    else if (isRunning) TextFit.ShowTooltip(Strings.Org_CancelHelp);
                    else if (canRun) TextFit.ShowTooltip(Strings.Org_ExecuteHelp);
                    else TextFit.ShowTooltip(Strings.Org_CheckHelp);
                }

                ImGui.EndTable();
            }
        }

        private string GetActionLabel()
        {
            return _selectedModeIndex == 0 ? Strings.Org_MoveItems : Strings.Org_SortItems;
        }

        private static float ActionButtonWidth()
        {
            float widest = TextFit.Button(Strings.Org_Cancel, 150);
            widest = TextFit.Button(Strings.Org_Check, widest);
            widest = TextFit.Button(Strings.Org_MoveItems, widest);
            return TextFit.Button(Strings.Org_SortItems, widest);
        }

        private static string GetFilterShortName(OrgFilterCategory cat)
        {
            return cat switch
            {
                OrgFilterCategory.AllItems => Strings.Org_FilterAllItems,
                OrgFilterCategory.Equipment => Strings.Org_CategoryEquipment,
                OrgFilterCategory.MedicinesMeals => Strings.Org_FilterMedMeals,
                OrgFilterCategory.Materials => Strings.Org_CategoryMaterials,
                OrgFilterCategory.Materia => Strings.Org_CategoryMateria,
                OrgFilterCategory.Registrable => Strings.Org_CategoryRegistrable,
                OrgFilterCategory.Dye => Strings.Org_CategoryDye,
                OrgFilterCategory.Housing => Strings.Org_CategoryHousing,
                OrgFilterCategory.Gardening => Strings.Org_CategoryGardening,
                OrgFilterCategory.Miscellaneous => Strings.Org_CategoryMisc,
                _ => cat.ToString()
            };
        }

        private void SyncAndInvalidate()
        {
            SyncRequestFromUI();
            _service.Reset();
        }

        private void DebugLog(string msg) => Log.Debug(msg, "OrganizerTab");

        public unsafe void Update()
        {
            _service.Update();

            var addon = Common.ChestAddon.GetOpen();
            bool isChestOpen = addon != null;

            if (_wasChestOpen && !isChestOpen)
            {
                _chestClosedFrames++;
                if (_chestClosedFrames >= ChestCloseThreshold)
                {
                    DebugLog("Chest closed (confirmed). Resetting check.");
                    _service.Reset();
                    SyncRequestFromUI();
                    _chestClosedFrames = 0;
                }
            }
            else
            {
                _chestClosedFrames = 0;
            }
            _wasChestOpen = isChestOpen;
        }

        public void Dispose()
        {
        }
    }
}
