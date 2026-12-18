using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Dalamud;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using FCCH;
using FCCH.Common;
using FCCH.Localization;
using FCCH.Managers;
using FCCH.Managers.Gil;
using FFXIVClientStructs.FFXIV.Client.Game;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Colors;
using Dalamud.Interface.ManagedFontAtlas;
using FCCH.Diagnostics;

namespace FCCH.UI
{
    public class GeneralTab : System.IDisposable
    {
        private const int SimplifiedChineseFontNo = 2;

        private readonly Configuration _configuration;
        private readonly FileDialogManager _fileDialogManager;
        private readonly ChestManager _chestManager;
        private readonly DragDropHelper<ToolbarButtonConfig> _toolbarButtonDrag = new("FCCHToolbarButton", x => x.Id.ToString());
        private string _activeGilField = string.Empty;
        private string _gilFieldBuffer = string.Empty;
        private readonly Dictionary<string, (uint Value, int Version, string Text)> _gilFieldText = new();
        private readonly Loc.Cached<string> _automaticLabel = new();
        private readonly Loc.Cached<string> _soundPathHint = new();
        private readonly Loc.Cached<uint, uint> _gilPreview = new();
        private readonly Loc.Cached<int, int> _toolbarButtonsHeader = new();
        private float _labelWidth;
        private readonly IFontHandle _namesFont;
        private bool _namesFontWarned;
        private string _glyphNote = "";
        private int _glyphNoteVersion = -1;
        private (int Version, char Missing) _glyphCheckLogged = (-1, '\0');

