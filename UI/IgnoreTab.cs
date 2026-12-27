using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Lumina.Excel.Sheets;
using FCCH;
using FCCH.Managers;
using FCCH.Common;
using FCCH.Localization;

namespace FCCH.UI
{
    public class IgnoreTab
    {
        private readonly ChestHelper _helper;
        private readonly Configuration _configuration;

        private string _ignoreSearchFilter = string.Empty;
        private string _listFilter = string.Empty;
        private bool _showClearConfirm = false;

        private Item[] _filteredItemsCache = Array.Empty<Item>();
        private string _lastSearch = string.Empty;

        private readonly List<CategoryResolver.CategoryMatch> _categoryResults = new();
        private CategoryResolver.CategoryMatch _pendingCategory;
        private bool _showCategoryConfirm = false;

        private readonly List<(Configuration.IgnoredItem Item, int Index, string Name)> _visible = new();
        private List<Configuration.IgnoredItem> _viewSource = new();
        private string _viewFilter = string.Empty;
        private int _viewCount = -1;
        private readonly Loc.Cached<int, int> _countText = new();
        private readonly Loc.Cached<string> _noMatchText = new();
        private readonly Loc.Cached<int, string> _confirmBody = new();
        private readonly Loc.Cached<int> _confirmButton = new();
        private readonly List<string> _categoryLabels = new();
        private int _searchVersion = -1;

        private string _presetNameInput = "";
        private string _selectedPresetName = "";
        private bool _showSavePresetModal = false;

        private readonly UndoStack<Configuration.IgnoredItem> _undo = new(x => x.Clone());
        private readonly BulkPaint _paint = new();
        private bool _paintEntrust;
        private bool _paintWithdraw;
        private int _paintCount;

        private int _modeRevision;
        private int _viewRevision = -1;
        private bool _headerEntrust;
        private bool _headerWithdraw;
        private bool _headerMixed;
        private bool _showHeaderModeConfirm;

        public IgnoreTab(ChestHelper helper, Configuration configuration)
        {
            _helper = helper;
            _configuration = configuration;
        }

        public void Draw()
        {
            DrawPresets();
            DrawSearchBox();
            ImGui.Separator();

            int itemCount = _helper.Configuration.IgnoreList.Count;
            _paint.BeginFrame();
            RefreshView();

            DrawListHeader(itemCount);

            if (ImGui.BeginChild("IgnoreListScroll", new Vector2(0, ImGui.GetContentRegionAvail().Y), true))
            {
                if (itemCount == 0)
                {
                    ImGui.TextDisabled(Strings.Ignore_Empty);
                }
                else if (_visible.Count == 0)
                {
                    ImGui.TextDisabled(_noMatchText.Get(nameof(Strings.List_NoMatch), _listFilter));
                }
                else if (ImGui.BeginTable("IgnoreListTable", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY))
                {
                    ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("Mode", ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.List_HeaderMode, CellActionButton.ColumnWidth));
                    ImGui.TableSetupColumn("##del", ImGuiTableColumnFlags.WidthFixed, CellActionButton.ColumnWidth);
                    DrawTableHeaders();

                    var clipper = ImGui.ImGuiListClipper();
                    clipper.Begin(_visible.Count);
                    while (clipper.Step())
                    {
                        for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                        {
                            if (i < 0) continue;

                            var row = _visible[i];
                            ImGui.PushID($"ig_item_{row.Index}");
                            ImGui.TableNextRow();

                            ImGui.TableNextColumn();
                            ImGui.AlignTextToFramePadding();
                            if (IsIgnored(row.Item))
                            {
                                ItemNameDisplay.TextColored(row.Item.ItemId, row.Name, ImGuiColors.DalamudOrange, _configuration);
                            }
                            else
                            {
                                ItemNameDisplay.TextDisabled(row.Item.ItemId, row.Name, _configuration);
                            }

                            ImGui.TableNextColumn();
                            DrawModeButton(row.Item, i);

                            ImGui.TableNextColumn();
                            CellActionButton.DrawIcon(FontAwesomeIcon.Minus, "delete", Strings.List_Remove, () =>
                            {
                                var name = row.Name;
                                _undo.Capture(_configuration.IgnoreList, () => Loc.Format(nameof(Strings.List_UndoRemove), name));
                                _helper.Configuration.IgnoreList.Remove(row.Item);
                                _helper.Configuration.Save();
                            }, true);

                            ImGui.PopID();
                        }
                    }
                    clipper.End();
                    clipper.Destroy();

                    ImGui.EndTable();

                    FinishPaint();
                }
            }
            ImGui.EndChild();

