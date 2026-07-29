using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using YmapMerger.Models;

namespace YmapMerger.Core
{
    public static class YdrDiffer
    {
        // ── whole-file diff (kept for conflict detection / fallback) ───────────

        public static YdrDiff Diff(string modPath, string? vanillaPath)
        {
            string name = Path.GetFileNameWithoutExtension(modPath);
            if (vanillaPath == null || !File.Exists(vanillaPath))
                return new YdrDiff(name, true, modPath);

            bool changed = !FilesIdentical(modPath, vanillaPath);
            return new YdrDiff(name, changed, modPath);
        }

        // ── model-level merge (XML round-trip to avoid resource-fixup issues) ──

        // The approach:
        //   1. Export every YDR to CodeWalker XML (full vertex/index data is preserved).
        //   2. Build a vanilla hash set per LOD level so we know which models are "added by a mod".
        //   3. For each mod, import any model <Item> whose hash is not in vanilla and not already
        //      in the merged set.  Remap each geometry's ShaderIndex from the mod's shader table
        //      to the growing merged shader table (deduplicating by shader InnerXml).
        //   4. Serialise the merged XmlDocument back to a string and re-import it with XmlYdr —
        //      this gives every block a fresh FilePosition, avoiding the "invalid fixup" crash.

        private static readonly string[] LodTags =
        {
            "DrawableModelsHigh",
            "DrawableModelsMedium",
            "DrawableModelsLow",
            "DrawableModelsVeryLow",
        };

        public static byte[]? MergeDrawable(
            string? vanillaPath,
            List<string> modPaths,
            Action<string>? log = null)
        {
            var vanilla = vanillaPath != null ? LoadYdr(vanillaPath) : null;
            var mods    = modPaths.Select(LoadYdr).ToList();
            if (mods.All(y => y == null)) return null;

            string? vanillaXml = vanilla != null ? YdrXml.GetXml(vanilla) : null;
            var modXmls = mods.Select(m => m != null ? YdrXml.GetXml(m) : null).ToList();

            string baseXml = vanillaXml ?? modXmls.First(x => x != null)!;

            // mergedDoc is what we'll write output from
            var mergedDoc = new XmlDocument();
            mergedDoc.LoadXml(baseXml);
            XmlNode root = mergedDoc.DocumentElement!;

            // Vanilla model hashes per LOD (empty HashSet when no vanilla)
            var vanillaHashes = BuildLodHashes(vanillaXml);

            // Start with the merged hashes equal to the base's models
            var mergedHashes = BuildLodHashes(baseXml);

            // Merged shader table: InnerXml-key → index in merged doc
            XmlNode? shadersNode = root.SelectSingleNode("ShaderGroup/Shaders");
            var shaderKeyToIndex = new Dictionary<string, int>();
            int shaderCount = 0;
            if (shadersNode != null)
                foreach (XmlNode s in shadersNode.SelectNodes("Item")!)
                {
                    var key = Normalize(s.InnerXml);
                    if (!shaderKeyToIndex.ContainsKey(key))
                        shaderKeyToIndex[key] = shaderCount;
                    shaderCount++;
                }

            int totalAdded = 0;

            foreach (var modXml in modXmls)
            {
                if (modXml == null) continue;

                var modDoc = new XmlDocument();
                modDoc.LoadXml(modXml);
                XmlNode modRoot = modDoc.DocumentElement!;

                var modShaderItems = modRoot
                    .SelectNodes("ShaderGroup/Shaders/Item")?
                    .Cast<XmlNode>().ToArray() ?? Array.Empty<XmlNode>();

                foreach (var lodTag in LodTags)
                {
                    var vanillaLod = vanillaHashes.TryGetValue(lodTag, out var v) ? v : new HashSet<string>();
                    var mergedLod  = mergedHashes[lodTag];

                    var modLodNode = modRoot.SelectSingleNode(lodTag);
                    if (modLodNode == null) continue;

                    // Find or create the LOD container in the merged doc
                    XmlNode? mergedLodNode = root.SelectSingleNode(lodTag);

                    foreach (XmlNode modelItem in modLodNode.SelectNodes("Item")!)
                    {
                        string h = HashModelNode(modelItem);
                        if (vanillaLod.Contains(h)) continue; // unchanged from vanilla
                        if (!mergedLod.Add(h))      continue; // already in merged set

                        // Import the model node into mergedDoc (deep clone into new DOM)
                        var imported = (XmlNode)mergedDoc.ImportNode(modelItem, true);

                        // Remap every ShaderIndex from mod-local → merged-table indices
                        foreach (XmlNode si in imported.SelectNodes(".//ShaderIndex")!)
                        {
                            var attr = si.Attributes?["value"];
                            if (attr == null) continue;
                            if (!ushort.TryParse(attr.Value, out ushort srcIdx)) continue;

                            XmlNode? modShader = srcIdx < modShaderItems.Length ? modShaderItems[srcIdx] : null;
                            if (modShader == null) continue;

                            string key = Normalize(modShader.InnerXml);
                            if (!shaderKeyToIndex.TryGetValue(key, out int newIdx))
                            {
                                newIdx = shaderCount++;
                                shaderKeyToIndex[key] = newIdx;
                                // Append this shader to the merged doc's Shaders list
                                if (shadersNode == null)
                                {
                                    // Create ShaderGroup/Shaders if base had none
                                    var sg = mergedDoc.CreateElement("ShaderGroup");
                                    shadersNode = mergedDoc.CreateElement("Shaders");
                                    sg.AppendChild(shadersNode);
                                    root.AppendChild(sg);
                                }
                                shadersNode.AppendChild(mergedDoc.ImportNode(modShader, true));
                            }
                            attr.Value = newIdx.ToString();
                        }

                        if (mergedLodNode == null)
                        {
                            mergedLodNode = mergedDoc.CreateElement(lodTag);
                            root.AppendChild(mergedLodNode);
                        }
                        mergedLodNode.AppendChild(imported);
                        totalAdded++;
                    }
                }
            }

            // Apply removals: vanilla models explicitly absent in any mod are deleted from the output.
            // Only meaningful when vanilla is available; without it we can't know what was "removed".
            int totalRemoved = 0;
            if (vanillaHashes.Any(kv => kv.Value.Count > 0))
            {
                // Build per-LOD set of hashes removed by any mod
                var removedPerLod = LodTags.ToDictionary(t => t, _ => new HashSet<string>());
                foreach (var modXml in modXmls)
                {
                    if (modXml == null) continue;
                    var modLodHashes = BuildLodHashes(modXml);
                    foreach (var lodTag in LodTags)
                    {
                        var vanillaLod = vanillaHashes.TryGetValue(lodTag, out var v) ? v : new HashSet<string>();
                        var modLod     = modLodHashes.TryGetValue(lodTag, out var m) ? m : new HashSet<string>();
                        foreach (var vh in vanillaLod)
                            if (!modLod.Contains(vh))
                                removedPerLod[lodTag].Add(vh);
                    }
                }

                foreach (var lodTag in LodTags)
                {
                    var toRemove = removedPerLod[lodTag];
                    if (toRemove.Count == 0) continue;

                    var lodNode = root.SelectSingleNode(lodTag);
                    if (lodNode == null) continue;

                    foreach (XmlNode modelItem in lodNode.SelectNodes("Item")!.Cast<XmlNode>().ToList())
                    {
                        string h = HashModelNode(modelItem);
                        if (toRemove.Contains(h))
                        {
                            lodNode.RemoveChild(modelItem);
                            totalRemoved++;
                        }
                    }
                }
            }

            log?.Invoke($"  model merge: +{totalAdded} added, -{totalRemoved} removed, {shaderCount} shader(s) total");

            // Re-parse through XmlYdr so all resource blocks get fresh FilePositions
            var mergedYdr = XmlYdr.GetYdr(mergedDoc.OuterXml);
            return mergedYdr?.Save();
        }

