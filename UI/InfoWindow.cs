using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using FCCH.Common;
using FCCH.Diagnostics;
using FCCH.Localization;

namespace FCCH.UI
{
    public enum InfoTab
    {
        Changelog,
        Logs,
        Credits
    }

    public class InfoWindow : Window
    {
        public const string SupportUrl = "https://ko-fi.com/nexai";
        public const string IssuesUrl = "https://github.com/Nexaii/FCCH/issues";

        private const int VersionsPerPage = 10;

        private const float PageTop = 12f;
        private const float LabelInset = 18f;
        private const float LabelPadX = 10f;
        private const float LabelMinHeight = 20f;
        private const float PlateInset = 4f;
        private const float PlatePadTop = 18f;
        private const float PlatePadSide = 14f;
        private const float PlatePadBottom = 12f;
        private const float NameGap = 5f;
        private const float EntryGap = 12f;
        private const float GapOpen = 14f;
        private const float GapFolded = 6f;
        private const float LabelFillShare = 0.22f;
        private const float NoteAlpha = 0.72f;
        private const float FoldMs = 200f;
        private const float DeployMs = 160f;
        private static readonly Vector4 PlateLift = new(0.04f, 0.04f, 0.04f, 0f);

        private readonly FileDialogManager _fileDialogManager;
        private readonly bool[] _versionOpen;
        private InfoTab? _pendingTab;
        private int _changelogPage;
        private readonly Loc.Cached<int, int> _pageLabel = new();
        private float _separatorWidth;
        private float _creditsFold;
        private float _creditsDeploy;
        private int _creditsLastFrame;

        private static string WindowTitle()
        {
            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            return version == null
                ? "FCCH###FCCHInfo"
                : $"FCCH {version.Major}.{version.Minor}.{version.Build}.{version.Revision}###FCCHInfo";
        }

        public InfoWindow()
            : base(WindowTitle())
        {
            _fileDialogManager = new FileDialogManager();

            _versionOpen = new bool[Changelog.Versions.Length];
            if (_versionOpen.Length > 0) _versionOpen[0] = true;

            Size = new Vector2(640, 460);
            SizeCondition = ImGuiCond.FirstUseEver;
        }

        public void OpenTo(InfoTab tab)
        {
            _pendingTab = tab;
            IsOpen = true;
        }

        public override void PreDraw()
        {
            _fileDialogManager.Draw();
        }

        public override void Draw()
        {
            if (!ImGui.BeginTabBar("FCCHInfoTabs", ImGuiTabBarFlags.None)) return;

            DrawTab(Strings.Info_TabChangelog, nameof(Strings.Info_TabChangelog), InfoTab.Changelog, DrawChangelogTab);
            DrawTab(Strings.Info_TabLogs, nameof(Strings.Info_TabLogs), InfoTab.Logs, DrawLogsTab);
            DrawTab(Strings.Info_TabCredits, nameof(Strings.Info_TabCredits), InfoTab.Credits, DrawCreditsTab);

            ImGui.EndTabBar();
            _pendingTab = null;
        }

        private void DrawTab(string label, string id, InfoTab tab, System.Action body)
        {
            var flags = _pendingTab == tab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
            if (ImGui.BeginTabItem($"{label}###{id}", flags))
            {
                body();
                ImGui.EndTabItem();
            }
        }

        private void DrawChangelogTab()
        {
            _separatorWidth = ImGui.CalcTextSize("·").X;

            int total = Changelog.Versions.Length;
            int pageCount = System.Math.Max(1, (total + VersionsPerPage - 1) / VersionsPerPage);
            _changelogPage = System.Math.Clamp(_changelogPage, 0, pageCount - 1);

            int start = _changelogPage * VersionsPerPage;
            int end = System.Math.Min(start + VersionsPerPage, total);

            float footerHeight = pageCount > 1
                ? ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y
                : 0f;

            if (ImGui.BeginChild("ChangelogVersions", new Vector2(0f, -footerHeight), false))
            {
                ImGui.Dummy(new Vector2(0f, 2f));
                for (int i = start; i < end; i++)
                    DrawVersionFold(i);
            }
            ImGui.EndChild();

            if (pageCount > 1)
                DrawChangelogPager(pageCount);
        }

