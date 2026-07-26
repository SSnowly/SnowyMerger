using CodeWalker.GameFiles;
using SharpDX;
using System;
using System.Collections.Generic;
using YmapMerger.Models;

namespace YmapMerger.Core
{
    public static class YbnDiffer
    {
        // Identity = BoundsType + centroid quantised to 2 decimal places
        public static ulong ChildHash(Bounds b)
        {
            var center = (b.BoxMin + b.BoxMax) * 0.5f;
            ulong tx = (ulong)Math.Abs((long)(center.X * 100));
            ulong ty = (ulong)Math.Abs((long)(center.Y * 100));
            ulong tz = (ulong)Math.Abs((long)(center.Z * 100));
            return ((ulong)b.Type << 48) ^ (tx << 32) ^ (ty << 16) ^ tz;
        }

        public static List<BoundChildDiff> Diff(YbnFile custom, YbnFile? vanilla)
        {
            var result = new List<BoundChildDiff>();

            var customChildren = GetChildren(custom);
            var vanillaChildren = GetChildren(vanilla);

            var vanillaMap = new Dictionary<ulong, Bounds>();
            foreach (var c in vanillaChildren)
                vanillaMap[ChildHash(c)] = c;

            var customHashes = new HashSet<ulong>();
            foreach (var c in customChildren)
            {
                ulong h = ChildHash(c);
                customHashes.Add(h);
                if (!vanillaMap.ContainsKey(h))
                    result.Add(new BoundChildDiff(FileDiffKind.Added, c, h));
            }

            foreach (var c in vanillaChildren)
            {
                ulong h = ChildHash(c);
                if (!customHashes.Contains(h))
                    result.Add(new BoundChildDiff(FileDiffKind.Removed, c, h));
            }

            return result;
        }

        public static YbnMergeResult Merge(
            List<BoundChildDiff> diffsA,
            List<BoundChildDiff> diffsB,
            YbnFile? vanilla)
        {
            var result = new YbnMergeResult();

            // Start from vanilla children as baseline
            var children = new Dictionary<ulong, Bounds>();
            foreach (var c in GetChildren(vanilla))
                children[ChildHash(c)] = c;

            // Apply A
            foreach (var d in diffsA)
            {
                if (d.Kind == FileDiffKind.Added) children[d.ChildHash] = d.Child;
                else if (d.Kind == FileDiffKind.Removed) children.Remove(d.ChildHash);
            }
            var afterA = new Dictionary<ulong, Bounds>(children);

            // Apply B, detect conflicts
            foreach (var d in diffsB)
            {
                if (d.Kind == FileDiffKind.Added)
                {
                    if (afterA.TryGetValue(d.ChildHash, out var aChild))
                    {
                        result.Conflicts.Add((d.ChildHash, aChild, d.Child));
                        children[d.ChildHash] = d.Child; // B wins
                    }
                    else
                    {
                        children[d.ChildHash] = d.Child;
                    }
                }
                else if (d.Kind == FileDiffKind.Removed)
                {
                    children.Remove(d.ChildHash);
                }
            }

            result.Children.AddRange(children.Values);
            return result;
        }

        private static List<Bounds> GetChildren(YbnFile? ybn)
        {
            if (ybn?.Bounds is BoundComposite comp && comp.Children?.data_items != null)
                return new List<Bounds>(comp.Children.data_items);
            if (ybn?.Bounds != null)
                return new List<Bounds> { ybn.Bounds };
            return new List<Bounds>();
        }
    }
}
