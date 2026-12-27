using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using FCCH.Managers;
using FCCH;
using FCCH.Localization;

namespace FCCH.UI
{
    public unsafe class CrystalTabUI
    {
        private readonly global::FCCH.Configuration _configuration;
        private readonly global::FCCH.Managers.CrystalManager _manager;
        private readonly ChestHelper _helper;

        private static readonly string[] ElementIcons = { "\uE0C6", "\uE0C7", "\uE0C9", "\uE0C8", "\uE0CA", "\uE0CB" };

        private static readonly uint[][] RowIds = {
            new uint[] { 2, 8, 14 },
            new uint[] { 3, 9, 15 },
            new uint[] { 5, 11, 17 },
            new uint[] { 4, 10, 16 },
            new uint[] { 6, 12, 18 },
            new uint[] { 7, 13, 19 }
        };

        public CrystalTabUI(global::FCCH.Configuration configuration, global::FCCH.Managers.CrystalManager manager, ChestHelper helper)
        {
            _configuration = configuration;
            _manager = manager;
            _helper = helper;
        }

        public void Draw()
        {
            var config = _configuration.CrystalConfig;
            var style = ImGui.GetStyle();

            if (ImGui.BeginChild("CrystalGlobalBox", new Vector2(0, 0), true))
            {
                float inner = ImGui.GetContentRegionAvail().X - style.WindowPadding.X * 2;
                float withdrawalsX = Math.Max(220, style.WindowPadding.X + TextFit.Checkbox(Strings.Crystals_IncludeInDeposits) + style.ItemSpacing.X);
                bool withdrawalsWrap = withdrawalsX + TextFit.Checkbox(Strings.Crystals_IncludeInWithdrawals) > style.WindowPadding.X + inner;
                float keepRowWidth = ImGui.CalcTextSize(Strings.Crystals_GlobalKeep).X + 170 + ImGui.CalcTextSize("(0-9999)").X
                    + TextFit.Button(Strings.Crystals_ResetToGlobal, 0) + style.ItemSpacing.X * 3;
                bool resetWrap = keepRowWidth > inner;
                int rows = 2 + (withdrawalsWrap ? 1 : 0) + (resetWrap ? 1 : 0);

                ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.15f, 0.15f, 0.15f, 0.5f));
                if (ImGui.BeginChild("GlobalSettings", new Vector2(0, rows * ImGui.GetFrameHeightWithSpacing() + style.WindowPadding.Y * 2), true))
                {
                    bool dep = config.IncludeInDepositAll;
                    if (ImGui.Checkbox($"{Strings.Crystals_IncludeInDeposits}##includeDeposits", ref dep))
                    {
                        config.IncludeInDepositAll = dep;
                        _configuration.Save();
                    }
                    if (!withdrawalsWrap) ImGui.SameLine(withdrawalsX);
                    bool wit = config.IncludeInWithdrawAll;
                    if (ImGui.Checkbox($"{Strings.Crystals_IncludeInWithdrawals}##includeWithdrawals", ref wit))
                    {
                        config.IncludeInWithdrawAll = wit;
                        _configuration.Save();
                    }

                    ImGui.Spacing();

                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(Strings.Crystals_GlobalKeep);
                    ImGui.SameLine();
                    int keep = config.GlobalKeepAmount;
                    ImGui.SetNextItemWidth(170);
                    if (ImGui.SliderInt("##GlobalSlider", ref keep, 0, 9999))
                    {
                        config.GlobalKeepAmount = keep;
                        _configuration.Save();
                    }
                    ImGui.SameLine();
                    ImGui.TextDisabled("(0-9999)");
                    if (!resetWrap) ImGui.SameLine();
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, style.Colors[(int)ImGuiCol.TabHovered]);
                    if (ImGui.Button($"{Strings.Crystals_ResetToGlobal}##resetToGlobal"))
                    {
                        config.CustomKeepAmounts.Clear();
                        _configuration.Save();
                    }
                    ImGui.PopStyleColor();
                    if (ImGui.IsItemHovered()) TextFit.ShowTooltip(Strings.Crystals_ResetToGlobalHelp);
                }
                ImGui.EndChild();
                ImGui.PopStyleColor();

                ImGui.Spacing();

