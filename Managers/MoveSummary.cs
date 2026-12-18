using System.Collections.Generic;
using System.Text;
using FCCH.Localization;

namespace FCCH.Managers
{
    internal static class MoveSummary
    {
        internal readonly struct Bucket
        {
            public readonly IReadOnlyList<string> Names;
            public readonly string Reason;

            public Bucket(IReadOnlyList<string> names, string reason)
            {
                Names = names;
                Reason = reason;
            }
        }

        public static string Build((int Succeeded, int Total, int Refused, int Blocked)? batch, IReadOnlyList<string> notMoved, IReadOnlyList<Bucket> buckets)
        {
            var unfit = 0;
            foreach (var bucket in buckets)
                unfit += bucket.Names.Count;

            var clauses = new List<string>();
            string head;

            if (batch.HasValue)
            {
                var b = batch.Value;
                head = b.Succeeded == 0
                    ? Loc.GameText(nameof(Strings.Move_NothingMoved))
                    : Loc.GameFormat(nameof(Strings.Move_Moved), b.Succeeded, b.Total + unfit);
                if (b.Refused > 0) clauses.Add(Loc.GameFormat(nameof(Strings.Move_Refused), b.Refused));
                if (b.Blocked > 0) clauses.Add(Loc.GameFormat(nameof(Strings.Move_Blocked), b.Blocked));
            }
            else
            {
                head = Loc.GameText(nameof(Strings.Move_NothingMoved));
            }

            if (notMoved.Count > 0) clauses.Add(Loc.GameFormat(nameof(Strings.Move_NotMoved), Names(notMoved)));

            foreach (var bucket in buckets)
            {
                if (bucket.Names.Count == 0) continue;
                clauses.Add(Loc.GameFormat(nameof(Strings.Move_DidNotFit), Names(bucket.Names), bucket.Reason));
            }

            var separator = Loc.GameText(nameof(Strings.Move_Separator));
            var text = new StringBuilder(head);
            foreach (var clause in clauses)
                text.Append(separator).Append(clause);
            text.Append(Loc.GameText(nameof(Strings.Move_End)));
            return text.ToString();
        }

        private static string Names(IReadOnlyList<string> names) => names.Count switch
        {
            1 => names[0],
            2 => Loc.GameFormat(nameof(Strings.Move_NamesTwo), names[0], names[1]),
            _ => Loc.GameFormat(nameof(Strings.Move_NamesMore), names[0], names[1], names.Count - 2),
        };
    }
}
