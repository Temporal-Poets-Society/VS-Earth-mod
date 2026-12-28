using System;

namespace EarthMap.Core
{
    /// <summary>Deposits at one column, oldest first, stored inline up to Max.</summary>
    public struct GroundPlan
    {
        public const int Max = 6;
        GroundDeposit d0, d1, d2, d3, d4, d5;
        double s0, s1, s2, s3, s4, s5;
        public int Count { get; private set; }

        /// <summary>The youngest deposit (the top of the cover), null when none.</summary>
        public readonly GroundDeposit Youngest => Count > 0 ? Deposit(Count - 1) : null;

        /// <summary>Adds a younger deposit after removals; false when the plan is full.</summary>
        public bool Add(GroundDeposit deposit)
        {
            if (deposit == null) return false;
            if (deposit.Whole) Count = 0;
            else foreach (var ev in deposit.Removes) Remove(ev);
            if (Count == Max) return false;
            Set(Count, deposit, deposit.Fixed ? deposit.Metres : deposit.Share);
            Count++;
            return true;
        }

        public void Remove(GroundEventKind kind)
        {
            int n = 0;
            for (int i = 0; i < Count; i++)
                if (Deposit(i).Event != kind) { if (n != i) Set(n, Deposit(i), ShareOf(i)); n++; }
            Count = n;
        }

        void Set(int i, GroundDeposit d, double share)
        {
            switch (i)
            {
                case 0: d0 = d; s0 = share; break;
                case 1: d1 = d; s1 = share; break;
                case 2: d2 = d; s2 = share; break;
                case 3: d3 = d; s3 = share; break;
                case 4: d4 = d; s4 = share; break;
                default: d5 = d; s5 = share; break;
            }
        }

        /// <summary>The deposit left <paramref name="i"/>th (0: the oldest).</summary>
        public readonly GroundDeposit Deposit(int i) => i switch { 0 => d0, 1 => d1, 2 => d2, 3 => d3, 4 => d4, 5 => d5, _ => throw new ArgumentOutOfRangeException(nameof(i)) };
        /// <summary>Its share of the cover, or its metres when it has its own (not read for the oldest, which takes the rest).</summary>
        public readonly double ShareOf(int i) => i switch { 0 => s0, 1 => s1, 2 => s2, 3 => s3, 4 => s4, 5 => s5, _ => throw new ArgumentOutOfRangeException(nameof(i)) };

        public readonly override string ToString()
        {
            if (Count == 0) return "none";
            var parts = new string[Count];
            for (int i = Count - 1; i >= 0; i--)
            {
                var d = Deposit(i);
                parts[Count - 1 - i] = i == 0 ? $"{d.Name} ({d.Event}, the rest)"
                    : string.Format(System.Globalization.CultureInfo.InvariantCulture, d.Fixed ? "{0} ({1}, {2:0.#} m)" : "{0} ({1}, {2:0%})", d.Name, d.Event, ShareOf(i));
            }
            return string.Join(" on ", parts);
        }
    }
}
