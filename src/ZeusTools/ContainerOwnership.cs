using System;
using System.Collections.Generic;

namespace ZeusTweaker
{
    // Process-local immutable recipe metadata, never a cache of executable contents.
    internal static class ContainerOwnership
    {
        private static readonly object Sync = new object();
        private static readonly Dictionary<string, bool[]> Maps = new Dictionary<string, bool[]>();

        internal static bool HasUnknownBytes(byte[] bytes, PeSectionHeader container, GameVersionFamily family)
        {
            int start = checked((int)container.PointerToRawData);
            int length = checked((int)container.SizeOfRawData);
            string key = family.ToString() + ":" + start + ":" + length;
            bool[] map;
            lock (Sync)
            {
                if (!Maps.TryGetValue(key, out map))
                {
                    ExecutablePatchCatalog catalog = family == GameVersionFamily.EngGog
                        ? ExecutablePatchCatalog.ForEngGog() : ExecutablePatchCatalog.ForChineseCompact();
                    map = new bool[length];
                    int end = checked(start + length);
                    foreach (ExecutablePatchDefinition definition in catalog.Definitions)
                        foreach (ExecutablePatchRange range in definition.Ranges)
                            for (int offset = Math.Max(start, range.FileOffset);
                                offset < Math.Min(end, checked(range.FileOffset + range.Length)); offset++)
                                map[offset - start] = true;
                    Maps.Add(key, map);
                }
            }
            for (int offset = 0; offset < map.Length; offset++)
                if (!map[offset] && bytes[start + offset] != 0) return true;
            return false;
        }
    }
}
