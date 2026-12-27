using System;
using System.Collections.Generic;
using System.Linq;

namespace HopperOptimization
{
    internal static class TransferRules
    {
        internal const int MaxLimit = 100;

        // Apply the quota once per identifier, across all stacks.
        internal static int Available(int total, int keep, int limit)
        {
            int surplus = Math.Max(0, total - keep);
            return limit > 0 ? Math.Min(surplus, limit) : surplus;
        }

        // HopperHelper already uses ';' as the separator between item identifiers.
        internal static Dictionary<string, int> Parse(string data)
        {
            var limits = new Dictionary<string, int>();
            foreach (string entry in (data ?? "").Split(';'))
            {
                int sep = entry.LastIndexOf('=');
                if (sep > 0 && int.TryParse(entry.Substring(sep + 1), out int count)
                    && count > 0 && count <= MaxLimit)
                    limits[entry.Substring(0, sep)] = count;
            }
            return limits;
        }

        internal static string FormatItems(Dictionary<string, int> limits, IEnumerable<string> allowedIds = null)
        {
            if (limits == null || limits.Count == 0) return "";
            if (allowedIds != null)
            {
                var seen = new HashSet<string>();
                var entries = new List<string>();
                foreach (string id in allowedIds)
                {
                    if (seen.Add(id) && limits.TryGetValue(id, out int count) && count > 0 && count <= MaxLimit)
                        entries.Add(id + "=" + count);
                }
                return string.Join(";", entries);
            }
            return string.Join(";", limits
                .Where(kv => kv.Value > 0 && kv.Value <= MaxLimit)
                .Select(kv => kv.Key + "=" + kv.Value));
        }
    }
}
