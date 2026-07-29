using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace YmapMerger.Core
{
    public static class YbnDiffer
    {
        // Merge conflicting YBN files.
        //
        // Identity uses the binary centroid hash (type + quantised position) rather than
        // full-XML hashing, because modding tools often recompute BVH nodes and child
        // transforms when they re-export, making identical geometry produce different XML.
        //
        // Output goes through an XML round-trip so every block gets a fresh FilePosition
        // (avoids the "invalid fixup" crash that the old binary-splice approach caused).

        // ── public entry point ─────────────────────────────────────────────────

        public static byte[]? MergeYbn(
            string? vanillaPath,
            List<string> modPaths,
            Action<string>? log = null)
        {
            var vanilla = vanillaPath != null ? LoadYbn(vanillaPath) : null;
            var mods    = modPaths.Select(LoadYbn).ToList();
            if (mods.All(y => y == null)) return null;

            var baseYbn = vanilla ?? mods.First(m => m != null)!;

            // We can only merge BoundComposite roots (the normal map-cell type).
            if (!(baseYbn.Bounds is BoundComposite))
            {
                log?.Invoke("  YBN root is not a composite — last-wins");
                return mods.Last(m => m != null)?.Save();
            }

            // ── binary diff ───────────────────────────────────────────────────
            var vanillaChildren = GetChildren(vanilla);
            var baseChildren    = GetChildren(baseYbn);

            var vanillaHashes = new HashSet<ulong>(vanillaChildren.Select(ChildHash));

            // Additions: children in any mod but NOT in vanilla
            var addedHashes   = new HashSet<ulong>();
            var toAdd         = new List<Bounds>();

            // Removals: vanilla children absent from ANY mod
            var toRemove = new HashSet<ulong>();

            foreach (var mod in mods)
            {
                if (mod == null) continue;
                var modChildren = GetChildren(mod);
                var modHashes   = new HashSet<ulong>(modChildren.Select(ChildHash));

                foreach (var child in modChildren)
                {
                    ulong h = ChildHash(child);
                    if (!vanillaHashes.Contains(h) && addedHashes.Add(h))
                        toAdd.Add(child);
                }

                if (vanilla != null)
                    foreach (var vh in vanillaHashes)
                        if (!modHashes.Contains(vh))
                            toRemove.Add(vh);
            }

            // ── XML output ────────────────────────────────────────────────────
            string baseXml = YbnXml.GetXml(baseYbn);
            var mergedDoc  = new XmlDocument();
            mergedDoc.LoadXml(baseXml);

            XmlNode? childrenNode = mergedDoc.SelectSingleNode("//Children");
            if (childrenNode == null)
            {
                log?.Invoke("  YBN has no Children node — last-wins");
                return mods.Last(m => m != null)?.Save();
            }

            // Binary index i  ←→  XML node i  (same insertion order guaranteed by CodeWalker)
            var xmlItems = childrenNode.SelectNodes("Item")!
                           .Cast<XmlNode>().ToList();

            // Apply removals: remove XML nodes whose binary counterpart is flagged
            int removed = 0;
            for (int i = 0; i < baseChildren.Count && i < xmlItems.Count; i++)
            {
                if (toRemove.Contains(ChildHash(baseChildren[i])))
                {
                    childrenNode.RemoveChild(xmlItems[i]);
                    removed++;
                }
            }

            // Apply additions: serialise each new Bounds to an XML fragment and insert
            int added = 0;
            foreach (var bounds in toAdd)
            {
                var sb2 = new StringBuilder();
                Bounds.WriteXmlNode(bounds, sb2, 0, "Item");
                var tmp = new XmlDocument();
                tmp.LoadXml(sb2.ToString());
                childrenNode.AppendChild(mergedDoc.ImportNode(tmp.DocumentElement!, true));
                added++;
            }

            log?.Invoke($"  YBN merge: +{added} added, -{removed} removed");

            // Re-import through XmlYbn so every resource block gets a fresh FilePosition
            var result = XmlYbn.GetYbn(mergedDoc.OuterXml);
            return result?.Bounds != null ? result.Save() : null;
        }

        // ── binary helpers ─────────────────────────────────────────────────────

        // Identity: BoundsType + centroid quantised to 2 decimal places.
        // Cast to long (no Math.Abs) to preserve sign — (-X,Y,Z) ≠ (+X,Y,Z).
        // FNV-1a mixing avoids the XOR-shift collisions the old packing had.
        public static ulong ChildHash(Bounds b)
        {
            var center = (b.BoxMin + b.BoxMax) * 0.5f;
            ulong bx   = (ulong)(long)(center.X * 100);
            ulong by   = (ulong)(long)(center.Y * 100);
            ulong bz   = (ulong)(long)(center.Z * 100);
            ulong type = (ulong)b.Type;
            const ulong basis = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            ulong h = basis;
            h = (h ^ type) * prime;
            h = (h ^ bx)   * prime;
            h = (h ^ by)   * prime;
            h = (h ^ bz)   * prime;
            return h;
        }

        private static List<Bounds> GetChildren(YbnFile? ybn)
        {
            if (ybn?.Bounds is BoundComposite comp && comp.Children?.data_items != null)
                return new List<Bounds>(comp.Children.data_items);
            if (ybn?.Bounds != null)
                return new List<Bounds> { ybn.Bounds };
            return new List<Bounds>();
        }

        private static YbnFile? LoadYbn(string path)
        {
            try { var y = new YbnFile(); y.Load(File.ReadAllBytes(path)); return y; }
            catch { return null; }
        }
    }
}