            DrawSavePresetModal();

            if (_showCategoryConfirm)
            {
                var body = _confirmBody.Get(nameof(Strings.Ignore_ConfirmCategory), _pendingCategory.Count, _pendingCategory.Name);
                var button = _confirmButton.Get(nameof(Strings.Ignore_ConfirmCategoryButton), _pendingCategory.Count);
                if (ListChrome.DrawConfirm(Strings.Ignore_ConfirmCategoryTitle, nameof(Strings.Ignore_ConfirmCategoryTitle), body, button, ref _showCategoryConfirm))
                    AddCategory(_pendingCategory);
            }

            if (_showHeaderModeConfirm)
            {
                var next = NextHeaderMode();
                var body = _confirmBody.Get(ConfirmModeKey(next.Entrust, next.Withdraw), _visible.Count, "");
                var button = _confirmButton.Get(nameof(Strings.List_ConfirmSetButton), _visible.Count);
                if (ListChrome.DrawConfirm(Strings.Ignore_ConfirmModeTitle, nameof(Strings.Ignore_ConfirmModeTitle), body, button, ref _showHeaderModeConfirm))
                    ApplyHeaderMode();
            }

            if (_showClearConfirm
                && ListChrome.DrawConfirm(Strings.Ignore_ConfirmClearTitle, nameof(Strings.Ignore_ConfirmClearTitle),
                    _confirmBody.Get(nameof(Strings.Ignore_ConfirmClear), itemCount, ""), Strings.List_ClearList, ref _showClearConfirm))
            {
                _undo.Capture(_helper.Configuration.IgnoreList, ListChrome.CountLabel(nameof(Strings.List_UndoClear), itemCount));
                _helper.Configuration.IgnoreList.Clear();
                _listFilter = string.Empty;
                _helper.Configuration.Save();
            }
        }

        private void Undo()
        {
            _configuration.IgnoreList = _undo.Pop();
            _configuration.Save();
        }

        private void RefreshView()
        {
            var source = _configuration.IgnoreList;

            if (ReferenceEquals(_viewSource, source) && _viewCount == source.Count && _viewFilter == _listFilter && _viewRevision == _modeRevision)
                return;

            _viewSource = source;
            _viewCount = source.Count;
            _viewFilter = _listFilter;
            _viewRevision = _modeRevision;

            _visible.Clear();
            for (var i = 0; i < source.Count; i++)
            {
                var name = _helper.GetItemName(source[i].ItemId);
                if (_listFilter.Length > 0 && !name.Contains(_listFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                _visible.Add((source[i], i, name));
            }

            _visible.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            RefreshHeaderState();
        }

        private void RefreshHeaderState()
        {
            _headerMixed = false;

            if (_visible.Count == 0)
                return;

            _headerEntrust = _visible[0].Item.IgnoreEntrust;
            _headerWithdraw = _visible[0].Item.IgnoreWithdraw;

            for (var i = 1; i < _visible.Count; i++)
            {
                if (_visible[i].Item.IgnoreEntrust == _headerEntrust && _visible[i].Item.IgnoreWithdraw == _headerWithdraw)
                    continue;

                _headerMixed = true;
                return;
            }
        }

        private void DrawTableHeaders()
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);

            ImGui.TableSetColumnIndex(0);
            ImGui.TableHeader(Strings.List_HeaderItem);

            ImGui.TableSetColumnIndex(1);
            ImGui.TableHeader(Strings.List_HeaderMode);
            if (ImGui.IsItemClicked())
                RequestHeaderMode();
            if (ImGui.IsItemHovered())
            {
                var next = NextHeaderMode();
                TextFit.ShowTooltip(BulkHeader.Tooltip(_visible.Count, _viewCount, GetModeLabel(next.Entrust, next.Withdraw), _headerMixed));
            }

            ImGui.TableSetColumnIndex(2);
            ImGui.TableHeader("");
        }

