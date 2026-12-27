using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Lumina.Excel.Sheets;
using FCCH.GameData;
using FCCH.Managers;
using FCCH.Common;
using FCCH.Localization;
using System.Globalization;

namespace FCCH.UI
{
    public class CustomTab
    {
        private readonly ChestHelper _helper;
        private readonly Configuration _configuration;
        private const string NumericColumnSample = "12345678";

        private string _searchFilter = "";
        private string _listFilter = "";
        private bool _showClearConfirm = false;

        private Item[] _searchResults = Array.Empty<Item>();
        private string _lastSearch = "";

        private readonly List<CategoryResolver.CategoryMatch> _categoryResults = new();
        private CategoryResolver.CategoryMatch _pendingCategory;
        private CategoryResolver.CategoryMatch? _clickedCategory;
        private bool _showCategoryConfirm = false;

        private readonly List<(WithdrawItem Item, int Index, string Name)> _visible = new();
        private List<WithdrawItem> _viewSource = new();
        private string _viewFilter = "";
        private int _viewCount = -1;
        private readonly Loc.Cached<int, int> _countText = new();
        private readonly Loc.Cached<string> _noMatchText = new();
        private readonly Loc.Cached<int, string> _confirmBody = new();
        private readonly Loc.Cached<int> _confirmButton = new();
        private readonly Loc.Cached<long, long> _haveTooltip = new();
        private readonly List<string> _categoryLabels = new();
        private int _searchVersion = -1;

        private string _presetNameInput = "";
        private string _selectedPresetName = "";
        private bool _showSavePresetModal = false;

        private readonly UndoStack<WithdrawItem> _undo = new(x => x.Clone());
        private readonly BulkPaint _paint = new();
        private CustomItemMode _paintMode;
        private bool _paintMax;
        private int _paintCount;

        private int _qtyBefore;
        private bool _qtyCaptured;

        private int _modeRevision;
        private int _viewRevision = -1;
        private CustomItemMode _headerMode;
        private bool _headerModeMixed;
        private bool _headerMax;
        private bool _headerMaxMixed;
        private bool _showHeaderModeConfirm;
        private bool _showHeaderMaxConfirm;

        public CustomTab(ChestHelper helper, Configuration configuration)
        {
            _helper = helper;
            _configuration = configuration;
        }

        public void Draw()
        {
            DrawPresets();
            DrawSearchBox();
            ImGui.Separator();

            int itemCount = _configuration.WithdrawItems.Count;
            _paint.BeginFrame();
            RefreshView();

            DrawListHeader(itemCount);

            if (ImGui.BeginChild("CustomItemsList", new Vector2(0, ImGui.GetContentRegionAvail().Y), true))
            {
                if (itemCount == 0)
                {
                    ImGui.TextDisabled(Strings.Custom_Empty);
                }
                else if (_visible.Count == 0)
                {
                    ImGui.TextDisabled(_noMatchText.Get(nameof(Strings.List_NoMatch), _listFilter));
                }
                else if (ImGui.BeginTable("CustomItemsTable", 6, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY))
                {
                    float numericColumnWidth = Math.Max(ImGui.CalcTextSize(NumericColumnSample).X + ImGui.GetStyle().FramePadding.X * 2,
                        Math.Max(ImGui.CalcTextSize(Strings.Custom_HeaderQty).X, ImGui.CalcTextSize(Strings.Custom_HeaderHave).X));

                    ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, numericColumnWidth);
                    ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, numericColumnWidth);
                    ImGui.TableSetupColumn("Mode", ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.List_HeaderMode, CellActionButton.ColumnWidth));
                    ImGui.TableSetupColumn("Max", ImGuiTableColumnFlags.WidthFixed, TextFit.Column(Strings.Custom_HeaderMax, CellActionButton.ColumnWidth));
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
                            ImGui.PushID($"c_item_{row.Index}");
                            DrawItemRow(row.Item, row.Index, row.Name, i);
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
                var body = _confirmBody.Get(nameof(Strings.Custom_ConfirmCategory), _pendingCategory.Count, _pendingCategory.Name);
                var button = _confirmButton.Get(nameof(Strings.Custom_ConfirmCategoryButton), _pendingCategory.Count);
                if (ListChrome.DrawConfirm(Strings.Custom_ConfirmCategoryTitle, nameof(Strings.Custom_ConfirmCategoryTitle), body, button, ref _showCategoryConfirm))
                    AddCategory(_pendingCategory);
            }