        public GeneralTab(Configuration configuration, FileDialogManager fileDialogManager, ChestManager chestManager)
        {
            _configuration = configuration;
            _fileDialogManager = fileDialogManager;
            _chestManager = chestManager;

            var glyphRanges = LanguageNameGlyphRanges();
            _namesFont = Plugin.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk =>
            {
                var font = tk.AddDalamudDefaultFont(UiBuilder.DefaultFontSizePx);
                tk.AddDalamudAssetFont(DalamudAsset.NotoSansCjkRegular, new SafeFontConfig
                {
                    SizePx = UiBuilder.DefaultFontSizePx,
                    FontNo = SimplifiedChineseFontNo,
                    GlyphRanges = glyphRanges,
                    MergeFont = font,
                });
                tk.Font = font;
            }));
        }

        public void Dispose()
        {
            _namesFont.Dispose();
        }

        private static ushort[] LanguageNameGlyphRanges()
        {
            var glyphs = new SortedSet<char>();
            foreach (var language in Loc.Languages)
            {
                var automatic = Strings.ResourceManager.GetString(nameof(Strings.General_LanguageAutomatic), CultureInfo.GetCultureInfo(language.CultureName));
                foreach (var c in language.NativeName + language.Tag + automatic)
                {
                    if (c >= 0x3000) glyphs.Add(c);
                }
            }

            var ranges = new ushort[glyphs.Count * 2 + 1];
            var i = 0;
            foreach (var c in glyphs)
            {
                ranges[i++] = c;
                ranges[i++] = c;
            }
            return ranges;
        }

        public void Draw()
        {
            if (ImGui.BeginChild("GeneralTabScroll", new Vector2(0, 0), true))
            {
                _labelWidth = LabelColumnWidth();

                if (DrawSection(Strings.General_Audio, nameof(Strings.General_Audio)) && BeginRows("audioRows"))
                {
                    DrawSettingRow(Strings.General_CompletionSound, () =>
                    {
                        bool playSound = _configuration.PlayCompletionSound;
                        if (ImGui.Checkbox("##complSound", ref playSound))
                        {
                            _configuration.PlayCompletionSound = playSound;
                            _configuration.Save();
                        }
                    });

                    DrawSettingRow(Strings.General_CustomSoundPath, () =>
                    {
                        string path = _configuration.CustomSoundPath;
                        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 35);
                        if (ImGui.InputTextWithHint("##soundPath", _soundPathHint.Get(nameof(Strings.General_CustomSoundPathHint), "Assets\\Completion.mp3"), ref path, 1000))
                        {
                            _configuration.CustomSoundPath = path;
                            _configuration.Save();
                        }
                        ImGui.SameLine();
                        ImGui.PushFont(UiBuilder.IconFont);
                        if (ImGui.Button(FontAwesomeIcon.Folder.ToIconString() + "##soundBrowse"))
                        {
                            _fileDialogManager.OpenFileDialog("Select Sound File", "Audio Files{.mp3,.wav}", (success, selectedPath) =>
                            {
                                if (success)
                                {
                                    _configuration.CustomSoundPath = selectedPath;
                                    _configuration.Save();
                                }
                            });
                        }
                        ImGui.PopFont();
                    });
                    ImGui.EndTable();
                }
                ImGui.Spacing();

                if (DrawSection(Strings.General_BehaviorRules, nameof(Strings.General_BehaviorRules)))
                {
                    DrawToggleGrid(new[]
                    {
                        new Toggle(Strings.General_CompactItemNames, Strings.General_CompactItemNamesHelp, "compactItemNames",
                            () => _configuration.CompactItemNames, v => _configuration.CompactItemNames = v),
                        new Toggle(Strings.General_ItemContextMenu, Strings.General_ItemContextMenuHelp, "itemContextMenu",
                            () => _configuration.EnableItemContextMenuEntries, v => _configuration.EnableItemContextMenuEntries = v),
                        new Toggle(Strings.General_LeaveOnePerStack, Strings.General_LeaveOnePerStackHelp, "leaveOne",
                            () => _configuration.LeaveOneItemPerStack, v => _configuration.LeaveOneItemPerStack = v),
                        new Toggle(Strings.General_LowerQualityOnDeposit, Strings.General_LowerQualityOnDepositHelp, "lowerQual",
                            () => _configuration.LowerQualityOnDeposit, v => _configuration.LowerQualityOnDeposit = v),
                        new Toggle(Strings.General_QuietChat, Strings.General_QuietChatHelp, "quietChat",
                            () => _configuration.QuietMode, v => _configuration.QuietMode = v),
                        new Toggle(Strings.General_SearchBar, Strings.General_SearchBarHelp, "searchBar",
                            () => _configuration.SearchBarEnabled, v => _configuration.SearchBarEnabled = v),
                        new Toggle(Strings.General_SkipDepositConfirm, "", "skipDep",
                            () => _configuration.DisableAskDepositAll, v => _configuration.DisableAskDepositAll = v),
                        new Toggle(Strings.General_SkipWithdrawConfirm, "", "skipWith",
                            () => _configuration.DisableAskWithdrawAll, v => _configuration.DisableAskWithdrawAll = v),
                    });
                }
                ImGui.Spacing();

                if (DrawSection(Strings.General_FastMove, nameof(Strings.General_FastMove)))
                {
                    DrawFastMoveRow();
                }
                ImGui.Spacing();

                if (DrawSection(Strings.General_Gil, nameof(Strings.General_Gil)))
                {
                    DrawGilRows();
                }
                ImGui.Spacing();

                if (DrawSection(Strings.General_Language, nameof(Strings.General_Language)))
                {
                    if (BeginRows("languageRows"))
                    {
                        DrawLanguageRow();
                        ImGui.EndTable();
                    }
                    DrawGlyphNote();
                }
                ImGui.Spacing();

                if (DrawSection(Strings.General_Timing, nameof(Strings.General_Timing)))
                {
                    DrawNoteBox("TimingWarning", Strings.General_TimingWarning);
                    ImGui.Spacing();

                    if (BeginRows("timingRows"))
                    {
                        DrawTimingRows();
                        ImGui.EndTable();
                    }
                }
                ImGui.Spacing();

                if (DrawSection(Strings.General_Toolbar, nameof(Strings.General_Toolbar)))
                {
                    if (BeginRows("toolbarRows"))
                    {
                        DrawToolbarRows();
                        ImGui.EndTable();
                    }
                    DrawToolbarButtonLayout();
                }
                ImGui.Spacing();

                if (DrawSection(Strings.General_Window, nameof(Strings.General_Window)) && BeginRows("windowRows"))
                {
                    DrawWindowRows();
                    ImGui.EndTable();
                }
                ImGui.Spacing();

                ImGui.Spacing();

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                float buttonWidth = TextFit.Button(Strings.General_ResetToDefaults, 130);
                ImGui.SetCursorPosX((ImGui.GetContentRegionAvail().X - buttonWidth) * 0.5f + ImGui.GetCursorPosX());
                var style = ImGui.GetStyle();
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, style.Colors[(int)ImGuiCol.TabHovered]);
                if (ImGui.Button($"{Strings.General_ResetToDefaults}##resetDefaults", new Vector2(buttonWidth, 0)))
                {
                    _configuration.PlayCompletionSound = false;
                    _configuration.CustomSoundPath = "";
                    _configuration.DisableAskDepositAll = false;
                    _configuration.DisableAskWithdrawAll = false;
                    _configuration.LowerQualityOnDeposit = false;
                    _configuration.LeaveOneItemPerStack = false;
                    _configuration.ToolbarLocked = true;
                    _configuration.ToolbarPosX = -1f;
                    _configuration.ToolbarPosY = -1f;
                    _configuration.ToolbarSnapToGrid = false;
                    _configuration.ResetToolbarButtons();
                    _configuration.MoveDelayInMs = 700;
                    _configuration.WithdrawDelayInMs = 700;
                    _configuration.CompactItemNames = true;
                    _configuration.EnableItemContextMenuEntries = false;
                    _configuration.QuietMode = false;
                    _configuration.IsWindowLocked = true;
                    _configuration.SettingsPosX = -1f;
                    _configuration.SettingsPosY = -1f;
                    _configuration.Language = "";
                    _configuration.Save();
                    Loc.Apply();
                }
                ImGui.PopStyleColor();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(Strings.General_ResetToDefaultsHelp);

            }
            ImGui.EndChild();
        }

        private void DrawTimingRows()
        {
            DrawSettingRow(Strings.General_DepositDelay, () =>
            {
                int depositDelay = _configuration.MoveDelayInMs;
                ImGui.SetNextItemWidth(180);
                if (ImGui.SliderInt("##depDelay", ref depositDelay, 700, 1500, "%d ms"))
                {
                    _configuration.MoveDelayInMs = depositDelay;
                    _configuration.Save();
                }
            });

            DrawSettingRow(Strings.General_WithdrawDelay, () =>
            {
                int withdrawDelay = _configuration.WithdrawDelayInMs;
                ImGui.SetNextItemWidth(180);
                if (ImGui.SliderInt("##withDelay", ref withdrawDelay, 700, 1500, "%d ms"))
                {
                    _configuration.WithdrawDelayInMs = withdrawDelay;
                    _configuration.Save();
                }
            });
        }

        private void DrawToolbarRows()
        {
            DrawSettingRow(Strings.General_LockToolbarPosition, () =>
            {
                bool locked = _configuration.ToolbarLocked;
                if (ImGui.Checkbox("##toolbarLocked", ref locked))
                {
                    _configuration.ToolbarLocked = locked;
                    _configuration.Save();
                }
                DrawHelpMarker(Strings.General_LockToolbarPositionHelp);
            });

            DrawSettingRow(Strings.General_SnapToChest, () =>
            {
                if (ImGui.Button($"{Strings.General_Snap}##toolbarSnap", new Vector2(TextFit.Button(Strings.General_Snap, 120), 0)))
                {
                    _configuration.ToolbarPosX = -1f;
                    _configuration.ToolbarPosY = -1f;
                    _configuration.Save();
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(Strings.General_ToolbarSnapHelp);
            });

            DrawSettingRow(Strings.General_SnapToGrid, () =>
            {
                bool snapGrid = _configuration.ToolbarSnapToGrid;
                if (ImGui.Checkbox("##toolbarSnapGrid", ref snapGrid))
                {
                    _configuration.ToolbarSnapToGrid = snapGrid;
                    _configuration.Save();
                }
                DrawHelpMarker(Strings.General_SnapToGridHelp);
            });
        }

        private void DrawWindowRows()
        {
            DrawSettingRow(Strings.General_LockToChest, () =>
            {
                bool locked = _configuration.IsWindowLocked;
                if (ImGui.Checkbox("##windowLocked", ref locked))
                {
                    _configuration.IsWindowLocked = locked;
                    _configuration.Save();
                }
                DrawHelpMarker(Strings.General_LockToChestHelp);
            });

            DrawSettingRow(Strings.General_SnapToChest, () =>
            {
                if (ImGui.Button($"{Strings.General_Snap}##windowSnap", new Vector2(TextFit.Button(Strings.General_Snap, 120), 0)))
                {
                    _configuration.IsWindowLocked = true;
                    _configuration.SettingsPosX = -1f;
                    _configuration.SettingsPosY = -1f;
                    _configuration.Save();
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(Strings.General_WindowSnapHelp);
            });
        }

        private static readonly VirtualKey[] FastMoveModifiers = { VirtualKey.MENU, VirtualKey.CONTROL, VirtualKey.SHIFT };

        private void DrawFastMoveRow()
        {
            if (BeginRows("fastMoveRows"))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                bool enabled = _configuration.FastMoveEnabled;
                if (ImGui.Checkbox($"{Strings.General_FastMoveEnabled}##fastMove", ref enabled))
                {
                    _configuration.FastMoveEnabled = enabled;
                    _configuration.Save();
                }
                DrawHelpMarker(Strings.General_FastMoveHelp);

                ImGui.TableNextColumn();
                ImGui.BeginDisabled(!enabled);
                DrawModifierDropdown();
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(Strings.General_FastMoveRightClick);
                ImGui.EndTable();
            }

            DrawNoteBox("FastMoveConflictNote", Strings.General_FastMoveConflictNote);
        }

        private static void DrawNoteBox(string id, string text)
        {
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.2f, 0.2f, 0.1f, 0.5f));
            float width = ImGui.GetContentRegionAvail().X;
            float textHeight = ImGui.CalcTextSize(text, false, width - ImGui.GetStyle().WindowPadding.X * 2).Y;
            float boxHeight = textHeight + ImGui.GetStyle().WindowPadding.Y * 2;
            if (ImGui.BeginChild(id, new Vector2(width, boxHeight), true))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, ImGuiColors.DalamudOrange);
                ImGui.TextWrapped(text);
                ImGui.PopStyleColor();
            }
            ImGui.EndChild();
            ImGui.PopStyleColor();
        }

        private void DrawModifierDropdown()
        {
            ImGui.SetNextItemWidth(200);
            if (ImGui.BeginCombo("##fastMoveMod", _configuration.FastMoveModifier.GetFancyName()))
            {
                foreach (var key in FastMoveModifiers)
                {
                    if (ImGui.Selectable(key.GetFancyName(), _configuration.FastMoveModifier == key))
                    {
                        _configuration.FastMoveModifier = key;
                        _configuration.Save();
                    }
                }
                ImGui.EndCombo();
            }
        }

        private static readonly GilDepositMode[] GilModes = { GilDepositMode.Percentage, GilDepositMode.FixedAmount };

        private static string GilModeName(GilDepositMode mode)
            => mode == GilDepositMode.FixedAmount ? Strings.General_GilModeFixedAmount : Strings.General_GilModePercentage;

        private void DrawGilRows()
        {
            if (!BeginRows("gilRows")) return;

            DrawSettingRow(Strings.General_GilDepositOnChestOpen, () =>
            {
                bool onChestOpen = _configuration.GilDepositOnChestOpen;
                if (ImGui.Checkbox("##gilOnChestOpen", ref onChestOpen))
                {
                    _configuration.GilDepositOnChestOpen = onChestOpen;
                    _configuration.Save();
                }
                DrawHelpMarker(Strings.General_GilDepositOnChestOpenHelp);
            });

            DrawGilAlwaysKeepRow();

            if (_configuration.GilDepositOnChestOpen)
                DrawGilDepositRows();

            ImGui.EndTable();

            if (_configuration.GilDepositOnChestOpen)
                DrawNoteBox("GilPreview", GilPreviewText());
        }

        private void DrawGilDepositRows()
        {
            DrawSettingRow(Strings.General_GilAmount, () =>
            {
                var widestMode = System.Math.Max(ImGui.CalcTextSize(Strings.General_GilModePercentage).X, ImGui.CalcTextSize(Strings.General_GilModeFixedAmount).X);
                ImGui.SetNextItemWidth(System.Math.Max(180, widestMode + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetFrameHeight()));
                if (ImGui.BeginCombo("##gilMode", GilModeName(_configuration.GilMode)))
                {
                    foreach (var mode in GilModes)
                    {
                        if (ImGui.Selectable(GilModeName(mode), _configuration.GilMode == mode))
                        {
                            _configuration.GilMode = mode;
                            _configuration.Save();
                        }
                    }
                    ImGui.EndCombo();
                }
            });

            if (_configuration.GilMode == GilDepositMode.Percentage)
            {
                DrawSettingRow(Strings.General_GilExtraToDeposit, () =>
                {
                    int percentage = _configuration.GilPercentage;
                    ImGui.SetNextItemWidth(180);
                    if (ImGui.SliderInt("##gilPct", ref percentage, 1, 100, "%d%%"))
                    {
                        _configuration.GilPercentage = System.Math.Clamp(percentage, 1, 100);
                        _configuration.Save();
                    }
                    DrawHelpMarker(Strings.General_GilExtraPercentageHelp);
                });
            }
            else
            {
                DrawSettingRow(Strings.General_GilExtraToDeposit, () =>
                {
                    DrawGilAmountInput("##gilFixed", _configuration.GilFixedAmount, v => _configuration.GilFixedAmount = v);
                    DrawHelpMarker(Strings.General_GilExtraFixedHelp);
                });
            }

            DrawSettingRow(Strings.General_GilMinimumMove, () =>
            {
                DrawGilAmountInput("##gilMinimum", _configuration.GilMinimumDeposit, v => _configuration.GilMinimumDeposit = v);
                DrawHelpMarker(Strings.General_GilMinimumMoveHelp);
            });
        }

        private string GilPreviewText()
        {
            if (!Plugin.ClientState.IsLoggedIn)
                return Strings.General_GilPreviewNotLoggedIn;

            uint playerGil = GilValidator.GetPlayerGil();
            if (playerGil == 0)
                return Strings.General_GilPreviewNoGil;

            byte access = _chestManager.GetChestAccess(InventoryType.FreeCompanyGil);
            if (access != Constants.FCPermissions.FullAccess && access != Constants.FCPermissions.DepositOnly)
                return Strings.General_GilPreviewNoRank;

            if (playerGil <= _configuration.GilAlwaysKeep)
                return _gilPreview.Get(nameof(Strings.General_GilPreviewKept), playerGil, _configuration.GilAlwaysKeep);

            uint requested = GilExecutor.CalculateAutoAmount(_configuration, playerGil);
            var preview = GilValidator.ValidateDeposit(requested, playerGil, GilValidator.GetFCGilHeader(), _configuration.GilAlwaysKeep);
            if (!preview.IsValid)
                return _gilPreview.Get(preview.ErrorKey, preview.ErrorArg0, preview.ErrorArg1);

            if (preview.AdjustedAmount < _configuration.GilMinimumDeposit)
                return _gilPreview.Get(nameof(Strings.General_GilPreviewBelowMinimum), _configuration.GilMinimumDeposit, 0u);

            return _gilPreview.Get(nameof(Strings.General_GilPreviewDeposits), preview.AdjustedAmount, playerGil - preview.AdjustedAmount);
        }

        private void DrawGilAlwaysKeepRow()
        {
            DrawSettingRow(Strings.General_GilAlwaysKeep, () =>
            {
                DrawGilAmountInput("##gilKeep", _configuration.GilAlwaysKeep, v => _configuration.GilAlwaysKeep = v);
                DrawHelpMarker(Strings.General_GilAlwaysKeepHelp);
            });
        }

        private string GilFieldText(string id, uint value)
        {
            if (_gilFieldText.TryGetValue(id, out var cached) && cached.Value == value && cached.Version == Loc.Version)
                return cached.Text;
            var text = value.ToString("N0", Loc.FormatCulture);
            _gilFieldText[id] = (value, Loc.Version, text);
            return text;
        }

        private void DrawGilAmountInput(string id, uint current, System.Action<uint> set)
        {
            string text = _activeGilField == id ? _gilFieldBuffer : GilFieldText(id, current);
            ImGui.SetNextItemWidth(180);
            if (ImGui.InputText(id, ref text, 16))
            {
                _activeGilField = id;
                _gilFieldBuffer = KeepGilChars(text, allowSeparator: true);
            }
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                ulong.TryParse(KeepGilChars(text, allowSeparator: false), out ulong value);
                set((uint)System.Math.Min(value, GilValidator.MaxGil));
                _configuration.Save();
                _activeGilField = string.Empty;
            }
        }

        private static string KeepGilChars(string text, bool allowSeparator)
        {
            var kept = new System.Text.StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (char.IsDigit(c) || (allowSeparator && Loc.FormatCulture.NumberFormat.NumberGroupSeparator.Contains(c))) kept.Append(c);
            }
            return kept.ToString();
        }

        private void DrawLanguageRow()
        {
            DrawSettingRow(Strings.General_Language, () =>
            {
                if (_namesFont.LoadException != null && !_namesFontWarned)
                {
                    _namesFontWarned = true;
                    Log.Warning($"[Loc] Language names font failed to build, names may show boxes: {_namesFont.LoadException.Message}");
                }

                var automatic = _automaticLabel.Get(nameof(Strings.General_LanguageAutomatic), Loc.AutomaticLanguage.Tag);
                using (_namesFont.Push())
                {
                    if (ImGui.BeginCombo("##language", Loc.IsAutomatic ? automatic : Loc.Current.NativeName))
                    {
                        if (ImGui.Selectable(automatic, Loc.IsAutomatic)) ChooseLanguage("");
                        foreach (var language in Loc.Languages)
                        {
                            if (ImGui.Selectable(language.NativeName, !Loc.IsAutomatic && language.Code == Loc.Current.Code))
                                ChooseLanguage(language.Code);
                        }
                        ImGui.EndCombo();
                    }
                }
                DrawHelpMarker(Strings.General_LanguageHelp);
            });
        }

        private void DrawGlyphNote()
        {
            var missing = FirstMissingTabNameGlyph();
            if (_glyphCheckLogged != (Loc.Version, missing))
            {
                _glyphCheckLogged = (Loc.Version, missing);
                var result = missing == '\0' ? "hidden, the font has every tab name character" : $"shown, the font has no {missing}";
                Log.Info($"[Loc] Glyph note {result} ({Loc.Current.CultureName}, Dalamud language {Plugin.PluginInterface.UiLanguage}, Dalamud font {Plugin.PluginInterface.UiBuilder.DefaultFontSpec})");
            }

            if (missing == '\0')
                return;

            if (_glyphNoteVersion != Loc.Version)
            {
                var pattern = Strings.ResourceManager.GetString(nameof(Strings.General_GlyphNote), CultureInfo.InvariantCulture)!;
                _glyphNote = string.Format(CultureInfo.InvariantCulture, pattern, Loc.Current.DalamudName);
                _glyphNoteVersion = Loc.Version;
            }

            using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudYellow))
                ImGui.TextWrapped(_glyphNote);
        }

        private static unsafe char FirstMissingTabNameGlyph()
        {
            var font = ImGui.GetFont();
            System.ReadOnlySpan<string> names =
            [
                Strings.Settings_TabGeneral, Strings.Settings_TabCrystals, Strings.Settings_TabCustom,
                Strings.Settings_TabIgnore, Strings.Settings_TabOrganizer, Strings.Settings_TabWorkshop,
            ];
            foreach (var name in names)
            {
                foreach (var c in name)
                {
                    if (font.FindGlyphNoFallback(c) == null) return c;
                }
            }
            return '\0';
        }

        private void ChooseLanguage(string code)
        {
            _configuration.Language = code;
            _configuration.Save();
            Loc.Apply();
        }

        private bool BeginRows(string id)
        {
            if (!ImGui.BeginTable(id, 2)) return false;
            ImGui.TableSetupColumn("##label", ImGuiTableColumnFlags.WidthFixed, _labelWidth);
            ImGui.TableSetupColumn("##control", ImGuiTableColumnFlags.WidthStretch);
            return true;
        }

        private static void DrawSettingRow(string label, System.Action drawControl)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(label);
            ImGui.TableNextColumn();
            drawControl();
        }

        private static float LabelColumnWidth()
        {
            System.ReadOnlySpan<string> labels =
            [
                Strings.General_CompletionSound, Strings.General_CustomSoundPath, Strings.General_GilDepositOnChestOpen,
                Strings.General_GilAlwaysKeep, Strings.General_GilAmount, Strings.General_GilExtraToDeposit,
                Strings.General_GilMinimumMove, Strings.General_Language, Strings.General_DepositDelay,
                Strings.General_WithdrawDelay, Strings.General_LockToolbarPosition, Strings.General_SnapToChest,
                Strings.General_SnapToGrid, Strings.General_LockToChest,
            ];
            var widest = TextFit.Checkbox(Strings.General_FastMoveEnabled) + HelpMarkerWidth();
            foreach (var label in labels)
                widest = System.Math.Max(widest, ImGui.CalcTextSize(label).X);
            return widest;
        }

        private static float HelpMarkerWidth()
            => ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize("(?)").X;

        private static void DrawHelpMarker(string tooltip)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("(?)");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        }

        private readonly struct Toggle
        {
            public readonly string Label;
            public readonly string Tooltip;
            public readonly string Id;
            public readonly System.Func<bool> Get;
            public readonly System.Action<bool> Set;

            public Toggle(string label, string tooltip, string id, System.Func<bool> get, System.Action<bool> set)
            {
                Label = label;
                Tooltip = tooltip;
                Id = id;
                Get = get;
                Set = set;
            }
        }

        private void DrawToggleGrid(Toggle[] toggles)
        {
            var widest = 0f;
            foreach (var toggle in toggles)
                widest = System.Math.Max(widest, TextFit.Checkbox(toggle.Label) + (toggle.Tooltip.Length > 0 ? HelpMarkerWidth() : 0));

            float half = ImGui.GetContentRegionAvail().X * 0.5f;
            bool twoColumns = widest + ImGui.GetStyle().ItemSpacing.X <= half;
            float secondColumnX = ImGui.GetCursorPosX() + half;
            for (int i = 0; i < toggles.Length; i++)
            {
                if (twoColumns && (i & 1) == 1)
                    ImGui.SameLine(secondColumnX);
                DrawToggleCell(toggles[i]);
            }
        }

        private void DrawToggleCell(Toggle toggle)
        {
            bool value = toggle.Get();
            if (ImGui.Checkbox($"{toggle.Label}##{toggle.Id}", ref value))
            {
                toggle.Set(value);
                _configuration.Save();
            }
            if (toggle.Tooltip.Length > 0)
                DrawHelpMarker(toggle.Tooltip);
        }

        private static bool DrawSection(string label, string id)
        {
            ImGui.SetNextItemOpen(true, ImGuiCond.FirstUseEver);
            return ImGui.CollapsingHeader($"{label}###{id}");
        }

        private void DrawToolbarButtonLayout()
        {
            if (_configuration.EnsureToolbarButtons())
                _configuration.Save();

            var visibleButtons = CountVisibleToolbarButtons();
            var totalButtons = _configuration.ToolbarButtons.Count;
            var header = _toolbarButtonsHeader.Get(nameof(Strings.General_ToolbarButtons), visibleButtons, totalButtons);
            if (!ImGui.CollapsingHeader($"{header}###{nameof(Strings.General_ToolbarButtons)}"))
                return;

            var tableWidth = CalculateToolbarButtonTableWidth();
            if (!ImGui.BeginTable("ToolbarButtonLayout", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoHostExtendX, new Vector2(tableWidth, 0)))
                return;

            ImGui.TableSetupColumn("Move", ImGuiTableColumnFlags.WidthFixed, 22);
            ImGui.TableSetupColumn("Show", ImGuiTableColumnFlags.WidthFixed, 22);
            ImGui.TableSetupColumn("Button", ImGuiTableColumnFlags.WidthFixed, tableWidth - 44);

            _toolbarButtonDrag.Begin();
            for (var i = 0; i < _configuration.ToolbarButtons.Count; i++)
            {
                var button = _configuration.ToolbarButtons[i];
                ImGui.PushID($"toolbar_button_{button.Id}");
                _toolbarButtonDrag.NextRow();
                ImGui.TableNextRow();
                _toolbarButtonDrag.SetRowColor(button);

                ImGui.TableNextColumn();
                _toolbarButtonDrag.DrawButtonDummy(button, _configuration.ToolbarButtons, i, _ => _configuration.Save());

                ImGui.TableNextColumn();
                DrawToolbarButtonToggle(button, visibleButtons);

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(GetToolbarButtonLabel(button.Id));

                ImGui.PopID();
            }

            ImGui.EndTable();
            _toolbarButtonDrag.End();

            var resetWidth = TextFit.Button(Strings.General_ToolbarButtonsReset, 120);
            ImGui.SetCursorPosX((ImGui.GetContentRegionAvail().X - resetWidth) * 0.5f);
            if (ImGui.Button($"{Strings.General_ToolbarButtonsReset}##toolbarButtonsReset", new Vector2(resetWidth, 0)))
            {
                _configuration.ResetToolbarButtons();
                _configuration.Save();
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(Strings.General_ToolbarButtonsResetHelp);
        }

        private float CalculateToolbarButtonTableWidth()
        {
            var maxLabelWidth = 0f;
            foreach (var button in _configuration.ToolbarButtons)
            {
                var labelWidth = ImGui.CalcTextSize(GetToolbarButtonLabel(button.Id)).X;
                if (labelWidth > maxLabelWidth) maxLabelWidth = labelWidth;
            }

            var style = ImGui.GetStyle();
            return 44f + maxLabelWidth + style.CellPadding.X * 4f + 4f;
        }

        private void DrawToolbarButtonToggle(ToolbarButtonConfig button, int visibleCount)
        {
            var visible = button.IsVisible;
            var mustKeepVisible = visible && visibleCount <= 1;
            if (mustKeepVisible) ImGui.BeginDisabled();

            ImGui.PushFont(UiBuilder.IconFont);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
            if (visible) ImGui.PushStyleColor(ImGuiCol.Text, ImGuiColors.HealerGreen);
            if (ImGui.SmallButton($"{(visible ? FontAwesomeIcon.ToggleOn : FontAwesomeIcon.ToggleOff).ToIconString()}##visible"))
            {
                button.IsVisible = !visible;
                _configuration.Save();
            }
            if (visible) ImGui.PopStyleColor();
            ImGui.PopStyleColor(2);
            ImGui.PopFont();

            if (mustKeepVisible) ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(mustKeepVisible ? Strings.General_ToolbarButtonMustShow : visible ? Strings.General_ToolbarButtonShown : Strings.General_ToolbarButtonHidden);
        }

        private int CountVisibleToolbarButtons()
        {
            var count = 0;
            foreach (var button in _configuration.ToolbarButtons)
            {
                if (button.IsVisible) count++;
            }
            return count;
        }

        internal static string GetToolbarButtonLabel(ToolbarButtonId id)
        {
            return id switch
            {
                ToolbarButtonId.Settings => Strings.Toolbar_Settings,
                ToolbarButtonId.Deposit => Strings.Toolbar_Deposit,
                ToolbarButtonId.DepositCustom => Strings.Toolbar_DepositCustom,
                ToolbarButtonId.DepositDuplicates => Strings.Toolbar_DepositDuplicates,
                ToolbarButtonId.Crystals => Strings.Toolbar_Crystals,
                ToolbarButtonId.Withdraw => Strings.Toolbar_Withdraw,
                ToolbarButtonId.WithdrawCustom => Strings.Toolbar_WithdrawCustom,
                ToolbarButtonId.WithdrawWorkshop => Strings.Toolbar_WithdrawWorkshop,
                ToolbarButtonId.Sort => Strings.Toolbar_Sort,
                _ => id.ToString()
            };
        }
    }
}
