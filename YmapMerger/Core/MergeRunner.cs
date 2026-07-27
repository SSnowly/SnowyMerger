using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using YmapMerger.Models;

namespace YmapMerger.Core
{
    public class MergeConflictEntry
    {
        public string Name { get; }
        public List<string> Paths { get; }
        public MergeConflictEntry(string name, List<string> paths) { Name = name; Paths = paths; }
    }

    public static class MergeRunner
    {
        private static readonly string CacheDir = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "vanilla_cache");

        public static List<MergeConflictEntry> ScanConflicts(string modFolder)
        {
            if (!Directory.Exists(modFolder)) return new List<MergeConflictEntry>();

            var allYmaps = Directory.GetFiles(modFolder, "*.ymap", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(modFolder, "*.ymap.xml", SearchOption.AllDirectories));

            return allYmaps
                .GroupBy(p => Path.GetFileNameWithoutExtension(p).Replace(".ymap", ""), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .OrderBy(g => g.Key)
                .Select(g => new MergeConflictEntry(g.Key, g.ToList()))
                .ToList();
        }

        public static async Task RunAsync(
            string gtaPath,
            string modFolder,
            string outputDir,
            List<MergeConflictEntry> selected,
            Action<string> log,
            Action<string> status,
            Action<int> progress)
        {
            var allBaseNames = selected.Select(c => c.Name).ToList();

            var allYbns = FindSiblings(modFolder, allBaseNames, ".ybn")
                .GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            var allYdrs = FindSiblings(modFolder, allBaseNames, ".ydr")
                .GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var ybnConflicts = allYbns.Where(kv => kv.Value.Count > 1).Select(kv => kv.Key).ToList();
            var ydrConflicts = allYdrs.Where(kv => kv.Value.Count > 1).Select(kv => kv.Key).ToList();
            var needsVanilla = allBaseNames.Select(n => n + ".ymap")
                .Concat(ybnConflicts.Select(n => n + ".ybn"))
                .Concat(ydrConflicts.Select(n => n + ".ydr"))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            log($"{selected.Count} conflict(s) selected, extracting {needsVanilla.Count} vanilla file(s)...");

            ExtractResult extractResult = new ExtractResult();
            if (needsVanilla.Count > 0)
            {
                await Task.Run(() =>
                {
                    status("Scanning GTA RPFs...");
                    extractResult = VanillaExtractor.Extract(
                        gtaPath, needsVanilla, CacheDir,
                        msg => status(msg),
                        err => log("[RPF ERROR] " + err));
                });
                log($"Extracted {extractResult.Extracted.Count} vanilla file(s).");
            }

            progress(25);

            var finalYmaps = new Dictionary<string, List<CEntityDef>>(StringComparer.OrdinalIgnoreCase);
            await Task.Run(() =>
            {
                foreach (var entry in selected)
                {
                    string name = entry.Name;
                    status($"Merging {name}...");

                    string? vPath = extractResult.GetPath(name, ".ymap");
                    YmapFile? vanilla = vPath != null ? YmapLoader.Load(vPath) : null;

                    var allDiffs = new List<List<EntityDiff>>();
                    foreach (var path in entry.Paths)
                    {
                        if (YmapLoader.IsFxapProtected(path))
                        {
                            log($"  [{name}] {Path.GetFileName(path)} ({ResourceWriter.GetResourceName(path)}) is FXAP-protected, skipping");
                            continue;
                        }
                        var custom = YmapLoader.Load(path);
                        var diffs = YmapDiffer.Diff(custom, vanilla);
                        allDiffs.Add(diffs);
                        log($"  {name} ({ResourceWriter.GetResourceName(path)}): +{diffs.Count(d => d.Kind == DiffKind.Added)} ~{diffs.Count(d => d.Kind == DiffKind.Modified)} -{diffs.Count(d => d.Kind == DiffKind.Removed)}");
                    }

                    if (allDiffs.Count == 0) continue;

                    var running = allDiffs[0];
                    for (int i = 1; i < allDiffs.Count; i++)
                    {
                        var r = YmapMergerCore.Merge(running, allDiffs[i], vanilla, name, name);
                        if (r.Conflicts.Count > 0)
                            log($"  [{name}] {r.Conflicts.Count} entity conflict(s), last mod wins");
                        running = r.Entities.Select(e => { var ec = e; return new EntityDiff(DiffKind.Added, ec, EntityComparer.ComputeHash(ref ec)); }).ToList();
                    }

                    finalYmaps[name] = running.Select(d => d.Entity).ToList();
                    log($"[ok] {name}: {finalYmaps[name].Count} entities");
                }
            });

            progress(55);

            var finalYbns = new Dictionary<string, YbnMergeResult>(StringComparer.OrdinalIgnoreCase);
            await Task.Run(() =>
            {
                foreach (var kv in allYbns.Where(kv => kv.Value.Count > 1))
                {
                    string name = kv.Key;
                    status($"Merging {name}.ybn...");
                    string? vPath = extractResult.GetPath(name, ".ybn");
                    YbnFile? vanilla = vPath != null ? LoadYbn(vPath) : null;

                    var ybnA = LoadYbn(kv.Value[0]);
                    if (ybnA == null) { log($"  [{name}.ybn] load failed, skipped"); continue; }
                    var diffsA = YbnDiffer.Diff(ybnA, vanilla);
                    var running = YbnDiffer.Merge(diffsA, new List<BoundChildDiff>(), vanilla);
                    for (int i = 1; i < kv.Value.Count; i++)
                    {
                        var diffsNext = YbnDiffer.Diff(LoadYbn(kv.Value[i])!, vanilla);
                        var tempYbn = new YbnFile();
                        var tempComp = new BoundComposite();
                        tempComp.Children = new ResourcePointerArray64<Bounds>();
                        tempComp.Children.data_items = running.Children.ToArray();
                        tempYbn.Bounds = tempComp;
                        running = YbnDiffer.Merge(YbnDiffer.Diff(tempYbn, vanilla), diffsNext, vanilla);
                        if (running.Conflicts.Count > 0)
                            log($"  [{name}.ybn] {running.Conflicts.Count} bound conflict(s)");
                    }
                    finalYbns[name] = running;
                    log($"[ok] {name}.ybn: {running.Children.Count} children");
                }
            });

            progress(70);

            YdrMergeResult finalYdrs = new();
            await Task.Run(() =>
            {
                foreach (var kv in allYdrs.Where(kv => kv.Value.Count > 1))
                {
                    string name = kv.Key;
                    status($"Merging {name}.ydr...");
                    string? vPath = extractResult.GetPath(name, ".ydr");
                    var diffsA = new List<YdrDiff> { YdrDiffer.Diff(kv.Value[0], vPath) };
                    var diffsB = kv.Value.Skip(1).Select(p => YdrDiffer.Diff(p, vPath)).ToList();
                    var merged = YdrDiffer.Merge(diffsA, diffsB);
                    foreach (var kvw in merged.Winners) finalYdrs.Winners[kvw.Key] = kvw.Value;
                    foreach (var c in merged.Conflicts)
                    {
                        finalYdrs.Conflicts.Add(c);
                        log($"  [{name}.ydr] both mods changed, last wins");
                    }
                    log($"[ok] {name}.ydr resolved");
                }
            });

            progress(85);
            status("Merging scenario/meta/heightmap files...");

            var finalYmts = new YmtMergeResult();
            var finalMetas = new MetaFileMergeResult();
            var finalHeightmap = new HeightmapMergeResult();

            await Task.Run(() =>
            {
                var special = ScanSpecialConflicts(modFolder,
                    new[] { "*.ymt", "*.meta", "water.xml", "heightmap.dat" });

                foreach (var kv in special)
                {
                    string name = kv.Key;
                    string extLower = Path.GetExtension(name).ToLowerInvariant();

                    if (extLower == ".ymt")
                    {
                        if (!YmtScenarioMerger.IsScenarioYmt(kv.Value[0]))
                        {
                            log($"  [{name}] not a scenario YMT, skipping");
                            finalYmts.Conflicts.Add(name);
                            continue;
                        }
                        status($"Merging {name}...");
                        var merged = YmtScenarioMerger.Merge(kv.Value, log);
                        if (merged != null)
                        {
                            finalYmts.Merged[Path.GetFileNameWithoutExtension(name)] = merged;
                            log($"[ok] {name} merged");
                        }
                    }
                    else if (name.Equals("heightmap.dat", StringComparison.OrdinalIgnoreCase))
                    {
                        finalHeightmap.ConflictingPaths.AddRange(kv.Value);
                        status("Merging heightmap.dat...");
                        finalHeightmap.MergedData = HeightmapMerger.Merge(kv.Value, log);
                        if (finalHeightmap.MergedData != null)
                            log("[ok] heightmap.dat merged");
                    }
                    else
                    {
                        status($"Merging {name}...");
                        try
                        {
                            string merged = MetaMerger.Merge(kv.Value);
                            finalMetas.Merged[name] = merged;
                            log($"[ok] {name} merged ({kv.Value.Count} sources)");
                        }
                        catch (Exception ex)
                        {
                            finalMetas.Conflicts.Add((name, kv.Value.Count));
                            log($"  [{name}] merge failed: {ex.Message}");
                        }
                    }
                }
            });

            progress(92);
            status("Writing resource...");
            await Task.Run(() => ResourceWriter.WriteResource(
                outputDir, finalYmaps, finalYbns, finalYdrs, finalYmts, finalMetas, finalHeightmap));
            progress(100);
        }

        private static Dictionary<string, List<string>> ScanSpecialConflicts(
            string modFolder, string[] patterns)
        {
            var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pattern in patterns)
            {
                foreach (var file in Directory.GetFiles(modFolder, pattern, SearchOption.AllDirectories))
                {
                    string key = Path.GetFileName(file);
                    if (!groups.TryGetValue(key, out var list))
                        groups[key] = list = new List<string>();
                    list.Add(file);
                }
            }
            return groups
                .Where(kv => kv.Value.Count > 1)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        }

        private static List<string> FindSiblings(string folder, List<string> baseNames, string ext)
        {
            if (!Directory.Exists(folder)) return new List<string>();
            var set = new HashSet<string>(baseNames, StringComparer.OrdinalIgnoreCase);
            return Directory.GetFiles(folder, "*" + ext, SearchOption.AllDirectories)
                .Where(f => set.Contains(Path.GetFileNameWithoutExtension(f)))
                .ToList();
        }

        private static YbnFile? LoadYbn(string path)
        {
            try { var ybn = new YbnFile(); ybn.Load(File.ReadAllBytes(path)); return ybn; }
            catch { return null; }
        }
    }
}
