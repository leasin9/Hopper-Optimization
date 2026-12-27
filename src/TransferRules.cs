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
            return OutletQuota(surplus, limit);
        }

        // Per-outlet quota sharing the same configured limit while respecting remaining surplus.
        internal static int OutletQuota(int remainingSurplus, int limit)
        {
            int surplus = Math.Max(0, remainingSurplus);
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

        // Ordered, deduplicated list of linked outlet uniqueIds.
        // Preserves backward compatibility with vanilla HOPPER_LINK_INT.
        internal static List<int> ParseLinks(string data, int primaryId = 0)
        {
            var result = new List<int>();
            var seen = new HashSet<int>();
            foreach (string raw in (data ?? "").Split(';'))
            {
                if (int.TryParse(raw, out int id) && id != 0 && seen.Add(id))
                    result.Add(id);
            }
            if (primaryId != 0 && seen.Add(primaryId))
                result.Insert(0, primaryId);
            return result;
        }

        // Zero-allocation membership check equivalent to ParseLinks(data, primaryId).Contains(targetId).
        internal static bool ContainsLink(string data, int primaryId, int targetId)
        {
            if (targetId == 0) return false;
            if (primaryId == targetId) return true;
            if (string.IsNullOrEmpty(data)) return false;

            int start = 0;
            int len = data.Length;
            while (start <= len)
            {
                int sep = data.IndexOf(';', start);
                int end = sep >= 0 ? sep : len;
                if (end > start
                    && int.TryParse(data.AsSpan(start, end - start), out int id)
                    && id == targetId)
                {
                    return true;
                }
                if (sep < 0) break;
                start = sep + 1;
            }
            return false;
        }

        internal static string FormatLinks(IEnumerable<int> ids)
        {
            if (ids == null) return "";
            var seen = new HashSet<int>();
            var clean = new List<int>();
            foreach (int id in ids)
            {
                if (id != 0 && seen.Add(id))
                    clean.Add(id);
            }
            return string.Join(";", clean);
        }

        internal static List<int> AddLink(IEnumerable<int> existing, int outletId)
        {
            var result = new List<int>();
            var seen = new HashSet<int>();
            if (existing != null)
            {
                foreach (int id in existing)
                {
                    if (id != 0 && seen.Add(id))
                        result.Add(id);
                }
            }
            if (outletId != 0 && seen.Add(outletId))
                result.Add(outletId);
            return result;
        }

        internal static List<int> RemoveLink(IEnumerable<int> existing, int outletId)
        {
            var result = new List<int>();
            var seen = new HashSet<int>();
            if (existing != null)
            {
                foreach (int id in existing)
                {
                    if (id != 0 && id != outletId && seen.Add(id))
                        result.Add(id);
                }
            }
            return result;
        }

        internal static List<int> MoveLink(IList<int> existing, int index, int delta)
        {
            var result = existing != null ? new List<int>(existing) : new List<int>();
            int next = index + delta;
            if (index < 0 || index >= result.Count || next < 0 || next >= result.Count || next == index)
                return result;
            int id = result[index];
            result[index] = result[next];
            result[next] = id;
            return result;
        }
    }
}
