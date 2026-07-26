using CodeWalker.GameFiles;
using System.Collections.Generic;
using YmapMerger.Models;

namespace YmapMerger.Core
{
    public static class YmapMergerCore
    {
        /// <summary>
        /// Merges two diff sets into a single entity list.
        /// When both A and B touch the same entity, B wins by default (conflict logged).
        /// </summary>
        public static MergeResult Merge(
            List<EntityDiff> diffsA,
            List<EntityDiff> diffsB,
            YmapFile vanilla,
            string nameA,
            string nameB)
        {
            var result = new MergeResult { SourceMapA = nameA, SourceMapB = nameB };

            // Start from vanilla entity set (baseline)
            var entities = new Dictionary<uint, CEntityDef>();
            if (vanilla?.CEntityDefs != null)
            {
                foreach (var ve in vanilla.CEntityDefs)
                {
                    var veCopy = ve;
                    uint h = EntityComparer.ComputeHash(ref veCopy);
                    entities[h] = ve;
                }
            }

            // Apply A's diffs
            foreach (var diff in diffsA)
            {
                switch (diff.Kind)
                {
                    case DiffKind.Added:
                    case DiffKind.Modified:
                        entities[diff.EntityHash] = diff.Entity;
                        break;
                    case DiffKind.Removed:
                        entities.Remove(diff.EntityHash);
                        break;
                }
            }

            // Build A state for conflict detection
            var afterA = new Dictionary<uint, CEntityDef>(entities);

            // Apply B's diffs, detecting conflicts
            foreach (var diff in diffsB)
            {
                switch (diff.Kind)
                {
                    case DiffKind.Added:
                        if (afterA.ContainsKey(diff.EntityHash))
                        {
                            // B adds something A also added — conflict
                            var conflict = new MergeConflict(diff.EntityHash, afterA[diff.EntityHash], diff.Entity);
                            result.Conflicts.Add(conflict);
                            entities[diff.EntityHash] = conflict.Resolved;
                        }
                        else
                        {
                            entities[diff.EntityHash] = diff.Entity;
                        }
                        break;
                    case DiffKind.Modified:
                        if (afterA.TryGetValue(diff.EntityHash, out var aVer))
                        {
                            // Both modified same entity — conflict
                            var conflict = new MergeConflict(diff.EntityHash, aVer, diff.Entity);
                            result.Conflicts.Add(conflict);
                            entities[diff.EntityHash] = conflict.Resolved;
                        }
                        else
                        {
                            entities[diff.EntityHash] = diff.Entity;
                        }
                        break;
                    case DiffKind.Removed:
                        entities.Remove(diff.EntityHash);
                        break;
                }
            }

            result.Entities.AddRange(entities.Values);
            return result;
        }
    }
}
