using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using FFXIVClientStructs.FFXIV.Component.GUI;

using Lumina.Excel.Sheets;
using FCCH.GameData;
using FCCH.IPC;
using FCCH.Models;
using FCCH.Managers;
using FCCH.Common;
using FCCH.Localization;

namespace FCCH.UI
{
    public unsafe class WorkshopTab
    {
        private readonly ChestHelper _helper;
        private readonly Configuration _configuration;
        private readonly WorkshopCache _cache;
        private readonly WorkshoppaIPC _workshoppaIPC;

        private string _searchFilter = "";

        private string _presetNameInput = "";
        private string _selectedPresetName = "";
        private bool _showSavePresetModal = false;

        private HashSet<int> _expandedProjects = new HashSet<int>();

        private bool _wasTabActive;
        private int _lastShoppingListSignature;

        private (int Projects, int Materials, int Missing, int Version) _headerKey = (-1, -1, -1, -1);
        private string _headerText = "";
        private readonly Loc.Cached<int> _totalMaterialsHeader = new();

        public WorkshopTab(ChestHelper helper, Configuration configuration, WorkshopCache cache, WorkshoppaIPC workshoppaIPC)
        {
            _helper = helper;
            _configuration = configuration;
            _cache = cache;
            _workshoppaIPC = workshoppaIPC;
        }

