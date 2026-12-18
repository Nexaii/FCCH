using System;
using System.Collections.Generic;
using System.Text;
using FCCH.Localization;

namespace FCCH.UI
{
    internal class UndoStack<T>
    {
        public const int Depth = 10;

        private static readonly Func<string> Unlabeled = static () => string.Empty;

        private readonly List<(List<T> Snapshot, Func<string> Label)> _entries = new();
        private readonly Func<T, T> _clone;
        private string _tooltip = string.Empty;
        private int _tooltipVersion = -1;

        public UndoStack(Func<T, T> clone)
        {
            _clone = clone;
        }

        public int Count => _entries.Count;

        public void Capture(List<T> source, Func<string>? label = null)
        {
            var snapshot = new List<T>(source.Count);
            for (var i = 0; i < source.Count; i++)
                snapshot.Add(_clone(source[i]));

            _entries.Add((snapshot, label ?? Unlabeled));

            if (_entries.Count > Depth)
                _entries.RemoveAt(0);
            _tooltipVersion = -1;
        }

        public void Relabel(Func<string> label)
        {
            var last = _entries.Count - 1;
            _entries[last] = (_entries[last].Snapshot, label);
            _tooltipVersion = -1;
        }

        public void Discard()
        {
            _entries.RemoveAt(_entries.Count - 1);
            _tooltipVersion = -1;
        }

        public List<T> Pop()
        {
            var last = _entries.Count - 1;
            var snapshot = _entries[last].Snapshot;
            _entries.RemoveAt(last);
            _tooltipVersion = -1;
            return snapshot;
        }

        public string Tooltip()
        {
            if (_tooltipVersion == Loc.Version)
                return _tooltip;

            var last = _entries.Count - 1;
            var text = new StringBuilder();
            text.Append("> ").Append(_entries[last].Label());

            for (var i = last - 1; i >= 0; i--)
                text.Append("\n  ").Append(_entries[i].Label());

            _tooltip = text.ToString();
            _tooltipVersion = Loc.Version;
            return _tooltip;
        }
    }
}