            if (_showHeaderModeConfirm)
            {
                var body = _confirmBody.Get(nameof(Strings.List_ConfirmSetAll), _visible.Count, GetModeLabel(NextHeaderMode()));
                var button = _confirmButton.Get(nameof(Strings.List_ConfirmSetButton), _visible.Count);
                if (ListChrome.DrawConfirm(Strings.Custom_ConfirmModeTitle, nameof(Strings.Custom_ConfirmModeTitle), body, button, ref _showHeaderModeConfirm))
                    ApplyHeaderMode();
            }

            if (_showHeaderMaxConfirm)
            {
                var body = _confirmBody.Get(nameof(Strings.List_ConfirmSetAll), _visible.Count, MaxTargetLabel(NextHeaderMax()));
                var button = _confirmButton.Get(nameof(Strings.List_ConfirmSetButton), _visible.Count);
                if (ListChrome.DrawConfirm(Strings.Custom_ConfirmMaxTitle, nameof(Strings.Custom_ConfirmMaxTitle), body, button, ref _showHeaderMaxConfirm))
                    ApplyHeaderMax();
            }

            if (_showClearConfirm
                && ListChrome.DrawConfirm(Strings.Custom_ConfirmClearTitle, nameof(Strings.Custom_ConfirmClearTitle),
                    _confirmBody.Get(nameof(Strings.Custom_ConfirmClear), itemCount, ""), Strings.List_ClearList, ref _showClearConfirm))
            {
                _undo.Capture(_configuration.WithdrawItems, ListChrome.CountLabel(nameof(Strings.List_UndoClear), itemCount));
                _configuration.WithdrawItems.Clear();
                _listFilter = "";
                _configuration.Save();
            }
        }

        private void Undo()
        {
            _configuration.WithdrawItems = _undo.Pop();
            _configuration.Save();
        }

        private void RefreshView()
        {
            var source = _configuration.WithdrawItems;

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

        private void DrawTableHeaders()
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);

            ImGui.TableSetColumnIndex(0);
            ImGui.TableHeader(Strings.List_HeaderItem);

            ImGui.TableSetColumnIndex(1);
            ImGui.TableHeader(Strings.Custom_HeaderQty);

            ImGui.TableSetColumnIndex(2);
            ImGui.TableHeader(Strings.Custom_HeaderHave);

            ImGui.TableSetColumnIndex(3);
            ImGui.TableHeader(Strings.List_HeaderMode);
            if (ImGui.IsItemClicked())
                RequestHeaderMode();
            if (ImGui.IsItemHovered())
                TextFit.ShowTooltip(BulkHeader.Tooltip(_visible.Count, _viewCount, GetModeLabel(NextHeaderMode()), _headerModeMixed));

            ImGui.TableSetColumnIndex(4);
            ImGui.TableHeader(Strings.Custom_HeaderMax);
            if (ImGui.IsItemClicked())
                RequestHeaderMax();
            if (ImGui.IsItemHovered())
                TextFit.ShowTooltip(BulkHeader.Tooltip(_visible.Count, _viewCount, MaxTargetLabel(NextHeaderMax()), _headerMaxMixed));

            ImGui.TableSetColumnIndex(5);
            ImGui.TableHeader("");
        }

        private CustomItemMode NextHeaderMode()
        {
            return _headerModeMixed ? CustomItemMode.Withdraw : WithdrawItem.NextMode(_headerMode);
        }

        private bool NextHeaderMax()
        {
            return _headerMaxMixed || !_headerMax;
        }

        private static string MaxTargetLabel(bool max)
        {
            return max ? Strings.Custom_TargetMax : Strings.Custom_TargetSetQuantity;
        }

        private void RequestHeaderMode()
        {
            if (_visible.Count > BulkHeader.ConfirmThreshold)
                _showHeaderModeConfirm = true;
            else
                ApplyHeaderMode();
        }

        private void RequestHeaderMax()
        {
            if (_visible.Count > BulkHeader.ConfirmThreshold)
                _showHeaderMaxConfirm = true;
            else
                ApplyHeaderMax();
        }

        private void ApplyHeaderMode()
        {
            var target = NextHeaderMode();
            _undo.Capture(_configuration.WithdrawItems);

            var changed = 0;
            for (var i = 0; i < _visible.Count; i++)
            {
                if (_visible[i].Item.Mode == target)
                    continue;

                _visible[i].Item.Mode = target;
                changed++;
            }

            if (changed == 0)
            {
                _undo.Discard();
                return;
            }

            _undo.Relabel(() => Loc.Format(nameof(Strings.List_UndoSetMany), changed, GetModeLabel(target)));
            _modeRevision++;
            _configuration.Save();
        }

        private void ApplyHeaderMax()
        {
            var target = NextHeaderMax();
            _undo.Capture(_configuration.WithdrawItems);

            var changed = 0;
            for (var i = 0; i < _visible.Count; i++)
            {
                if (_visible[i].Item.AlwaysMax == target)
                    continue;

                _visible[i].Item.AlwaysMax = target;
                changed++;
            }

            if (changed == 0)
            {
                _undo.Discard();
                return;
            }

            _undo.Relabel(() => Loc.Format(nameof(Strings.List_UndoSetMany), changed, MaxTargetLabel(target)));
            _modeRevision++;
            _configuration.Save();
        }

        private void RefreshHeaderState()
        {
            _headerModeMixed = false;
            _headerMaxMixed = false;

            if (_visible.Count == 0)
                return;

            _headerMode = _visible[0].Item.Mode;
            _headerMax = _visible[0].Item.AlwaysMax;

            for (var i = 1; i < _visible.Count; i++)
            {
                if (_visible[i].Item.Mode != _headerMode)
                    _headerModeMixed = true;

                if (_visible[i].Item.AlwaysMax != _headerMax)
                    _headerMaxMixed = true;

                if (_headerModeMixed && _headerMaxMixed)
                    return;
            }
        }

        private void DrawListHeader(int total)
        {
            if (!ImGui.BeginTable("##customHeader", 4))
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
            ImGui.InputTextWithHint("##customListFilter", Strings.List_FilterHint, ref _listFilter, 64);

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

        private void DrawSearchBox()
        {
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0, 0, 0, 1f));
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.2f, 0.2f, 0.2f, 1f));

            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
            if (ImGui.BeginCombo("##addItemSearch", Strings.Custom_SearchHint, ImGuiComboFlags.HeightLarge))
            {
                ImGui.PopStyleColor(2);
                ImGui.SetNextItemWidth(-1);
                ImGui.InputText("##searchIn", ref _searchFilter, 64);
                UpdateSearchCache();

                if (_categoryResults.Count > 0)
                {
                    for (var i = 0; i < _categoryResults.Count; i++)
                    {
                        var category = _categoryResults[i];
                        if (ImGui.Selectable($"{category.Name}##cat{category.Id}", false))
                        {
                            _clickedCategory = category;
                            ImGui.CloseCurrentPopup();
                        }

                        ListChrome.DrawTrailingLabel(_categoryLabels[i]);
                    }

                    ImGui.Separator();
                }

                if (_searchResults.Length > 0)
                {
                    foreach (var item in _searchResults)
                    {
                        bool alreadyHeld = _configuration.WithdrawItems.Any(x => x.ItemId == item.RowId);

                        if (ImGui.Selectable(item.Name.ToString(), false))
                        {
                            AddItem(item);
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

            if (!_clickedCategory.HasValue)
                return;

            var clicked = _clickedCategory.Value;
            _clickedCategory = null;

            if (clicked.Count > BulkHeader.ConfirmThreshold)
            {
                _pendingCategory = clicked;
                _showCategoryConfirm = true;
                return;
            }

            AddCategory(clicked);
        }

        private void UpdateSearchCache()
        {
            if (_searchFilter == _lastSearch && _searchVersion == Loc.Version)
                return;

            _lastSearch = _searchFilter;
            _searchVersion = Loc.Version;
            CategoryResolver.Match(_searchFilter, _categoryResults);
            _categoryLabels.Clear();
            foreach (var category in _categoryResults)
                _categoryLabels.Add(Loc.Format(nameof(Strings.List_AddAll), category.Count));
            var sheet = Plugin.Data.GetExcelSheet<Item>();

            if (sheet != null && !string.IsNullOrEmpty(_searchFilter))
            {
                _searchResults = sheet.Where(i =>
                {
                    var name = i.Name.ToString();
                    if (string.IsNullOrEmpty(name)) return false;
                    if (!name.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase)) return false;
                    return ItemListEligibility.IsAllowed(i);
                }).Take(20).ToArray();
            }
            else
            {
                _searchResults = Array.Empty<Item>();
            }
        }

        private void AddItem(Item item)
        {
            AddItems(new[] { item.RowId });
            ClearSearch();
        }

        private int AddItems(IReadOnlyList<uint> itemIds)
        {
            var held = new HashSet<uint>();
            foreach (var existing in _configuration.WithdrawItems)
                held.Add(existing.ItemId);

            var added = 0;
            foreach (var itemId in itemIds)
            {
                if (!held.Add(itemId))
                    continue;

                _configuration.WithdrawItems.Add(new WithdrawItem { ItemId = itemId, Quantity = 1 });
                added++;
            }

            if (added > 0)
            {
                _configuration.WithdrawItems.Sort((a, b) => string.Compare(_helper.GetItemName(a.ItemId), _helper.GetItemName(b.ItemId), StringComparison.OrdinalIgnoreCase));
                _configuration.Save();
            }

            return added;
        }

        private void ClearSearch()
        {
            _searchFilter = "";
            _listFilter = "";
            UpdateSearchCache();
        }

        private void AddCategory(CategoryResolver.CategoryMatch category)
        {
            var ids = CategoryResolver.GetItemIds(category.Id);
            _undo.Capture(_configuration.WithdrawItems);
            var added = AddItems(ids);
            var skipped = ids.Count - added;

            if (added == 0)
                _undo.Discard();
            else
                _undo.Relabel(() => Loc.Format(nameof(Strings.Custom_UndoAddCategory), added, category.Name));

            if (added == 0)
                Chat.Result(Loc.GameFormat(nameof(Strings.Chat_CategoryAlreadyInList), ids.Count, category.Name));
            else if (skipped > 0)
                Chat.Result(Loc.GameFormat(nameof(Strings.Chat_CategoryAddedDupes), added, category.Name, skipped));
            else
                Chat.Result(Loc.GameFormat(nameof(Strings.Chat_CategoryAdded), added, category.Name));

            ClearSearch();
        }

        private void DrawItemRow(WithdrawItem item, int index, string itemName, int visibleRow)
        {
            ImGui.TableNextRow();

            long chestHave = _helper.GetItemCountInChest(item.ItemId);
            long inventoryHave = _helper.GetItemCountInPlayerInventory(item.ItemId);
            bool insufficient = IsInsufficient(item, chestHave, inventoryHave);

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            if (insufficient)
            {
                ItemNameDisplay.TextColored(item.ItemId, itemName, ImGuiColors.DalamudOrange, _configuration);
            }
            else
            {
                ItemNameDisplay.Text(item.ItemId, itemName, _configuration);
            }

            ImGui.TableNextColumn();
            int maxLimit = 249750;
            var sheetItem = Plugin.Data.GetExcelSheet<Item>()?.GetRow(item.ItemId);
            if (sheetItem != null && sheetItem.Value.StackSize > 999) maxLimit = 9999;

            DrawQuantity(item, maxLimit, itemName);

            ImGui.TableNextColumn();
            DrawHave(item, chestHave, inventoryHave, insufficient);

            ImGui.TableNextColumn();
            DrawModeButton(item, visibleRow);

            ImGui.TableNextColumn();
            DrawMaxToggle(item, index, visibleRow);

            ImGui.TableNextColumn();
            DrawDeleteButton(index);
        }

        private void DrawQuantity(WithdrawItem item, int maxLimit, string itemName)
        {
            if (item.AlwaysMax)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(Strings.Custom_QtyMax);
                return;
            }

            int qty = item.Quantity;
            ImGui.SetNextItemWidth(-1);
            var edited = ImGui.InputInt("##qty", ref qty, 0);

            if (ImGui.IsItemActivated())
            {
                _qtyBefore = item.Quantity;
                _qtyCaptured = false;
            }

            if (edited)
            {
                qty = Math.Max(1, qty);
                qty = Math.Min(maxLimit, qty);

                if (!_qtyCaptured && qty != _qtyBefore)
                {
                    item.Quantity = _qtyBefore;
                    _undo.Capture(_configuration.WithdrawItems);
                    _qtyCaptured = true;
                }

                item.Quantity = qty;
                _configuration.Save();
            }

            if (_qtyCaptured && ImGui.IsItemDeactivated())
            {
                var name = itemName;
                var quantity = item.Quantity;
                _undo.Relabel(() => Loc.Format(nameof(Strings.Custom_UndoSetQuantity), name, quantity));
                _qtyCaptured = false;
            }
        }

        private void DrawHave(WithdrawItem item, long chestHave, long inventoryHave, bool insufficient)
        {
            var text = item.Mode switch
            {
                CustomItemMode.Deposit => FormatCount(inventoryHave),
                CustomItemMode.Both => FormatSplitCount(chestHave, inventoryHave),
                _ => FormatCount(chestHave)
            };

            if (insufficient)
            {
                ImGui.TextColored(ImGuiColors.DalamudRed, text);
            }
            else
            {
                ImGui.TextColored(ImGuiColors.HealerGreen, text);
            }

            if (!ImGui.IsItemHovered())
                return;

            if (item.Mode == CustomItemMode.Both)
            {
                TextFit.ShowTooltip(_haveTooltip.Get(nameof(Strings.Custom_HaveSplit), chestHave, inventoryHave));
                return;
            }

            var exact = (item.Mode == CustomItemMode.Deposit ? inventoryHave : chestHave).ToString(CultureInfo.InvariantCulture);
            if (text != exact)
                TextFit.ShowTooltip(exact);
        }

        private void DrawModeButton(WithdrawItem item, int visibleRow)
        {
            var tooltip = _paint.IsOrigin(visibleRow) ? "" : GetModeTooltip(item.Mode);

            CellActionButton.DrawIcon(GetModeIcon(item.Mode), "mode", tooltip, () =>
            {
                var name = GetRowName(item);
                var next = WithdrawItem.NextMode(item.Mode);
                _undo.Capture(_configuration.WithdrawItems, () => Loc.Format(nameof(Strings.List_UndoSetOne), name, GetModeLabel(next)));
                item.CycleMode();
                _modeRevision++;
                _configuration.Save();
            });

            if (ImGui.IsItemActivated())
                StartPaint(PaintColumn.Mode, visibleRow, item);

            if (_paint.ShouldPaint(PaintColumn.Mode, visibleRow) && item.Mode != _paintMode)
            {
                CaptureOnFirstPaint();
                item.Mode = _paintMode;
                _modeRevision++;
                _paintCount++;
            }
        }

        private void DrawMaxToggle(WithdrawItem item, int index, int visibleRow)
        {
            var tooltip = _paint.IsOrigin(visibleRow) ? "" : Strings.Custom_MaxTooltip;

            CellActionButton.DrawText("M", $"max{index}", tooltip, () =>
            {
                var name = GetRowName(item);
                var max = !item.AlwaysMax;
                _undo.Capture(_configuration.WithdrawItems, () => Loc.Format(nameof(Strings.List_UndoSetOne), name, MaxTargetLabel(max)));
                item.AlwaysMax = !item.AlwaysMax;
                _modeRevision++;
                _configuration.Save();
            }, item.AlwaysMax);

            if (ImGui.IsItemActivated())
                StartPaint(PaintColumn.Max, visibleRow, item);

            if (_paint.ShouldPaint(PaintColumn.Max, visibleRow) && item.AlwaysMax != _paintMax)
            {
                CaptureOnFirstPaint();
                item.AlwaysMax = _paintMax;
                _modeRevision++;
                _paintCount++;
            }
        }

        private void StartPaint(PaintColumn column, int visibleRow, WithdrawItem item)
        {
            _paint.Start(column, visibleRow);
            _paintMode = item.Mode;
            _paintMax = item.AlwaysMax;
            _paintCount = 0;
        }

        private void CaptureOnFirstPaint()
        {
            if (_paintCount == 0)
                _undo.Capture(_configuration.WithdrawItems);
        }

        private void FinishPaint()
        {
            if (!_paint.EndedThisFrame() || _paintCount == 0)
                return;

            _undo.Relabel(ListChrome.CountLabel(nameof(Strings.List_UndoPaint), _paintCount));
            _configuration.Save();
        }

        private void DrawDeleteButton(int index)
        {
            CellActionButton.DrawIcon(FontAwesomeIcon.Minus, "delete", Strings.List_Remove, () =>
            {
                var name = GetRowName(_configuration.WithdrawItems[index]);
                _undo.Capture(_configuration.WithdrawItems, () => Loc.Format(nameof(Strings.List_UndoRemove), name));
                _configuration.WithdrawItems.RemoveAt(index);
                _configuration.Save();
            }, true);
        }

        private string GetRowName(WithdrawItem item)
        {
            return _helper.GetItemName(item.ItemId);
        }

        private bool IsInsufficient(WithdrawItem item, long chestHave, long inventoryHave)
        {
            if (item.AlwaysMax) return false;

            return item.Mode switch
            {
                CustomItemMode.Deposit => inventoryHave < item.Quantity,
                CustomItemMode.Both => chestHave < item.Quantity || inventoryHave < item.Quantity,
                _ => chestHave < item.Quantity
            };
        }

        private static string GetModeLabel(CustomItemMode mode)
        {
            return mode switch
            {
                CustomItemMode.Deposit => Strings.Custom_ModeDeposit,
                CustomItemMode.Both => Strings.Custom_ModeBoth,
                _ => Strings.Custom_ModeWithdraw
            };
        }

        private static string GetModeTooltip(CustomItemMode mode)
        {
            return mode switch
            {
                CustomItemMode.Deposit => Strings.Custom_ModeTooltipDeposit,
                CustomItemMode.Both => Strings.Custom_ModeTooltipBoth,
                _ => Strings.Custom_ModeTooltipWithdraw
            };
        }

        private static FontAwesomeIcon GetModeIcon(CustomItemMode mode)
        {
            return mode switch
            {
                CustomItemMode.Deposit => FontAwesomeIcon.ArrowDown,
                CustomItemMode.Both => FontAwesomeIcon.ArrowsAltV,
                _ => FontAwesomeIcon.ArrowUp
            };
        }

        private static string FormatCount(long value)
        {
            if (value <= 99999999) return value.ToString(CultureInfo.InvariantCulture);
            if (value < 10000000) return string.Create(CultureInfo.InvariantCulture, $"{value / 1000000.0:0.#}m");
            if (value < 1000000000) return string.Create(CultureInfo.InvariantCulture, $"{value / 1000000}m");
            return string.Create(CultureInfo.InvariantCulture, $"{value / 1000000000.0:0.#}b");
        }

        private static string FormatSplitCount(long left, long right)
        {
            var leftText = left.ToString(CultureInfo.InvariantCulture);
            var rightText = right.ToString(CultureInfo.InvariantCulture);
            if (leftText.Length + rightText.Length <= 8)
                return $"{leftText}/{rightText}";

            return $"{FormatShortCount(left)}/{FormatShortCount(right)}";
        }

        private static string FormatShortCount(long value)
        {
            if (value < 1000) return value.ToString(CultureInfo.InvariantCulture);
            if (value < 1000000) return string.Create(CultureInfo.InvariantCulture, $"{value / 1000}k");
            if (value < 10000000) return string.Create(CultureInfo.InvariantCulture, $"{value / 1000000.0:0.#}m");
            if (value < 1000000000) return string.Create(CultureInfo.InvariantCulture, $"{value / 1000000}m");
            return string.Create(CultureInfo.InvariantCulture, $"{value / 1000000000.0:0.#}b");
        }

        private void DrawPresets()
        {
            float avail = ImGui.GetContentRegionAvail().X;
            ImGui.SetNextItemWidth(avail * 0.45f);

            if (ImGui.BeginCombo("##customPresetSel", string.IsNullOrEmpty(_selectedPresetName) ? Strings.List_LoadPreset : _selectedPresetName))
            {
                foreach (var presetName in _configuration.SinglePresets.Keys)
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
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Custom_SavePresetHelp);

            ImGui.SameLine(0, 5);

            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.8f, 0.2f, 0.2f, 1f));
            ImGui.PushFont(UiBuilder.IconFont);
            if (ImGui.Button(FontAwesomeIcon.Trash.ToIconString()) && !string.IsNullOrEmpty(_selectedPresetName))
            {
                if (_configuration.SinglePresets.ContainsKey(_selectedPresetName))
                {
                    _configuration.SinglePresets.Remove(_selectedPresetName);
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
                if (Common.ExportHelper.Export(Common.ExportHelper.SinglesListPrefix, _configuration.WithdrawItems))
                {
                    Chat.Result(Loc.GameText(nameof(Strings.Chat_CustomCopied)));
                }
                else
                {
                    Chat.Warn(Loc.GameText(nameof(Strings.Chat_CustomExportFailed)));
                }
            }
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.List_ExportHelp);

            ImGui.SameLine(0, 5);

            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
            if (ImGui.Button($"{Strings.List_Import}##import"))
            {
                var (result, data, skipped, unmatched) = Common.ExportHelper.ImportItemList();
                if (result == Common.ExportHelper.ImportResult.Success && data != null)
                {
                    var ineligible = data.RemoveAll(x => Common.ItemListEligibility.IsIneligible(x.ItemId));
                    if (data.Count == 0)
                    {
                        Chat.Warn(Loc.GameText(nameof(Strings.Chat_ImportNothing)));
                    }
                    else
                    {
                        _undo.Capture(_configuration.WithdrawItems, ListChrome.CountLabel(nameof(Strings.Custom_UndoImport), data.Count));
                        _configuration.WithdrawItems = data;
                        _configuration.Save();
                        Chat.Result(BuildImportReport(data.Count, skipped + ineligible, unmatched));
                    }
                }
                else
                {
                    Chat.Warn(Common.ExportHelper.GetErrorMessage(result, Loc.GameText(nameof(Strings.Settings_TabCustom))));
                }
            }
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Custom_ImportHelp);
        }

        private static string BuildImportReport(int imported, int skipped, List<string> unmatched)
        {
            var separator = Loc.GameText(nameof(Strings.Move_Separator));
            var line = Loc.GameFormat(nameof(Strings.Chat_Imported), imported);
            if (skipped > 0)
                line += separator + Loc.GameFormat(nameof(Strings.Chat_ImportSkipped), skipped);
            if (unmatched.Count > 0)
                line += separator + Loc.GameFormat(nameof(Strings.Chat_ImportNotFound), JoinNames(unmatched));
            return line + Loc.GameText(nameof(Strings.Move_End));
        }

        private static string JoinNames(List<string> names)
        {
            if (names.Count == 1)
                return names[0];
            if (names.Count == 2)
                return Loc.GameFormat(nameof(Strings.Chat_NamesTwo), names[0], names[1]);
            if (names.Count == 3)
                return Loc.GameFormat(nameof(Strings.Chat_NamesThree), names[0], names[1], names[2]);
            return Loc.GameFormat(nameof(Strings.Chat_NamesMore), names[0], names[1], names.Count - 2);
        }

        private void LoadPreset(string name)
        {
            if (_configuration.SinglePresets.TryGetValue(name, out var items))
            {
                _selectedPresetName = name;
                _configuration.WithdrawItems = items
                    .Where(x => !Common.ItemListEligibility.IsIneligible(x.ItemId))
                    .Select(x => x.Clone())
                    .ToList();
                _configuration.Save();
            }
        }

        private void DrawSavePresetModal()
        {
            if (_showSavePresetModal) ImGui.OpenPopup($"{Strings.Custom_SavePresetTitle}###{nameof(Strings.Custom_SavePresetTitle)}");

            if (ImGui.BeginPopupModal($"{Strings.Custom_SavePresetTitle}###{nameof(Strings.Custom_SavePresetTitle)}", ref _showSavePresetModal, ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted(Strings.List_EnterPresetName);
                ImGui.InputText("##presetName", ref _presetNameInput, 64);

                ImGui.Spacing();

                var buttonWidth = TextFit.Button(Strings.Common_Cancel, TextFit.Button(Strings.Common_Save, 120));
                if (ImGui.Button($"{Strings.Common_Save}##save", new Vector2(buttonWidth, 0)))
                {
                    if (!string.IsNullOrWhiteSpace(_presetNameInput))
                    {
                        var listCopy = _configuration.WithdrawItems.Select(x => x.Clone()).ToList();
                        _configuration.SinglePresets[_presetNameInput] = listCopy;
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
