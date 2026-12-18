using Dalamud.Bindings.ImGui;

namespace FCCH.UI
{
    internal static class TextFit
    {
        internal static float Button(string label, float minWidth)
            => System.Math.Max(minWidth, ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2);

        internal static float Checkbox(string label)
            => ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(label).X;

        internal static float Column(string header, float minWidth)
            => System.Math.Max(minWidth, ImGui.CalcTextSize(header).X);
    }
}
