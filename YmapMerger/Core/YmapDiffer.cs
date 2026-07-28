using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using YmapMerger.Models;

namespace YmapMerger.Core
{
    public static class YmapDiffer
    {
        public static List<EntityDiff> Diff(YmapFile custom, YmapFile? vanilla)
        {
            var result = new List<EntityDiff>();

            if (custom.CEntityDefs == null) return result;

            var vanillaLookup = new Dictionary<uint, CEntityDef>();
            if (vanilla?.CEntityDefs != null)
            {
                foreach (var ve in vanilla.CEntityDefs)
                {
                    var veCopy = ve;
                    uint h = EntityComparer.ComputeHash(ref veCopy);
                    vanillaLookup[h] = ve;
                }
            }

            foreach (var ce in custom.CEntityDefs)
            {
                var ceCopy = ce;
                uint h = EntityComparer.ComputeHash(ref ceCopy);

                if (vanillaLookup.TryGetValue(h, out var ve))
                {
                    var veCopy = ve;
                    if (!EntityComparer.RotationsEqual(ce.rotation, veCopy.rotation)
                        || Math.Abs(ce.lodDist - veCopy.lodDist) > 0.01f
                        || ce.flags != veCopy.flags)
                    {
                        result.Add(new EntityDiff(DiffKind.Modified, ce, h, ve));
                    }
                }
                else
                {
                    result.Add(new EntityDiff(DiffKind.Added, ce, h));
                }
            }

            if (vanilla?.CEntityDefs != null)
            {
                var customHashes = new HashSet<uint>();
                foreach (var ce in custom.CEntityDefs)
                {
                    var ceCopy = ce;
                    customHashes.Add(EntityComparer.ComputeHash(ref ceCopy));
                }

                foreach (var ve in vanilla.CEntityDefs)
                {
                    var veCopy = ve;
                    uint h = EntityComparer.ComputeHash(ref veCopy);
                    if (!customHashes.Contains(h))
                        result.Add(new EntityDiff(DiffKind.Removed, ve, h));
                }
            }

            return result;
        }
    }
}
