using System;
using System.Collections.Generic;

namespace CoreHush.Core
{
    public sealed class RowOrderState
    {
        private List<string> _lastKeys = new List<string>();
        private int _ticksSinceSort;
        public const int SortHysteresisTicks = 3;

        public void ResetHysteresis()
        {
            _ticksSinceSort = SortHysteresisTicks;
        }

        // Reorders at most every 3 ticks (or immediately on user change) and freezes while hovering/menu open.
        public List<ProcessRowItem> ApplyStableOrder(List<ProcessRowItem> incoming, bool userInitiated, bool freezeOrder)
        {
            if (incoming == null || incoming.Count == 0)
            {
                _lastKeys.Clear();
                _ticksSinceSort = 0;
                return new List<ProcessRowItem>();
            }

            bool shouldResort = userInitiated || _lastKeys.Count == 0 || (!freezeOrder && _ticksSinceSort >= SortHysteresisTicks);
            if (shouldResort)
            {
                _ticksSinceSort = 0;
                _lastKeys = new List<string>(incoming.Count);
                for (int i = 0; i < incoming.Count; i++)
                {
                    _lastKeys.Add(incoming[i].RowKey);
                }
                return incoming;
            }

            if (!freezeOrder) _ticksSinceSort++;

            Dictionary<string, ProcessRowItem> byKey = new Dictionary<string, ProcessRowItem>(incoming.Count, StringComparer.Ordinal);
            for (int i = 0; i < incoming.Count; i++)
            {
                byKey[incoming[i].RowKey] = incoming[i];
            }

            List<ProcessRowItem> ordered = new List<ProcessRowItem>(incoming.Count);
            HashSet<string> placed = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _lastKeys.Count; i++)
            {
                ProcessRowItem match;
                if (byKey.TryGetValue(_lastKeys[i], out match))
                {
                    ordered.Add(match);
                    placed.Add(match.RowKey);
                }
            }
            for (int i = 0; i < incoming.Count; i++)
            {
                if (!placed.Contains(incoming[i].RowKey))
                {
                    ordered.Add(incoming[i]);
                }
            }
            return ordered;
        }
    }
}