                if (ImGui.BeginTable("CrystalTable", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.NoBordersInBody))
                {
                    ImGui.TableSetupColumn("Element", ImGuiTableColumnFlags.WidthFixed, ElementColumnWidth());
                    ImGui.TableSetupColumn("Shards", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("Crystals", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("Clusters", ImGuiTableColumnFlags.WidthStretch);

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();

                    ImGui.PushStyleColor(ImGuiCol.Button, style.Colors[(int)ImGuiCol.FrameBg]);
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, style.Colors[(int)ImGuiCol.TabHovered]);
                    if (ImGui.Button($"{Strings.Crystals_All}##all", new Vector2(-1, 0))) ToggleAll();

                    ImGui.TableNextColumn();
                    if (ImGui.Button($"{Strings.Crystals_Shards}##shards", new Vector2(-1, 0))) ToggleCol(global::FCCH.Managers.CrystalManager.ShardIds);

                    ImGui.TableNextColumn();
                    if (ImGui.Button($"{Strings.Crystals_Crystals}##crystals", new Vector2(-1, 0))) ToggleCol(global::FCCH.Managers.CrystalManager.CrystalIds);

                    ImGui.TableNextColumn();
                    if (ImGui.Button($"{Strings.Crystals_Clusters}##clusters", new Vector2(-1, 0))) ToggleCol(global::FCCH.Managers.CrystalManager.ClusterIds);
                    ImGui.PopStyleColor(2);

                    for (int r = 0; r < 6; r++)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();

                        ImGui.PushStyleColor(ImGuiCol.Button, style.Colors[(int)ImGuiCol.FrameBg]);
                        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, style.Colors[(int)ImGuiCol.TabHovered]);
                        if (ImGui.Button($"{ElementName(r)}##element{r}", new Vector2(-1, 0))) ToggleRow(RowIds[r]);
                        ImGui.PopStyleColor(2);

                        ImGui.TableNextColumn(); DrawCell(RowIds[r][0]);
                        ImGui.TableNextColumn(); DrawCell(RowIds[r][1]);
                        ImGui.TableNextColumn(); DrawCell(RowIds[r][2]);
                    }
                    ImGui.EndTable();
                }

                ImGui.Spacing();

                string legendText = Strings.Crystals_Legend;
                ImGui.PushStyleColor(ImGuiCol.Text, ImGuiColors.DalamudGrey);
                float legendWidth = ImGui.CalcTextSize(legendText).X;
                if (legendWidth <= ImGui.GetContentRegionAvail().X)
                {
                    ImGui.SetCursorPosX((ImGui.GetContentRegionAvail().X - legendWidth) * 0.5f);
                    ImGui.TextUnformatted(legendText);
                }
                else
                {
                    ImGui.TextWrapped(legendText);
                }
                ImGui.PopStyleColor();

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                float btnWidth = TextFit.Button(Strings.Crystals_Withdraw, TextFit.Button(Strings.Crystals_Deposit, 140));
                float spacing = style.ItemSpacing.X;
                float totalGroupWidth = (btnWidth * 2) + spacing;
                float cursorX = (ImGui.GetContentRegionAvail().X - totalGroupWidth) * 0.5f;
                if (cursorX < 0) cursorX = 0;
                ImGui.SetCursorPosX(cursorX);
                var gate = _helper.CanStartUserAction();
                if (!gate.CanRun) ImGui.BeginDisabled();

                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, style.Colors[(int)ImGuiCol.TabHovered]);
                if (ImGui.Button($"{Strings.Crystals_Deposit}##depositCrystals", new Vector2(btnWidth, 0))) _helper.TryStartUserAction(() => _manager.Deposit(true));
                ImGui.SameLine();
                if (ImGui.Button($"{Strings.Crystals_Withdraw}##withdrawCrystals", new Vector2(btnWidth, 0))) _helper.TryStartUserAction(() => _manager.Withdraw(true));
                ImGui.PopStyleColor();
                if (!gate.CanRun) ImGui.EndDisabled();
                if (!gate.CanRun && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) TextFit.ShowTooltip(gate.Reason);

            }
            ImGui.EndChild();
        }

        private static string ElementName(int row) => row switch
        {
            0 => Strings.Crystals_Fire,
            1 => Strings.Crystals_Ice,
            2 => Strings.Crystals_Wind,
            3 => Strings.Crystals_Earth,
            4 => Strings.Crystals_Lightning,
            _ => Strings.Crystals_Water,
        };

        private static float ElementColumnWidth()
        {
            float widest = 0;
            for (int r = 0; r < 6; r++)
                widest = Math.Max(widest, ImGui.CalcTextSize(ElementName(r)).X);
            return Math.Max(90, widest + ImGui.GetStyle().FramePadding.X * 2);
        }

        private uint _editingCell;
        private int _editBuffer;
        private bool _editFocusPending;

        private void DrawCell(uint id)
        {
            if (id == _editingCell && id != 0)
            {
                DrawCellEdit(id);
                return;
            }

            var enabled = _configuration.CrystalConfig.EnabledIds.Contains(id);
            var hasCustom = _configuration.CrystalConfig.CustomKeepAmounts.ContainsKey(id);
            var style = ImGui.GetStyle();

            Vector4 btnColor;
            Vector4 textColor;

            if (enabled)
            {
                btnColor = style.Colors[(int)ImGuiCol.TabActive];
                textColor = new Vector4(1, 1, 1, 1);
            }
            else
            {
                btnColor = new Vector4(0.2f, 0.2f, 0.2f, 1f);
                textColor = new Vector4(0.5f, 0.5f, 0.5f, 1f);
            }

            ImGui.PushStyleColor(ImGuiCol.Button, btnColor);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, style.Colors[(int)ImGuiCol.TabHovered]);
            ImGui.PushStyleColor(ImGuiCol.Text, textColor);

            int keepAmount = hasCustom
                ? _configuration.CrystalConfig.CustomKeepAmounts[id]
                : _configuration.CrystalConfig.GlobalKeepAmount;

            string label = enabled
                ? (hasCustom ? $"*{keepAmount}" : keepAmount.ToString())
                : "---";

            if (ImGui.Button($"{label}##{id}", new Vector2(-1, 0)))
            {
                if (enabled) _configuration.CrystalConfig.EnabledIds.Remove(id);
                else _configuration.CrystalConfig.EnabledIds.Add(id);
                _configuration.Save();
            }

            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _editingCell = id;
                _editBuffer = hasCustom
                    ? _configuration.CrystalConfig.CustomKeepAmounts[id]
                    : _configuration.CrystalConfig.GlobalKeepAmount;
                _editFocusPending = true;
            }

            ImGui.PopStyleColor(3);
        }

        private void DrawCellEdit(uint id)
        {
            if (_editFocusPending)
            {
                ImGui.SetKeyboardFocusHere();
                _editFocusPending = false;
            }

            ImGui.SetNextItemWidth(-1);
            ImGui.InputInt($"##edit{id}", ref _editBuffer, flags: ImGuiInputTextFlags.EnterReturnsTrue);

            if (ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                _editingCell = 0;
                return;
            }

            bool commit = ImGui.IsItemDeactivated()
                || ImGui.IsKeyPressed(ImGuiKey.Enter)
                || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter);

            if (commit)
            {
                if (_editBuffer < 0) _editBuffer = 0;
                if (_editBuffer > 9999) _editBuffer = 9999;

                if (_editBuffer == _configuration.CrystalConfig.GlobalKeepAmount)
                    _configuration.CrystalConfig.CustomKeepAmounts.Remove(id);
                else
                    _configuration.CrystalConfig.CustomKeepAmounts[id] = _editBuffer;

                _configuration.Save();
                _editingCell = 0;
            }
        }

        private void ToggleAll()
        {
            bool anyOff = global::FCCH.Managers.CrystalManager.AllIds.Any(x => !_configuration.CrystalConfig.EnabledIds.Contains(x));
            if (anyOff)
            {
                foreach (var id in global::FCCH.Managers.CrystalManager.AllIds) _configuration.CrystalConfig.EnabledIds.Add(id);
            }
            else
            {
                _configuration.CrystalConfig.EnabledIds.Clear();
            }
            _configuration.Save();
        }

        private void ToggleRow(uint[] ids) => ToggleSet(ids);
        private void ToggleCol(uint[] ids) => ToggleSet(ids);

        private void ToggleSet(uint[] ids)
        {
            bool anyOff = ids.Any(x => !_configuration.CrystalConfig.EnabledIds.Contains(x));
            if (anyOff)
            {
                foreach (var id in ids) _configuration.CrystalConfig.EnabledIds.Add(id);
            }
            else
            {
                foreach (var id in ids) _configuration.CrystalConfig.EnabledIds.Remove(id);
            }
            _configuration.Save();
        }
    }
}
