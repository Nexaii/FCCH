namespace FCCH.Common
{
    public static class Changelog
    {
        public const int Revision = 6;

        public readonly record struct Version(string Label, string Date, string[] Lines);

        public static readonly Version[] Versions =
        {
            new("2.9.0.0", "2026-12-27",
            [
                "German. Pick it in Settings > General > Language, or leave Automatic to follow Dalamud.",
                "Long tooltips wrap.",
            ]),
            new("2.8.0.0", "2026-12-24",
            [
                "Gil button on the chest toolbar. Left click deposits, right click withdraws. Turn it on in Settings > General > Gil.",
                "Deposit on chest open is now Auto Deposit.",
                "The toolbar keeps your button order after a reload.",
            ]),
            new("2.7.0.0", "2026-12-17",
            [
                "Simplified Chinese. Pick it in Settings > General > Language, or leave Automatic to follow Dalamud.",
                "Always Keep now comes first in the gil settings, and the deposit % counts only gil above it.",
                "Support and Report an issue are now the heart and bug buttons in the settings title bar.",
                "The Credits page got a redesign.",
                "Commands find a closed company chest on any client language.",
                "Deposits no longer stop partway with \"Unable to complete company chest action\".",
            ]),
            new("2.6.0.0", "2026-10-01",
            [
                "Info button in the settings title bar. Opens Changelog, Logs, and Credits.",
                "Logs tab shows recent FCCH activity. Copy, clear, or save it to a file.",
                "Lock and Snap moved from the title bar to the General tab.",
                "One chat line per batch, naming the items that did not fit.",
                "The gil preview no longer says \"Not logged in.\" when you hold 0 gil.",
                "The move count no longer counts HQ items twice with Lower Quality on Deposit.",
            ]),
            new("2.5.1.0", "2026-09-02",
            [
                "Import custom lists from Artisan and Teamcraft text lists.",
                "Artisan: use Export List. Teamcraft: use Copy as Text.",
            ]),
            new("2.5.0.0", "2026-08-25",
            [
                "Automatic gil deposits. Settings, General tab. Choose a percentage or a fixed amount.",
                "Type a category in the Custom or Ignore search box, like Metal, to add every item at once.",
                "Press a cell and drag to copy that value down the list. Undo reverses the last 10.",
                "Gil deposits run when you open the company chest. Always Keep holds back a minimum.",
            ]),
            new("2.4.6.0", "2026-08-03",
            [
                "A full FC chest no longer drops the frame rate while scrolling item names.",
                "Gil withdraw no longer reports a false timeout.",
                "An HQ condition no longer sorts the wrong items.",
            ]),
            new("2.4.5.0", "2026-07-27",
            [
                "Removed the old migrator.",
            ]),
            new("2.4.4.0", "2026-07-23",
            [
                "Withdraw pulls from the rear stack first, so your front stacks stay maxed.",
            ]),
            new("2.4.3.0", "2026-07-15",
            [
                "Quiet Chat toggle for leaner chat output.",
                "Organizer jumps to the affected tab, skips the full rescan, and reports one summary line per job.",
            ]),
            new("2.4.2.0", "2026-07-11",
            [
                "Search bar adjustments.",
            ]),
            new("2.4.1.0", "2026-07-07",
            [
                "Fast Move handles crystals. No number key needed, and deposits work from any open tab.",
                "Corrected the slot order used when depositing and withdrawing.",
            ]),
            new("2.4.0.0", "2026-06-26",
            [
                "Fast Move. Hold a modifier and click an item to send it straight to or from the chest.",
                "Chest search bar with highlighted matches.",
                "Merge action consolidates stacks in place.",
                "Rebuilt Sort to reorder items within the tab natively.",
                "Crystals: right-click a cell to set its keep amount inline. No more popup.",
            ]),
            new("2.3.2.0", "2026-06-05",
            [
                "Moved to puni.sh. Updates switch over automatically.",
            ]),
            new("2.3.1.0", "2026-05-25",
            [
                "Stopped the refusal spam during moves.",
                "Faster indexing between moves.",
            ]),
            new("2.3.0.0", "2026-05-13",
            [
                "Compact item names, item context menu, and toolbar customization. Each optional.",
                "Inline per row buttons on the Custom, Ignore, and Workshop tabs.",
                "Hardened shutdown and teardown for a cleaner exit.",
            ]),
            new("2.2.0.0", "2026-05-08",
            [
                "Per tab control (1 to 5) for Deposit and Withdraw.",
                "Deposit Custom List support.",
                "Updated for game patch API15.",
            ]),
            new("2.1.0.1", "2026-03-03",
            [
                "Workshoppa integration.",
                "Auto Confirm now checks that the FC chest is open, fixing a trade window gil bug.",
                "Updated for game patch 7.45.",
            ]),
            new("2.0.0.5", "2026-02-08",
            [
                "Stability fixes.",
            ]),
            new("2.0.0.0", "2026-01-25",
            [
                "Crystal management. Dedicated tab, deposit and withdraw with keep amounts.",
                "Gil deposit and withdraw commands. gd and gw, with k, m, and all support.",
                "Organizer. Move and Sort items between FC chest tabs.",
                "Updated the license to GNU Affero General Public License v3.0.",
            ]),
        };
    }
}