        private static string ConfirmModeKey(bool deposit, bool withdraw)
        {
            if (deposit && withdraw) return nameof(Strings.Ignore_ConfirmModeBoth);
            if (deposit) return nameof(Strings.Ignore_ConfirmModeDeposit);
            return nameof(Strings.Ignore_ConfirmModeWithdraw);
        }

        private (bool Entrust, bool Withdraw) NextHeaderMode()
        {
            return _headerMixed ? (false, true) : NextMode(_headerEntrust, _headerWithdraw);
        }

        private void RequestHeaderMode()
        {
            if (_visible.Count > BulkHeader.ConfirmThreshold)
                _showHeaderModeConfirm = true;
            else
                ApplyHeaderMode();
        }

        private void ApplyHeaderMode()
        {
            var target = NextHeaderMode();
            _undo.Capture(_configuration.IgnoreList);

            var changed = 0;
            for (var i = 0; i < _visible.Count; i++)
            {
                if (_visible[i].Item.IgnoreEntrust == target.Entrust && _visible[i].Item.IgnoreWithdraw == target.Withdraw)
                    continue;

                _visible[i].Item.IgnoreEntrust = target.Entrust;
                _visible[i].Item.IgnoreWithdraw = target.Withdraw;
                changed++;
            }

            if (changed == 0)
            {
                _undo.Discard();
                return;
            }

            _undo.Relabel(() => Loc.Format(nameof(Strings.List_UndoSetMany), changed, GetModeLabel(target.Entrust, target.Withdraw)));
            _modeRevision++;
            _configuration.Save();
        }

        private void DrawListHeader(int total)
        {
            if (!ImGui.BeginTable("##ignoreHeader", 4))
                return;

            ImGui.TableSetupColumn("##count", ImGuiTableColumnFlags.WidthFixed, ListChrome.CountColumnWidth());
            ImGui.TableSetupColumn("##filter", ImGuiTableColumnFlags.WidthStretch);
            var buttonColumnWidth = ListChrome.ButtonColumnWidth();
            ImGui.TableSetupColumn("##undo", ImGuiTableColumnFlags.WidthFixed, buttonColumnWidth);
            ImGui.TableSetupColumn("##clear", ImGuiTableColumnFlags.WidthFixed, buttonColumnWidth);
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ListChrome.DrawCount(ListChrome.CountText(_countText, _visible.Count, _viewCount));

            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##ignoreListFilter", Strings.List_FilterHint, ref _listFilter, 64);

            ImGui.TableNextColumn();
            if (ListChrome.DrawUndoButton(_undo))
                Undo();

            ImGui.TableNextColumn();
            if (total > 0)
            {
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
                if (ImGui.Button($"{Strings.List_ClearList}##clearList", new Vector2(-1, 0)))
                    _showClearConfirm = true;
                ImGui.PopStyleColor();
            }

            ImGui.EndTable();
        }