        private void DrawChangelogPager(int pageCount)
        {
            var style = ImGui.GetStyle();
            ImGui.Separator();

            bool hasPrev = _changelogPage > 0;
            bool hasNext = _changelogPage < pageCount - 1;

            if (!hasPrev) ImGui.BeginDisabled();
            if (ImGui.ArrowButton("clPrev", ImGuiDir.Left) && hasPrev) _changelogPage--;
            if (!hasPrev) ImGui.EndDisabled();

            string label = _pageLabel.Get(nameof(Strings.Info_Page), _changelogPage + 1, pageCount);
            float labelWidth = ImGui.CalcTextSize(label).X;
            float center = (ImGui.GetContentRegionAvail().X - labelWidth) * 0.5f;

            ImGui.SameLine(0f, center > 0f ? center : style.ItemSpacing.X);
            ImGui.AlignTextToFramePadding();
            ImGui.PushStyleColor(ImGuiCol.Text, style.Colors[(int)ImGuiCol.TextDisabled]);
            ImGui.TextUnformatted(label);
            ImGui.PopStyleColor();

            float nextX = ImGui.GetWindowContentRegionMax().X - ImGui.GetFrameHeight();
            ImGui.SameLine();
            ImGui.SetCursorPosX(nextX);
            if (!hasNext) ImGui.BeginDisabled();
            if (ImGui.ArrowButton("clNext", ImGuiDir.Right) && hasNext) _changelogPage++;
            if (!hasNext) ImGui.EndDisabled();
        }

        private static Vector2 BeginBand()
        {
            var start = ImGui.GetCursorScreenPos();
            var drawList = ImGui.GetWindowDrawList();
            drawList.ChannelsSplit(2);
            drawList.ChannelsSetCurrent(1);
            ImGui.Dummy(new Vector2(0f, ImGui.GetStyle().ItemSpacing.Y * 0.5f));
            return start;
        }

        private static void EndBand(Vector2 start, float width)
        {
            ImGui.Dummy(new Vector2(0f, ImGui.GetStyle().ItemSpacing.Y * 0.5f));

            var drawList = ImGui.GetWindowDrawList();
            float end = ImGui.GetCursorScreenPos().Y;
            var fill = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
            fill.W = 0.03f;
            drawList.ChannelsSetCurrent(0);
            drawList.AddRectFilled(start, new Vector2(start.X + width, end),
                ImGui.ColorConvertFloat4ToU32(fill), 4f);
            drawList.ChannelsMerge();
        }

        private void DrawVersionFold(int index)
        {
            var version = Changelog.Versions[index];
            var style = ImGui.GetStyle();
            var drawList = ImGui.GetWindowDrawList();

            float width = ImGui.GetContentRegionAvail().X;
            float height = ImGui.GetFrameHeight();
            float fontSize = ImGui.GetFontSize();
            var origin = ImGui.GetCursorScreenPos();

            ImGui.PushID(version.Label);
            ImGui.InvisibleButton("fold", new Vector2(width, height));
            bool hovered = ImGui.IsItemHovered();
            if (ImGui.IsItemClicked()) _versionOpen[index] = !_versionOpen[index];
            ImGui.PopID();

            bool open = _versionOpen[index];

            var bandColor = open
                ? new Vector4(0.30f, 0.32f, 0.44f, 0.55f)
                : (index % 2 == 0 ? new Vector4(1f, 1f, 1f, 0.04f) : new Vector4(0f, 0f, 0f, 0f));

            if (hovered) bandColor = style.Colors[(int)ImGuiCol.HeaderHovered];

            if (bandColor.W > 0f)
                drawList.AddRectFilled(origin, new Vector2(origin.X + width, origin.Y + height),
                    ImGui.ColorConvertFloat4ToU32(bandColor), 4f);

            uint caretColor = ImGui.ColorConvertFloat4ToU32(style.Colors[(int)ImGuiCol.TextDisabled]);
            float caretCenterX = origin.X + style.FramePadding.X + fontSize * 0.5f;
            float caretCenterY = origin.Y + height * 0.5f;
            float arrow = fontSize * 0.42f;
            if (open)
                drawList.AddTriangleFilled(
                    new Vector2(caretCenterX - arrow * 0.55f, caretCenterY - arrow * 0.35f),
                    new Vector2(caretCenterX + arrow * 0.55f, caretCenterY - arrow * 0.35f),
                    new Vector2(caretCenterX, caretCenterY + arrow * 0.5f), caretColor);
            else
                drawList.AddTriangleFilled(
                    new Vector2(caretCenterX - arrow * 0.35f, caretCenterY - arrow * 0.55f),
                    new Vector2(caretCenterX - arrow * 0.35f, caretCenterY + arrow * 0.55f),
                    new Vector2(caretCenterX + arrow * 0.5f, caretCenterY), caretColor);

            uint accentColor = ImGui.ColorConvertFloat4ToU32(ImGuiColors.DalamudOrange);
            float textX = origin.X + style.FramePadding.X + fontSize + style.ItemInnerSpacing.X;
            float textY = origin.Y + style.FramePadding.Y;
            drawList.AddText(new Vector2(textX, textY), accentColor, version.Label);

            float dateX = textX + ImGui.CalcTextSize(version.Label).X + style.ItemInnerSpacing.X * 2f;
            drawList.AddText(new Vector2(dateX, textY),
                ImGui.ColorConvertFloat4ToU32(style.Colors[(int)ImGuiCol.TextDisabled]), version.Date);

            ImGui.Separator();

            if (open)
            {
                float indent = style.FramePadding.X + fontSize;
                var bodyStart = BeginBand();

                ImGui.Indent(indent);
                float lineX = ImGui.GetCursorPosX() + _separatorWidth + style.ItemInnerSpacing.X * 2f;
                foreach (var line in version.Lines)
                {
                    ImGui.TextUnformatted("·");
                    ImGui.SameLine(0f, 0f);
                    ImGui.SetCursorPosX(lineX);
                    ImGui.PushTextWrapPos(0f);
                    ImGui.TextUnformatted(line);
                    ImGui.PopTextWrapPos();
                }
                ImGui.Unindent(indent);

                EndBand(bodyStart, width);
            }

            ImGui.Dummy(new Vector2(0f, style.ItemSpacing.Y));
        }