        // ── helpers ─────────────────────────────────────────────────────────────

        private static Dictionary<string, HashSet<string>> BuildLodHashes(string? xml)
        {
            var result = LodTags.ToDictionary(t => t, _ => new HashSet<string>());
            if (xml == null) return result;
            var doc = new XmlDocument();
            doc.LoadXml(xml);
            XmlNode root = doc.DocumentElement!;
            foreach (var tag in LodTags)
                foreach (XmlNode item in root.SelectNodes($"{tag}/Item")!)
                    result[tag].Add(HashModelNode(item));
            return result;
        }

        // Hash a DrawableModel <Item> node excluding ShaderIndex values.
        // Two models compiled with different shader-table layouts but identical geometry
        // would otherwise get different hashes and be treated as distinct objects.
        private static string HashModelNode(XmlNode node)
        {
            var clone = node.CloneNode(true);
            foreach (XmlNode si in clone.SelectNodes(".//ShaderIndex")!.Cast<XmlNode>().ToList())
                si.ParentNode?.RemoveChild(si);
            return XmlMergeHelper.HashNode(clone);
        }

        private static string Normalize(string xml) => XmlMergeHelper.Normalize(xml);

        // ── legacy whole-file merge (kept as fallback) ──────────────────────────

        public static YdrMergeResult Merge(
            List<YdrDiff> diffsA,
            List<YdrDiff> diffsB)
        {
            var result = new YdrMergeResult();

            foreach (var d in diffsA)
                if (d.ChangedFromVanilla)
                    result.Winners[d.Name] = d.SourcePath;

            foreach (var d in diffsB)
            {
                if (!d.ChangedFromVanilla) continue;
                if (result.Winners.TryGetValue(d.Name, out string? existing))
                {
                    result.Conflicts.Add((d.Name, existing, d.SourcePath));
                    result.Winners[d.Name] = d.SourcePath; // B wins
                }
                else
                {
                    result.Winners[d.Name] = d.SourcePath;
                }
            }

            return result;
        }

        // ── file helpers ─────────────────────────────────────────────────────────

        private static YdrFile? LoadYdr(string path)
        {
            try
            {
                var ydr = new YdrFile();
                ydr.Load(File.ReadAllBytes(path));
                return ydr;
            }
            catch { return null; }
        }

        private static bool FilesIdentical(string a, string b)
        {
            using var sha = SHA256.Create();
            return HashFile(sha, a) == HashFile(sha, b);
        }

        private static string HashFile(SHA256 sha, string path)
        {
            using var fs = File.OpenRead(path);
            return Convert.ToBase64String(sha.ComputeHash(fs));
        }
    }
}