        private void DrawModeButton(Configuration.IgnoredItem item, int visibleRow)
        {
            var tooltip = _paint.IsOrigin(visibleRow) ? "" : GetModeTooltip(item);

            CellActionButton.DrawIcon(GetModeIcon(item), "mode", tooltip, () =>
            {
                var next = NextMode(item.IgnoreEntrust, item.IgnoreWithdraw);
                var name = _helper.GetItemName(item.ItemId);
                _undo.Capture(_configuration.IgnoreList, () => Loc.Format(nameof(Strings.List_UndoSetOne), name, GetModeLabel(next.Entrust, next.Withdraw)));
                CycleMode(item);
                _modeRevision++;
                _helper.Configuration.Save();
            });

            if (ImGui.IsItemActivated())
                StartPaint(visibleRow, item);

            if (!_paint.ShouldPaint(PaintColumn.Mode, visibleRow))
                return;

            if (item.IgnoreEntrust == _paintEntrust && item.IgnoreWithdraw == _paintWithdraw)
                return;

            if (_paintCount == 0)
                _undo.Capture(_configuration.IgnoreList);

            item.IgnoreEntrust = _paintEntrust;
            item.IgnoreWithdraw = _paintWithdraw;
            _modeRevision++;
            _paintCount++;
        }

        private void StartPaint(int visibleRow, Configuration.IgnoredItem item)
        {
            _paint.Start(PaintColumn.Mode, visibleRow);
            _paintEntrust = item.IgnoreEntrust;
            _paintWithdraw = item.IgnoreWithdraw;
            _paintCount = 0;
        }

        private void FinishPaint()
        {
            if (!_paint.EndedThisFrame() || _paintCount == 0)
                return;

            _undo.Relabel(ListChrome.CountLabel(nameof(Strings.List_UndoPaint), _paintCount));
            _configuration.Save();
        }

        private static void CycleMode(Configuration.IgnoredItem item)
        {
            var next = NextMode(item.IgnoreEntrust, item.IgnoreWithdraw);
            item.IgnoreEntrust = next.Entrust;
            item.IgnoreWithdraw = next.Withdraw;
        }

        private static (bool Entrust, bool Withdraw) NextMode(bool deposit, bool withdraw)
        {
            if (!deposit && withdraw)
                return (true, false);

            if (deposit && !withdraw)
                return (true, true);

            return (false, true);
        }

        private static string GetModeLabel(bool deposit, bool withdraw)
        {
            if (deposit && withdraw) return Strings.Ignore_ModeBoth;
            if (deposit) return Strings.Ignore_ModeDeposit;
            if (withdraw) return Strings.Ignore_ModeWithdraw;
            return Strings.Ignore_ModeNone;
        }

        private static bool IsIgnored(Configuration.IgnoredItem item)
        {
            return item.IgnoreEntrust || item.IgnoreWithdraw;
        }

        private static string GetModeTooltip(Configuration.IgnoredItem item)
        {
            if (item.IgnoreEntrust && item.IgnoreWithdraw) return Strings.Ignore_ModeTooltipBoth;
            if (item.IgnoreEntrust) return Strings.Ignore_ModeTooltipDeposit;
            if (item.IgnoreWithdraw) return Strings.Ignore_ModeTooltipWithdraw;
            return Strings.Ignore_ModeTooltipNone;
        }

        private static FontAwesomeIcon GetModeIcon(Configuration.IgnoredItem item)
        {
            if (item.IgnoreEntrust && item.IgnoreWithdraw) return FontAwesomeIcon.ArrowsAltV;
            if (item.IgnoreEntrust) return FontAwesomeIcon.ArrowDown;
            return FontAwesomeIcon.ArrowUp;
        }