        private void DrawLogsTab()
        {
            LogPanel.Draw(_fileDialogManager);
        }

        private void DrawCreditsTab()
        {
            int frame = ImGui.GetFrameCount();
            if (_creditsLastFrame != frame - 1)
            {
                _creditsFold = 0f;
                _creditsDeploy = 0f;
            }
            _creditsLastFrame = frame;
            Step(ref _creditsFold, true, FoldMs);
            Step(ref _creditsDeploy, _creditsFold != 1f, DeployMs);

            if (ImGui.BeginChild("CreditsBody", new Vector2(0f, 0f), false))
            {
                ImGui.Dummy(new Vector2(0f, PageTop * ImGuiHelpers.GlobalScale));
                for (int i = 0; i < Credits.Rows.Length; i++)
                    DrawCreditGroup(i, _creditsFold, _creditsDeploy);
            }
            ImGui.EndChild();
        }

        private static void Step(ref float value, bool target, float durationMs)
        {
            float goal = target ? 1f : 0f;
            if (value == goal) return;

            value += (goal - value) * (1f - System.MathF.Exp(ImGui.GetIO().DeltaTime * (-4000f / durationMs)));
            if (System.MathF.Abs(goal - value) < 0.004f) value = goal;
        }

        public static void OpenLink(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true,
                    Verb = string.Empty,
                });
            }
            catch (System.Exception ex)
            {
                Log.Warning($"[InfoWindow] Failed to open {url}: {ex.Message}");
            }
        }

        private static void DrawCreditGroup(int index, float fold, float deploy)
        {
            var row = Credits.Rows[index];
            var role = Loc.Text(row.RoleKey);
            var style = ImGui.GetStyle();
            var drawList = ImGui.GetWindowDrawList();
            var font = ImGui.GetFont();
            float fontSize = ImGui.GetFontSize();
            float lineHeight = ImGui.GetTextLineHeight();
            float scale = ImGuiHelpers.GlobalScale;
            float stroke = System.MathF.Max(1f, System.MathF.Round(scale));

            var text = style.Colors[(int)ImGuiCol.Text];
            var border = style.Colors[(int)ImGuiCol.Border];
            var edge = Vector4.Lerp(style.Colors[(int)ImGuiCol.PopupBg] with { W = 1f }, border with { W = 1f }, border.W);
            var childBg = style.Colors[(int)ImGuiCol.ChildBg];
            var plate = (childBg.W > 0f ? childBg : style.Colors[(int)ImGuiCol.WindowBg]) + PlateLift;
            var labelFill = Vector4.Lerp(plate, text, LabelFillShare) with { W = 1f };
            var note = text with { W = text.W * NoteAlpha };

            float labelWidth = ImGui.CalcTextSize(role).X + LabelPadX * 2f * scale;
            float width = System.MathF.Max(ImGui.GetContentRegionAvail().X, labelWidth + LabelInset * 2f * scale);
            var origin = ImGui.GetCursorScreenPos();
            float left = System.MathF.Round(origin.X);
            float right = System.MathF.Round(origin.X + width);
            float top = System.MathF.Round(origin.Y);

            float labelHeight = System.MathF.Max(lineHeight, LabelMinHeight * scale);
            float labelLeft = left + LabelInset * scale;
            float labelRight = labelLeft + labelWidth;
            float labelBottom = top + labelHeight;
            float lineY = System.MathF.Round(top + labelHeight * 0.5f);

            float inset = stroke + PlateInset * scale;
            float textLeft = left + inset + PlatePadSide * scale;
            float wrapWidth = System.MathF.Max(1f, right - left - 2f * (inset + PlatePadSide * scale));
            float plateTop = lineY + inset;
            float contentBottom = plateTop + PlatePadTop * scale;
            for (int e = 0; e < row.Entries.Length; e++)
            {
                if (e > 0) contentBottom += EntryGap * scale;
                contentBottom += lineHeight + NameGap * scale + ImGui.CalcTextSize(row.Entries[e].Note, false, wrapWidth).Y;
            }
            float plateBottom = contentBottom + PlatePadBottom * scale;
            float openBottom = plateBottom + inset;
            float bottom = System.MathF.Round(labelBottom + (openBottom - labelBottom) * fold);
            float edgeAlpha = System.MathF.Min(1f, 4f * fold);

            uint edgeColor = ImGui.ColorConvertFloat4ToU32(edge);
            float plateClip = System.MathF.Min(plateBottom, bottom - stroke);
            if (fold > 0f && plateClip > plateTop)
                drawList.AddRectFilled(new Vector2(left + inset, plateTop), new Vector2(right - inset, plateClip),
                    ImGui.ColorConvertFloat4ToU32(plate));

            drawList.AddRectFilled(new Vector2(left, lineY), new Vector2(labelLeft, lineY + stroke), edgeColor);
            drawList.AddRectFilled(new Vector2(labelRight, lineY), new Vector2(right, lineY + stroke), edgeColor);
            if (edgeAlpha > 0f)
            {
                var side = Vector4.Lerp(edge, style.Colors[(int)ImGuiCol.CheckMark] with { W = 1f }, deploy);
                uint sideColor = ImGui.ColorConvertFloat4ToU32(side with { W = edgeAlpha });
                drawList.AddRectFilled(new Vector2(left, lineY + stroke), new Vector2(left + stroke, bottom - stroke), sideColor);
                drawList.AddRectFilled(new Vector2(right - stroke, lineY + stroke), new Vector2(right, bottom - stroke), sideColor);
                drawList.AddRectFilled(new Vector2(left, bottom - stroke), new Vector2(right, bottom),
                    ImGui.ColorConvertFloat4ToU32(edge with { W = edgeAlpha }));
            }

            drawList.AddRectFilled(new Vector2(labelLeft, top), new Vector2(labelRight, labelBottom),
                ImGui.ColorConvertFloat4ToU32(labelFill));
            drawList.AddText(font, fontSize, new Vector2(labelLeft + LabelPadX * scale, top + (labelHeight - lineHeight) * 0.5f),
                ImGui.ColorConvertFloat4ToU32(text), role);

            if (fold > 0f)
            {
                var clip = new Vector4(left, lineY + stroke, right, bottom - stroke);
                uint nameColor = ImGui.ColorConvertFloat4ToU32(text);
                uint noteColor = ImGui.ColorConvertFloat4ToU32(note);
                float nameY = plateTop + PlatePadTop * scale;
                foreach (var entry in row.Entries)
                {
                    float noteY = nameY + lineHeight + NameGap * scale;
                    drawList.AddText(font, fontSize, new Vector2(textLeft, nameY), nameColor, entry.Who, 0f, clip);
                    drawList.AddText(font, fontSize, new Vector2(textLeft, noteY), noteColor, entry.Note, wrapWidth, clip);
                    nameY = noteY + ImGui.CalcTextSize(entry.Note, false, wrapWidth).Y + EntryGap * scale;
                }
            }

            ImGui.Dummy(new Vector2(width, bottom - top + (GapFolded + (GapOpen - GapFolded) * fold) * scale));
        }
    }
}
