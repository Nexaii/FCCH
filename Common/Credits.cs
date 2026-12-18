using FCCH.Localization;

namespace FCCH.Common
{
    public static class Credits
    {
        public readonly record struct Entry(string Who, string Note);

        public readonly record struct Row(string RoleKey, Entry[] Entries);

        public static readonly Row[] Rows =
        {
            new(nameof(Strings.Credits_Inspiration),
            [
                new("Taurenkey",
                    "In October 2025, the FC Chest Quick Deposit tweak in Pandora's Box sparked the idea for FCCH. It has come a long way since!"),
            ]),
            new(nameof(Strings.Credits_Contributors),
            [
                new("FabioFrog91", "The searchable bulk lists in the Custom and Ignore tabs started as their idea!"),
                new("Small-Dianer", "Chinese translation, CN testing, and the chest fix report."),
            ]),
        };
    }
}
