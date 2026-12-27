using System.Numerics;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using FCCH.Localization;

namespace FCCH.UI
{
    internal static class ListChrome
    {
        private static readonly Loc.Cached<int, int> CountSample = new();
        private static readonly Loc.Cached<int> UndoSample = new();
        private static readonly Loc.Cached<int> UndoLabel = new();

        public static System.Func<string> CountLabel(string key, int count) => () => Loc.Format(key, count);

        public static float CountColumnWidth()
        {
            return ImGui.CalcTextSize(CountSample.Get(nameof(Strings.List_CountFiltered), 9999, 9999)).X + ImGui.GetStyle().CellPadding.X * 2;
        }

        public static float ButtonColumnWidth()
        {
            var undo = UndoSample.Get(nameof(Strings.List_UndoCount), UndoStack<int>.Depth);
            return System.Math.Max(TextFit.Button(undo, 80), TextFit.Button(Strings.List_ClearList, 80));
        }

        public static string CountText(Loc.Cached<int, int> cache, int shown, int total)
        {
            return shown == total
                ? cache.Get(nameof(Strings.List_Count), total, 0)
                : cache.Get(nameof(Strings.List_CountFiltered), shown, total);
        }

        public static void DrawCount(string label)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(label);
        }

        public static void DrawInListMarker()
        {
            ImGui.PushFont(UiBuilder.IconFont);
            var iconWidth = ImGui.CalcTextSize(FontAwesomeIcon.Check.ToIconString()).X;
            ImGui.PopFont();

            var spacing = ImGui.GetStyle().ItemSpacing.X;
            var labelWidth = ImGui.CalcTextSize(Strings.List_InList).X;

            ImGui.SameLine(ImGui.GetContentRegionMax().X - iconWidth - labelWidth - spacing);

            ImGui.PushFont(UiBuilder.IconFont);
            ImGui.TextDisabled(FontAwesomeIcon.Check.ToIconString());
            ImGui.PopFont();
            ImGui.SameLine(0, spacing);
            ImGui.TextDisabled(Strings.List_InList);
        }

        public static void DrawTrailingLabel(string label)
        {
            ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(label).X);
            ImGui.TextDisabled(label);
        }

        public static bool DrawUndoButton<T>(UndoStack<T> undo)
        {
            var empty = undo.Count == 0;

            if (empty) ImGui.BeginDisabled();

            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ImGui.GetStyle().Colors[(int)ImGuiCol.TabHovered]);
            var pressed = ImGui.Button(empty ? Strings.List_Undo : UndoLabel.Get(nameof(Strings.List_UndoCount), undo.Count), new Vector2(-1, 0));
            ImGui.PopStyleColor();

            if (empty)
            {
                ImGui.EndDisabled();
                return false;
            }

            if (ImGui.IsItemHovered())
                TextFit.ShowTooltip(undo.Tooltip());

            return pressed;
        }

        public static bool DrawConfirm(string title, string id, string body, string confirmLabel, ref bool open)
        {
            if (open)
                ImGui.OpenPopup($"{title}###{id}");

            var confirmed = false;

            if (ImGui.BeginPopupModal($"{title}###{id}", ref open, ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted(body);
                ImGui.Spacing();

                var buttonWidth = TextFit.Button(Strings.Common_Cancel, TextFit.Button(confirmLabel, 120));
                if (ImGui.Button($"{confirmLabel}##confirm", new Vector2(buttonWidth, 0)))
                {
                    confirmed = true;
                    open = false;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.SameLine();

                if (ImGui.Button($"{Strings.Common_Cancel}##cancel", new Vector2(buttonWidth, 0)))
                {
                    open = false;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.EndPopup();
            }

            return confirmed;
        }
    }
}
