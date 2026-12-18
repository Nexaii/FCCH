using System.Collections.Generic;
using FCCH.Common;
using FCCH.Localization;

namespace FCCH.Managers
{
    internal static class MoveReport
    {
        public static bool HasOverflow =>
            OperationManager.LastDepositOverflow.Count > 0
            || OperationManager.LastWithdrawOverflow.Count > 0
            || OperationManager.LastDuplicateOverflow.Count > 0;

        public static void Completed((int Succeeded, int Total, int Refused, int Blocked, bool Suppressed, IReadOnlyList<uint> NotMoved)? batch)
        {
            if (batch.HasValue && batch.Value.Suppressed)
            {
                DiscardOverflow();
                return;
            }

            if (!batch.HasValue && !HasOverflow)
                return;

            var notMoved = new List<string>();
            if (batch.HasValue)
            {
                foreach (var itemId in batch.Value.NotMoved)
                    notMoved.Add(ItemNames.Get(itemId));
            }

            var failed = HasOverflow || notMoved.Count > 0;
            var b = batch.HasValue
                ? ((int, int, int, int)?)(batch.Value.Succeeded, batch.Value.Total, batch.Value.Refused, batch.Value.Blocked)
                : null;
            Send(MoveSummary.Build(b, notMoved, DrainBuckets()), failed);
        }

        public static void Idle(string emptyMessage)
        {
            if (!HasOverflow)
            {
                Chat.Result(emptyMessage);
                return;
            }

            Send(MoveSummary.Build(null, System.Array.Empty<string>(), DrainBuckets()), true);
        }

        private static void Send(string message, bool failed)
        {
            if (failed) Chat.Warn(message);
            else Chat.Result(message);
        }

        private static void DiscardOverflow()
        {
            OperationManager.LastDepositOverflow.Clear();
            OperationManager.LastWithdrawOverflow.Clear();
            OperationManager.LastDuplicateOverflow.Clear();
        }

        private static List<MoveSummary.Bucket> DrainBuckets() => new()
        {
            Drain(Loc.GameText(nameof(Strings.Move_StacksFull)), OperationManager.LastDepositOverflow),
            Drain(Loc.GameText(nameof(Strings.Move_InventoryFull)), OperationManager.LastWithdrawOverflow),
            Drain(Loc.GameText(nameof(Strings.Move_StacksFull)), OperationManager.LastDuplicateOverflow),
        };

        private static MoveSummary.Bucket Drain(string reason, List<(uint ItemId, uint Remaining)> overflow)
        {
            if (overflow.Count == 0)
                return new MoveSummary.Bucket(System.Array.Empty<string>(), reason);

            overflow.Sort((a, b) => b.Remaining.CompareTo(a.Remaining));

            var names = new List<string>(overflow.Count);
            foreach (var entry in overflow)
                names.Add(ItemNames.Get(entry.ItemId));

            overflow.Clear();
            return new MoveSummary.Bucket(names, reason);
        }
    }
}
