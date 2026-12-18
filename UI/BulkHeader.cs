using FCCH.Localization;

namespace FCCH.UI
{
    internal static class BulkHeader
    {
        public const int ConfirmThreshold = 50;

        private static readonly Loc.Cached<int, string> TooltipText = new();

        public static string Tooltip(int shown, int total, string destination, bool mixed)
        {
            var key = (mixed, shown == total) switch
            {
                (true, true) => nameof(Strings.Bulk_Mixed),
                (true, false) => nameof(Strings.Bulk_MixedShown),
                (false, true) => nameof(Strings.Bulk_SetAll),
                _ => nameof(Strings.Bulk_SetAllShown),
            };
            return TooltipText.Get(key, shown, destination);
        }
    }
}