        public void Draw()
        {
            MaybeAutoRefresh();

            DrawPresets();
            ImGui.Separator();

            var totalMats = GetTotalMaterials();
            int missingCount = totalMats.Count(m => m.Have < m.Need);
            int projectCount = _helper.ShoppingList.Count;

            ImGui.TextDisabled(HeaderText(projectCount, totalMats.Count, missingCount));

            DrawHeaderButtons(projectCount);

            float footerHeight = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y * 2;

            float matsHeight = 0;
            var storage = ImGui.GetStateStorage();
            uint matsId = ImGui.GetID("TotalMaterialsHeader");
            bool matsOpen = storage.GetBool(matsId, true);

            if (matsOpen)
            {
                matsHeight = ImGui.GetContentRegionAvail().Y * 0.30f;
                if (matsHeight < 120) matsHeight = 120;
            }
            else
            {
                matsHeight = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y;
            }

            float projectsHeight = ImGui.GetContentRegionAvail().Y - footerHeight - matsHeight - ImGui.GetStyle().ItemSpacing.Y;

            if (ImGui.BeginChild("ProjectsPane", new Vector2(0, projectsHeight), true))
            {
                if (_helper.ShoppingList.Count == 0)
                {
                    ImGui.TextDisabled(Strings.Workshop_NoProjects);
                    ImGui.TextDisabled(Strings.Workshop_UseSearch);
                }
                else
                {
                    var sortedProjects = _helper.ShoppingList
                        .Select((item, idx) => new { Item = item, Index = idx })
                        .OrderBy(x => x.Item.Craft.Name)
                        .ToList();

                    foreach (var proj in sortedProjects)
                    {
                        ImGui.PushID($"proj_{proj.Index}");
                        DrawProjectRow(proj.Item, proj.Index);
                        ImGui.PopID();
                    }
                }
            }
            ImGui.EndChild();

            ImGui.Spacing();

            if (ImGui.BeginChild("WorkshopMaterialsLoc", new Vector2(0, matsHeight), true))
            {
                if (ImGui.CollapsingHeader($"{_totalMaterialsHeader.Get(nameof(Strings.Workshop_TotalMaterials), totalMats.Count)}###TotalMaterialsHeader", ImGuiTreeNodeFlags.DefaultOpen))
                {
                    if (totalMats.Count == 0)
                    {
                        ImGui.TextDisabled(Strings.Workshop_NoMaterials);
                    }
                    else
                    {
                        if (ImGui.BeginTable("TotalMatsTable", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY))
                        {
                            ImGui.TableSetupScrollFreeze(0, 1);
                            ImGui.TableSetupColumn(Strings.Workshop_HeaderMaterial, ImGuiTableColumnFlags.WidthStretch);
                            ImGui.TableSetupColumn(Strings.Workshop_HeaderNeed, ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Workshop_HeaderNeed, 50));
                            ImGui.TableSetupColumn(Strings.Workshop_HeaderHave, ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Workshop_HeaderHave, 50));
                            ImGui.TableSetupColumn(Strings.Workshop_HeaderDiff, ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Workshop_HeaderDiff, 60));
                            ImGui.TableHeadersRow();

                            foreach (var mat in totalMats)
                            {
                                ImGui.TableNextRow();
                                ImGui.TableNextColumn();
                                ImGui.Text(mat.Name);

                                ImGui.TableNextColumn();
                                ImGui.Text(mat.Need.ToString());

                                ImGui.TableNextColumn();
                                if (mat.Have >= mat.Need)
                                    ImGui.TextColored(ImGuiColors.HealerGreen, mat.Have.ToString());
                                else
                                    ImGui.TextColored(ImGuiColors.DalamudRed, mat.Have.ToString());

                                ImGui.TableNextColumn();
                                long diff = mat.Have - mat.Need;
                                if (diff >= 0)
                                    ImGui.TextColored(ImGuiColors.HealerGreen, $"+{diff}");
                                else
                                    ImGui.TextColored(ImGuiColors.DalamudRed, diff.ToString());
                            }
                            ImGui.EndTable();
                        }
                    }
                }
            }
            ImGui.EndChild();

            DrawSearchBox();

            DrawSavePresetModal();
        }

        private void DrawHeaderButtons(int projectCount)
        {
            bool hasProjects = projectCount > 0;
            bool ws = _workshoppaIPC.IsAvailable;

            int cols = 3 + (ws ? 2 : 0);
            if (ImGui.BeginTable("##workshopButtons", cols))
            {
                ImGui.TableSetupColumn("##withdraw", ImGuiTableColumnFlags.WidthFixed, TextFit.Button(Strings.Workshop_Withdraw, 90));
                ImGui.TableSetupColumn("##clear", ImGuiTableColumnFlags.WidthFixed, TextFit.Button(Strings.Workshop_Clear, 70));
                ImGui.TableSetupColumn("##spacer", ImGuiTableColumnFlags.WidthStretch);
                if (ws)
                {
                    ImGui.TableSetupColumn("##wsqueue", ImGuiTableColumnFlags.WidthFixed, TextFit.Button(Strings.Workshop_WsQueue, 90));
                    ImGui.TableSetupColumn("##wsclear", ImGuiTableColumnFlags.WidthFixed, TextFit.Button(Strings.Workshop_WsClear, 80));
                }
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                var gate = _helper.CanStartUserAction();
                if (!hasProjects || !gate.CanRun) ImGui.BeginDisabled();
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
                if (ImGui.Button($"{Strings.Workshop_Withdraw}##withdraw", new Vector2(-1, 0)))
                    _helper.ProcessCommand(() => _helper.WithdrawWorkshopItems());
                ImGui.PopStyleColor();
                if (!hasProjects || !gate.CanRun) ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    TextFit.ShowTooltip(!gate.CanRun ? gate.Reason : Strings.Workshop_WithdrawHelp);

                ImGui.TableNextColumn();
                if (!hasProjects) ImGui.BeginDisabled();
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
                if (ImGui.Button($"{Strings.Workshop_Clear}##clear", new Vector2(-1, 0)))
                {
                    _helper.ShoppingList.Clear();
                    _expandedProjects.Clear();
                }
                ImGui.PopStyleColor();
                if (!hasProjects) ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) TextFit.ShowTooltip(Strings.Workshop_ClearHelp);

                ImGui.TableNextColumn();

                if (ws)
                {
                    ImGui.TableNextColumn();
                    if (!hasProjects) ImGui.BeginDisabled();
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
                    if (ImGui.Button($"{Strings.Workshop_WsQueue}##wsQueue", new Vector2(-1, 0)))
                    {
                        int success = 0;
                        foreach (var item in _helper.ShoppingList)
                        {
                            if (_workshoppaIPC.AddQueueItem(item.Craft.WorkshopItemId, item.Quantity))
                                success++;
                        }
                        if (success > 0)
                            Chat.Result(Loc.GameFormat(nameof(Strings.Chat_WsQueued), success));
                        else
                            Chat.Warn(Loc.GameText(nameof(Strings.Chat_WsQueueFailed)));
                    }
                    ImGui.PopStyleColor();
                    if (!hasProjects) ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) TextFit.ShowTooltip(Strings.Workshop_WsQueueHelp);

                    ImGui.TableNextColumn();
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
                    if (ImGui.Button($"{Strings.Workshop_WsClear}##wsClear", new Vector2(-1, 0)))
                    {
                        if (_workshoppaIPC.ClearQueue())
                            Chat.Result(Loc.GameText(nameof(Strings.Chat_WsCleared)));
                        else
                            Chat.Warn(Loc.GameText(nameof(Strings.Chat_WsClearFailed)));
                    }
                    ImGui.PopStyleColor();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) TextFit.ShowTooltip(Strings.Workshop_WsClearHelp);
                }
                ImGui.EndTable();
            }
        }

        private void DrawSearchBox()
        {
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0, 0, 0, 1f));
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.2f, 0.2f, 0.2f, 1f));

            float refreshWidth = TextFit.Button(Strings.Workshop_Refresh, 80);
            float searchWidth = ImGui.GetContentRegionAvail().X - refreshWidth - ImGui.GetStyle().ItemSpacing.X;
            ImGui.SetNextItemWidth(searchWidth);
            if (ImGui.BeginCombo("##addCraftSearch", Strings.Workshop_SearchHint, ImGuiComboFlags.HeightLarge | ImGuiComboFlags.PopupAlignLeft))
            {
                ImGui.PopStyleColor(2);
                ImGui.SetNextItemWidth(-1);
                ImGui.InputText("##searchInC", ref _searchFilter, 64);
                if (!string.IsNullOrEmpty(_searchFilter))
                {
                    var filtered = _cache.Crafts.Where(c => c.Name.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase)).Take(20);
                    if (filtered.Any())
                    {
                        foreach (var craft in filtered)
                        {
                            if (ImGui.Selectable(craft.Name, false))
                            {
                                AddProject(craft);
                                ImGui.CloseCurrentPopup();
                            }
                        }
                    }
                    else
                    {
                        ImGui.TextDisabled(Strings.Workshop_NoProjectsFound);
                    }
                }
                ImGui.EndCombo();
            }
            else
            {
                ImGui.PopStyleColor(2);
            }

            ImGui.SameLine();
            var gate = _helper.CanStartUserAction();
            if (!gate.CanRun) ImGui.BeginDisabled();
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
            if (ImGui.Button($"{Strings.Workshop_Refresh}##refresh", new Vector2(refreshWidth, 0)))
            {
                TryRefreshChestData();
            }
            ImGui.PopStyleColor();
            if (!gate.CanRun) ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                TextFit.ShowTooltip(!gate.CanRun
                    ? gate.Reason
                    : IsChestAddonVisible()
                    ? Strings.Workshop_RefreshHelp
                    : Strings.Workshop_RefreshHelpClosed);
            }
        }

        private void MaybeAutoRefresh()
        {
            int signature = ComputeShoppingListSignature();
            bool tabJustActivated = !_wasTabActive;
            bool listChanged = signature != _lastShoppingListSignature;
            _wasTabActive = true;

            if (_helper.ShoppingList.Count == 0)
            {
                _lastShoppingListSignature = signature;
                return;
            }

            if (!tabJustActivated && !listChanged) return;

            _lastShoppingListSignature = signature;

            TryRefreshChestData();
        }

        public void OnTabDeactivated()
        {
            _wasTabActive = false;
        }

        private void TryRefreshChestData()
        {
            if (!_helper.CanStartUserAction().CanRun) return;
            if (!IsChestAddonVisible()) return;
            _helper.StartIndexing(false);
        }

        private static bool IsChestAddonVisible()
        {
            var addon = Plugin.GameGui.GetAddonByName<AtkUnitBase>("FreeCompanyChest", 1);
            return addon != null && addon->IsVisible;
        }

        private int ComputeShoppingListSignature()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + _helper.ShoppingList.Count;
                foreach (var item in _helper.ShoppingList)
                {
                    hash = hash * 31 + (int)item.Craft.WorkshopItemId;
                    hash = hash * 31 + item.Quantity;
                }
                return hash;
            }
        }

        private void AddProject(WorkshopCraft craft)
        {
            var existing = _helper.ShoppingList.FirstOrDefault(x => x.Craft.WorkshopItemId == craft.WorkshopItemId);
            if (existing != null)
            {
                existing.Quantity++;
            }
            else
            {
                var newItem = new ShoppingItem { Craft = craft, Quantity = 1 };
                _helper.ShoppingList.Add(newItem);
            }

            _helper.ShoppingList.Sort((a, b) => string.Compare(a.Craft.Name, b.Craft.Name, StringComparison.OrdinalIgnoreCase));

            _searchFilter = "";
        }

        private void DrawProjectRow(ShoppingItem item, int index)
        {
            var materials = item.Craft.Phases
                .SelectMany(p => p.Items)
                .Select(x => new { Item = x, Required = x.TotalQuantity * item.Quantity })
                .GroupBy(x => x.Item.ItemId)
                .Select(g => new { ItemId = g.Key, Name = g.First().Item.Name, TotalNeeded = g.Sum(x => x.Required) })
                .OrderBy(m => m.Name)
                .ToList();

            int readyCount = 0;
            int totalCount = materials.Count;
            foreach (var mat in materials)
            {
                long have = _helper.GetItemCountInChest(mat.ItemId) + _helper.GetItemCountInPlayerInventory(mat.ItemId);
                if (have >= mat.TotalNeeded) readyCount++;
            }

            bool isReady = readyCount == totalCount;
            bool isExpanded = _expandedProjects.Contains(index);

            if (ImGui.BeginTable($"ProjectRow{index}", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
            {
                ImGui.TableSetupColumn("Project", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, 50);
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Workshop_Ready, 50));
                ImGui.TableSetupColumn("Max", ImGuiTableColumnFlags.WidthFixed, CellActionButton.ColumnWidth);
                ImGui.TableSetupColumn("##del", ImGuiTableColumnFlags.WidthFixed, CellActionButton.ColumnWidth);

                ImGui.TableNextRow();
                ImGui.TableNextColumn();

                string arrow = isExpanded ? "▼" : "▶";

                if (ImGui.Selectable($"{arrow} {item.Craft.Name}##sel{index}", false, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap))
                {
                    if (isExpanded)
                        _expandedProjects.Remove(index);
                    else
                        _expandedProjects.Add(index);
                }

                ImGui.TableNextColumn();
                int qty = item.Quantity;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputInt($"##pQty{index}", ref qty, 0))
                {
                    if (qty < 1) qty = 1;
                    item.Quantity = qty;
                }

                ImGui.TableNextColumn();
                if (isReady)
                    ImGui.TextColored(ImGuiColors.HealerGreen, Strings.Workshop_Ready);
                else
                    ImGui.TextColored(ImGuiColors.DalamudOrange, $"{readyCount}/{totalCount}");

                ImGui.TableNextColumn();
                CellActionButton.DrawText("M", $"max{index}", Strings.Workshop_MaxCraftable, () =>
                {
                    item.Quantity = CalculateMaxCraft(item.Craft);
                });

                ImGui.TableNextColumn();
                CellActionButton.DrawIcon(FontAwesomeIcon.Minus, $"delete{index}", Strings.List_Remove, () =>
                {
                    _helper.ShoppingList.RemoveAt(index);
                    _expandedProjects.Remove(index);
                }, true);

                ImGui.EndTable();
            }

            if (isExpanded)
            {
                ImGui.Indent(20);
                if (ImGui.BeginTable($"MatTable{index}", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
                {
                    ImGui.TableSetupColumn(Strings.Workshop_HeaderMaterial, ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn(Strings.Workshop_HeaderNeed, ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Workshop_HeaderNeed, 50));
                    ImGui.TableSetupColumn(Strings.Workshop_HeaderHave, ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Workshop_HeaderHave, 50));
                    ImGui.TableHeadersRow();

                    foreach (var mat in materials)
                    {
                        long haveFC = _helper.GetItemCountInChest(mat.ItemId);
                        long havePl = _helper.GetItemCountInPlayerInventory(mat.ItemId);
                        long total = haveFC + havePl;
                        bool isComplete = total >= mat.TotalNeeded;

                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.Text(mat.Name);
                        ImGui.TableNextColumn();
                        ImGui.Text(mat.TotalNeeded.ToString());
                        ImGui.TableNextColumn();
                        ImGui.TextColored(isComplete ? ImGuiColors.HealerGreen : ImGuiColors.DalamudRed, total.ToString());
                    }
                    ImGui.EndTable();
                }
                ImGui.Unindent(20);
                ImGui.Spacing();
            }
        }

        private string HeaderText(int projects, int materials, int missing)
        {
            var key = (projects, materials, missing, Loc.Version);
            if (key == _headerKey)
                return _headerText;

            _headerKey = key;
            _headerText = Loc.Format(nameof(Strings.Workshop_Header), projects, materials, missing);
            return _headerText;
        }

        private List<(string Name, uint ItemId, long Need, long Have)> GetTotalMaterials()
        {
            var totalMap = new Dictionary<uint, long>();
            foreach (var shopItem in _helper.ShoppingList)
            {
                var mats = shopItem.Craft.Phases.SelectMany(p => p.Items).Select(x => new { Item = x, Req = x.TotalQuantity * shopItem.Quantity });
                foreach (var mat in mats)
                {
                    if (!totalMap.ContainsKey(mat.Item.ItemId)) totalMap[mat.Item.ItemId] = 0;
                    totalMap[mat.Item.ItemId] += mat.Req;
                }
            }

            return totalMap
                .Select(kvp =>
                {
                    var name = _helper.GetItemName(kvp.Key);
                    var haveFC = _helper.GetItemCountInChest(kvp.Key);
                    var havePlayer = _helper.GetItemCountInPlayerInventory(kvp.Key);
                    return (Name: name, ItemId: kvp.Key, Need: kvp.Value, Have: haveFC + havePlayer);
                })
                .OrderBy(x => x.Name)
                .ToList();
        }

        private void DrawPresets()
        {
            float avail = ImGui.GetContentRegionAvail().X;
            ImGui.SetNextItemWidth(avail * 0.45f);

            if (ImGui.BeginCombo("##workPresetSel", string.IsNullOrEmpty(_selectedPresetName) ? Strings.List_LoadPreset : _selectedPresetName))
            {
                foreach (var presetName in _configuration.WorkshopPresets.Keys)
                {
                    if (ImGui.Selectable(presetName, _selectedPresetName == presetName))
                    {
                        LoadPreset(presetName);
                    }
                }
                ImGui.EndCombo();
            }

            ImGui.SameLine(0, 5);

            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
            ImGui.PushFont(UiBuilder.IconFont);
            if (ImGui.Button(FontAwesomeIcon.Save.ToIconString()))
            {
                _showSavePresetModal = true;
                _presetNameInput = "";
            }
            ImGui.PopFont();
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Workshop_SavePresetHelp);

            ImGui.SameLine(0, 5);

            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.8f, 0.2f, 0.2f, 1f));
            ImGui.PushFont(UiBuilder.IconFont);
            if (ImGui.Button(FontAwesomeIcon.Trash.ToIconString()) && !string.IsNullOrEmpty(_selectedPresetName))
            {
                if (_configuration.WorkshopPresets.ContainsKey(_selectedPresetName))
                {
                    _configuration.WorkshopPresets.Remove(_selectedPresetName);
                    _configuration.Save();
                    _selectedPresetName = "";
                }
            }
            ImGui.PopFont();
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.List_DeletePreset);

            ImGui.SameLine(0, 15);

            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
            if (ImGui.Button($"{Strings.List_Export}##export"))
            {
                var exportData = _helper.ShoppingList.Select(x => new PresetShoppingItem
                {
                    WorkshopItemId = x.Craft.WorkshopItemId,
                    Quantity = x.Quantity
                }).ToList();

                if (Common.ExportHelper.Export(Common.ExportHelper.WorkshopListPrefix, exportData))
                {
                    Chat.Result(Loc.GameFormat(nameof(Strings.Chat_WorkshopCopied), exportData.Count));
                }
                else
                {
                    Chat.Warn(Loc.GameText(nameof(Strings.Chat_WorkshopExportFailed)));
                }
            }
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.List_ExportHelp);

            ImGui.SameLine(0, 5);

            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
            if (ImGui.Button($"{Strings.List_Import}##import"))
            {
                var (result, data) = Common.ExportHelper.Import<List<PresetShoppingItem>>(Common.ExportHelper.WorkshopListPrefix);
                if (result == Common.ExportHelper.ImportResult.Success && data != null)
                {
                    _helper.ShoppingList.Clear();
                    foreach (var item in data)
                    {
                        var craft = _cache.Crafts.FirstOrDefault(c => c.WorkshopItemId == item.WorkshopItemId);
                        if (craft != null)
                        {
                            _helper.ShoppingList.Add(new ShoppingItem { Craft = craft, Quantity = item.Quantity });
                        }
                    }
                    Chat.Result(Loc.GameFormat(nameof(Strings.Chat_WorkshopImported), data.Count));
                }
                else
                {
                    Chat.Warn(Common.ExportHelper.GetErrorMessage(result, Loc.GameText(nameof(Strings.Settings_TabWorkshop))));
                }
            }
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.List_ImportHelp);
        }

        private void LoadPreset(string name)
        {
            if (_configuration.WorkshopPresets.TryGetValue(name, out var savedItems))
            {
                _selectedPresetName = name;
                _helper.ShoppingList.Clear();
                _expandedProjects.Clear();
                foreach (var item in savedItems)
                {
                    var craft = _cache.Crafts.FirstOrDefault(c => c.WorkshopItemId == item.WorkshopItemId);
                    if (craft != null)
                    {
                        _helper.ShoppingList.Add(new ShoppingItem { Craft = craft, Quantity = item.Quantity });
                    }
                }
            }
        }

        private void DrawSavePresetModal()
        {
            if (_showSavePresetModal) ImGui.OpenPopup($"{Strings.Workshop_SavePresetTitle}###{nameof(Strings.Workshop_SavePresetTitle)}");

            if (ImGui.BeginPopupModal($"{Strings.Workshop_SavePresetTitle}###{nameof(Strings.Workshop_SavePresetTitle)}", ref _showSavePresetModal, ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted(Strings.List_EnterPresetName);
                ImGui.InputText("##wkPresetName", ref _presetNameInput, 64);

                ImGui.Spacing();

                var buttonWidth = TextFit.Button(Strings.Common_Cancel, TextFit.Button(Strings.Common_Save, 120));
                if (ImGui.Button($"{Strings.Common_Save}##save", new Vector2(buttonWidth, 0)))
                {
                    if (!string.IsNullOrWhiteSpace(_presetNameInput))
                    {
                        var listCopy = _helper.ShoppingList.Select(x => new PresetShoppingItem
                        {
                            WorkshopItemId = x.Craft.WorkshopItemId,
                            Quantity = x.Quantity
                        }).ToList();

                        _configuration.WorkshopPresets[_presetNameInput] = listCopy;
                        _configuration.Save();
                        _selectedPresetName = _presetNameInput;
                        _showSavePresetModal = false;
                        ImGui.CloseCurrentPopup();
                    }
                }
                ImGui.SameLine();
                if (ImGui.Button($"{Strings.Common_Cancel}##cancel", new Vector2(buttonWidth, 0)))
                {
                    _showSavePresetModal = false;
                    ImGui.CloseCurrentPopup();
                }
                ImGui.EndPopup();
            }
        }

        private int CalculateMaxCraft(WorkshopCraft craft)
        {
            var materials = craft.Phases
               .SelectMany(p => p.Items)
               .Select(x => new { ItemId = x.ItemId, PerDraft = x.TotalQuantity })
               .GroupBy(x => x.ItemId)
               .Select(g => new { ItemId = g.Key, RequiredPerUnit = g.Sum(x => x.PerDraft) });

            long maxPossible = long.MaxValue;

            foreach (var mat in materials)
            {
                long effectiveFC = _helper.GetItemCountInChest(mat.ItemId);
                long player = _helper.GetItemCountInPlayerInventory(mat.ItemId);
                long totalAvail = effectiveFC + player;

                long canMake = totalAvail / mat.RequiredPerUnit;
                if (canMake < maxPossible) maxPossible = canMake;
            }

            if (maxPossible < 0) maxPossible = 0;
            if (maxPossible > 9999) maxPossible = 9999;
            return Math.Max(1, (int)maxPossible);
        }
    }
}