        private void DrawSearchBox()
        {
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0, 0, 0, 1f));
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.2f, 0.2f, 0.2f, 1f));

            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
            if (ImGui.BeginCombo("##ignoreSearch", Strings.Ignore_SearchHint, ImGuiComboFlags.HeightLarge))
            {
                ImGui.PopStyleColor(2);
                ImGui.SetNextItemWidth(-1);
                ImGui.InputText("##igSearchIn", ref _ignoreSearchFilter, 64);
                UpdateSearchCache();

                if (_categoryResults.Count > 0)
                {
                    for (var i = 0; i < _categoryResults.Count; i++)
                    {
                        var category = _categoryResults[i];
                        if (ImGui.Selectable($"{category.Name}##cat{category.Id}", false))
                        {
                            _pendingCategory = category;
                            _showCategoryConfirm = true;
                            ImGui.CloseCurrentPopup();
                        }

                        ListChrome.DrawTrailingLabel(_categoryLabels[i]);
                    }

                    ImGui.Separator();
                }

                if (_filteredItemsCache.Length > 0)
                {
                    foreach (var item in _filteredItemsCache)
                    {
                        bool alreadyHeld = _helper.Configuration.IgnoreList.Any(x => x.ItemId == item.RowId);

                        if (ImGui.Selectable(item.Name.ToString(), false))
                        {
                            AddItemToIgnore(item);
                            ImGui.CloseCurrentPopup();
                        }

                        if (alreadyHeld)
                            ListChrome.DrawInListMarker();
                    }
                }
                else if (_categoryResults.Count == 0)
                {
                    ImGui.TextDisabled(Strings.List_NoResults);
                }
                ImGui.EndCombo();
            }
            else
            {
                ImGui.PopStyleColor(2);
            }
        }

        private void UpdateSearchCache()
        {
            if (_ignoreSearchFilter == _lastSearch && _searchVersion == Loc.Version) return;

            _lastSearch = _ignoreSearchFilter;
            _searchVersion = Loc.Version;
            CategoryResolver.Match(_ignoreSearchFilter, _categoryResults);
            _categoryLabels.Clear();
            foreach (var category in _categoryResults)
                _categoryLabels.Add(Loc.Format(nameof(Strings.List_AddAll), category.Count));
            var sheet = Plugin.Data.GetExcelSheet<Item>();
            if (sheet != null && !string.IsNullOrEmpty(_ignoreSearchFilter))
            {
                _filteredItemsCache = sheet.Where(i =>
                {
                    var name = i.Name.ToString();
                    if (string.IsNullOrEmpty(name)) return false;
                    if (!name.Contains(_ignoreSearchFilter, StringComparison.OrdinalIgnoreCase)) return false;
                    return ItemListEligibility.IsAllowed(i);
                }).Take(20).ToArray();
            }
            else
            {
                _filteredItemsCache = Array.Empty<Item>();
            }
        }

        private void AddItemToIgnore(Item item)
        {
            AddItems(new[] { item.RowId });
            ClearSearch();
        }

        private int AddItems(IReadOnlyList<uint> itemIds)
        {
            var held = new HashSet<uint>();
            foreach (var existing in _helper.Configuration.IgnoreList)
                held.Add(existing.ItemId);

            var added = 0;
            foreach (var itemId in itemIds)
            {
                if (!held.Add(itemId))
                    continue;

                _helper.Configuration.IgnoreList.Add(new Configuration.IgnoredItem
                {
                    ItemId = itemId,
                    Name = _helper.GetItemName(itemId),
                    IgnoreEntrust = true,
                    IgnoreWithdraw = true
                });
                added++;
            }

            if (added > 0)
            {
                _helper.Configuration.IgnoreList.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                _helper.Configuration.Save();
            }

            return added;
        }

        private void ClearSearch()
        {
            _ignoreSearchFilter = string.Empty;
            _listFilter = string.Empty;
            UpdateSearchCache();
        }

        private void AddCategory(CategoryResolver.CategoryMatch category)
        {
            var ids = CategoryResolver.GetItemIds(category.Id);
            _undo.Capture(_configuration.IgnoreList);
            var added = AddItems(ids);
            var skipped = ids.Count - added;

            if (added == 0)
                _undo.Discard();
            else
                _undo.Relabel(() => Loc.Format(nameof(Strings.Ignore_UndoAddCategory), added, category.Name));

            if (added == 0)
                Chat.Result(Loc.GameFormat(nameof(Strings.Chat_CategoryAlreadyIgnored), ids.Count, category.Name));
            else if (skipped > 0)
                Chat.Result(Loc.GameFormat(nameof(Strings.Chat_CategoryIgnoringDupes), added, category.Name, skipped));
            else
                Chat.Result(Loc.GameFormat(nameof(Strings.Chat_CategoryIgnoring), added, category.Name));

            ClearSearch();
        }

        private void DrawPresets()
        {
            float avail = ImGui.GetContentRegionAvail().X;
            ImGui.SetNextItemWidth(avail * 0.45f);

            if (ImGui.BeginCombo("##ignorePresetSel", string.IsNullOrEmpty(_selectedPresetName) ? Strings.List_LoadPreset : _selectedPresetName))
            {
                foreach (var presetName in _helper.Configuration.IgnorePresets.Keys)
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
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Ignore_SavePresetHelp);

            ImGui.SameLine(0, 5);

            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.8f, 0.2f, 0.2f, 1f));
            ImGui.PushFont(UiBuilder.IconFont);
            if (ImGui.Button(FontAwesomeIcon.Trash.ToIconString()) && !string.IsNullOrEmpty(_selectedPresetName))
            {
                if (_helper.Configuration.IgnorePresets.ContainsKey(_selectedPresetName))
                {
                    _helper.Configuration.IgnorePresets.Remove(_selectedPresetName);
                    _helper.Configuration.Save();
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
                if (Common.ExportHelper.Export(Common.ExportHelper.IgnoreListPrefix, _helper.Configuration.IgnoreList))
                {
                    Chat.Result(Loc.GameText(nameof(Strings.Chat_IgnoreCopied)));
                }
                else
                {
                    Chat.Warn(Loc.GameText(nameof(Strings.Chat_IgnoreExportFailed)));
                }
            }
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.List_ExportHelp);

            ImGui.SameLine(0, 5);

            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
            if (ImGui.Button($"{Strings.List_Import}##import"))
            {
                var (result, data) = Common.ExportHelper.Import<List<Configuration.IgnoredItem>>(Common.ExportHelper.IgnoreListPrefix);
                if (result == Common.ExportHelper.ImportResult.Success && data != null)
                {
                    var skipped = data.RemoveAll(x => Common.ItemListEligibility.IsIneligible(x.ItemId));
                    _helper.Configuration.IgnoreList = data;
                    _helper.Configuration.Save();
                    Chat.Result(Loc.GameFormat(nameof(Strings.Chat_IgnoreImported), data.Count));
                    if (skipped > 0)
                        Chat.Result(Loc.GameFormat(nameof(Strings.Chat_IgnoreImportSkipped), skipped));
                }
                else
                {
                    Chat.Warn(Common.ExportHelper.GetErrorMessage(result, Loc.GameText(nameof(Strings.Settings_TabIgnore))));
                }
            }
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.List_ImportHelp);
        }

        private void LoadPreset(string name)
        {
            if (_configuration.IgnorePresets.TryGetValue(name, out var items))
            {
                _selectedPresetName = name;
                _configuration.IgnoreList = items
                    .Where(x => !Common.ItemListEligibility.IsIneligible(x.ItemId))
                    .Select(x => x.Clone()).ToList();
                _configuration.Save();
            }
        }

        private void DrawSavePresetModal()
        {
            if (_showSavePresetModal) ImGui.OpenPopup($"{Strings.Ignore_SavePresetTitle}###{nameof(Strings.Ignore_SavePresetTitle)}");

            if (ImGui.BeginPopupModal($"{Strings.Ignore_SavePresetTitle}###{nameof(Strings.Ignore_SavePresetTitle)}", ref _showSavePresetModal, ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted(Strings.List_EnterPresetName);
                ImGui.InputText("##igPresetName", ref _presetNameInput, 64);

                ImGui.Spacing();

                var buttonWidth = TextFit.Button(Strings.Common_Cancel, TextFit.Button(Strings.Common_Save, 120));
                if (ImGui.Button($"{Strings.Common_Save}##save", new Vector2(buttonWidth, 0)))
                {
                    if (!string.IsNullOrWhiteSpace(_presetNameInput))
                    {
                        var listCopy = _configuration.IgnoreList.Select(x => x.Clone()).ToList();

                        _configuration.IgnorePresets[_presetNameInput] = listCopy;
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
    }
}
