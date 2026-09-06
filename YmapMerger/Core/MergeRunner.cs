using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using YmapMerger.Models;
using static YmapMerger.Models.LODLightDiffKind;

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

        private static readonly string[] SupportedPatterns = new[]
        {
            "*.ymap", "*.ymap.xml",
            "*.ybn", "*.ydr",
            "*.ymt", "*.meta", "water.xml",
            "heightmap.dat",
        };

        public static List<MergeConflictEntry> ScanConflicts(IReadOnlyList<string> modFolders)
        {
            var allFiles = modFolders
                .Where(Directory.Exists)
                .SelectMany(folder => SupportedPatterns
                    .SelectMany(p => Directory.GetFiles(folder, p, SearchOption.AllDirectories)));

            return allFiles
                .GroupBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .OrderBy(g => g.Key)
                .Select(g => new MergeConflictEntry(g.Key, g.ToList()))
                .ToList();
        }

        public static int CountSupportedFiles(IReadOnlyList<string> modFolders)
        {
            return modFolders
                .Where(Directory.Exists)
                .SelectMany(folder => SupportedPatterns
                    .SelectMany(p => Directory.GetFiles(folder, p, SearchOption.AllDirectories)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
        }

        private static bool IsYmap(string name) =>
            name.EndsWith(".ymap", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".ymap.xml", StringComparison.OrdinalIgnoreCase);

        private static string YmapBaseName(string fileName)
        {
            string noExt = Path.GetFileNameWithoutExtension(fileName);
            if (noExt.EndsWith(".ymap", StringComparison.OrdinalIgnoreCase))
                noExt = noExt.Substring(0, noExt.Length - 5);
            return noExt;
        }

        public static async Task RunAsync(
            string gtaPath,
            IReadOnlyList<string> modFolders,
            string outputDir,
            List<MergeConflictEntry> selected,
            Action<string> log,
            Action<string> status,
            Action<int> progress,
            float downDistance = 999f)
        {
            var ymapSelected = selected.Where(c => IsYmap(c.Name)).ToList();
            var ybnSelected  = selected.Where(c => c.Name.EndsWith(".ybn", StringComparison.OrdinalIgnoreCase)).ToList();
            var ydrSelected  = selected.Where(c => c.Name.EndsWith(".ydr", StringComparison.OrdinalIgnoreCase)).ToList();
            var specialSelectedNames = new HashSet<string>(
                selected.Where(c => !IsYmap(c.Name) &&
                                    !c.Name.EndsWith(".ybn", StringComparison.OrdinalIgnoreCase) &&
                                    !c.Name.EndsWith(".ydr", StringComparison.OrdinalIgnoreCase))
                        .Select(c => c.Name), StringComparer.OrdinalIgnoreCase);

            var allBaseNames = ymapSelected.Select(c => YmapBaseName(c.Name)).ToList();

            // ybn: siblings of ymap conflicts + directly selected ybn
            var siblingYbns = FindSiblings(modFolders, allBaseNames, ".ybn");
            var directYbns  = ybnSelected.SelectMany(c => c.Paths);
            var allYbns = siblingYbns.Concat(directYbns)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var siblingYdrs = FindSiblings(modFolders, allBaseNames, ".ydr");
            var directYdrs  = ydrSelected.SelectMany(c => c.Paths);
            var allYdrs = siblingYdrs.Concat(directYdrs)
                .Distinct(StringComparer.OrdinalIgnoreCase)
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

            var finalYmaps = new Dictionary<string, (List<CEntityDef> entities, YmapFile? vanilla, List<LODLightEntry>? lodLights, List<DistantLODLightEntry>? distLodLights, YmapFile? firstMod)>(StringComparer.OrdinalIgnoreCase);
            var finalOcclusionYmaps = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            await Task.Run(() =>
            {
                foreach (var entry in ymapSelected)
                {
                    string name = YmapBaseName(entry.Name);
                    status($"Merging {name}...");

                    string? vPath = extractResult.GetPath(name, ".ymap");
                    YmapFile? vanilla = vPath != null ? YmapLoader.Load(vPath) : null;

                    var allDiffs        = new List<List<EntityDiff>>();
                    var allLodDiffs     = new List<List<LODLightDiff>>();
                    var allDistLodDiffs = new List<List<DistantLODLightDiff>>();
                    var allCustomYmaps  = new List<YmapFile>();
                    foreach (var path in entry.Paths)
                    {
                        if (YmapLoader.IsFxapProtected(path))
                        {
                            log($"  [{name}] {Path.GetFileName(path)} ({ResourceWriter.GetResourceName(path)}) is FXAP-protected, skipping");
                            continue;
                        }
                        var custom       = YmapLoader.Load(path);
                        var diffs        = YmapDiffer.Diff(custom, vanilla);
                        var lodDiffs     = YmapDiffer.DiffLODLights(custom, vanilla);
                        var distLodDiffs = YmapDiffer.DiffDistantLODLights(custom, vanilla);
                        allDiffs.Add(diffs);
                        allLodDiffs.Add(lodDiffs);
                        allDistLodDiffs.Add(distLodDiffs);
                        allCustomYmaps.Add(custom);
                        int lodA = lodDiffs.Count(d => d.Kind == Added);
                        int lodR = lodDiffs.Count(d => d.Kind == Removed);
                        int dlA  = distLodDiffs.Count(d => d.Kind == Added);
                        int dlR  = distLodDiffs.Count(d => d.Kind == Removed);
                        string lodSuffix  = (lodA + lodR) > 0 ? $"  lights:+{lodA}-{lodR}" : "";
                        string dlodSuffix = (dlA  + dlR)  > 0 ? $"  distlights:+{dlA}-{dlR}" : "";
                        log($"  {name} ({ResourceWriter.GetResourceName(path)}): +{diffs.Count(d => d.Kind == DiffKind.Added)} ~{diffs.Count(d => d.Kind == DiffKind.Modified)} -{diffs.Count(d => d.Kind == DiffKind.Removed)}{lodSuffix}{dlodSuffix}");
                    }

                    if (allDiffs.Count == 0) continue;

                    bool anyOcclusionChanged = allCustomYmaps.Any(c => YmapDiffer.OcclusionChanged(c, vanilla));

                    if (allDiffs.All(d => d.Count == 0) && allLodDiffs.All(d => d.Count == 0) && allDistLodDiffs.All(d => d.Count == 0))
                    {
                        if (anyOcclusionChanged || vanilla == null)
                        {
                            // No entity/light changes but occlusion data differs (or no vanilla baseline).
                            // Merge BoxOccluders and OccludeModels from all mods (union).
                            var bytes = YmapOcclusionMerger.Merge(name, allCustomYmaps, vanilla, log);
                            if (bytes != null)
                                finalOcclusionYmaps[name + ".ymap"] = bytes;
                        }
                        else
                        {
                            log($"  [{name}] no changes vs vanilla in any mod — skipping");
                        }
                        continue;
                    }

                    // Vertex-hub-style merge:
                    // 1. Vanilla entities form the baseline (all kept).
                    // 2. For each arch+XY (H3) key in mod ymaps:
                    //    - All mods match vanilla H4 exactly → nothing to add.
                    //    - Exactly ONE new H4 position:
                    //        • Vanilla entry exists at this H3 and the new Z is more than 50 m
                    //          below the vanilla display-Z → stale game-version data.  The mod was
                    //          built against an older GTA where entities were ~800 m underground;
                    //          a patch moved them up, so rvnx's old-game-Z entity no longer matches
                    //          new-game vanilla H4 and shows up as "new" in our system.  Suppress.
                    //        • Otherwise → add alongside vanilla.  Raw duplicate occurrences in a
                    //          single mod file (same H4 repeated) are preserved too.
                    //    - Multiple distinct new H4 positions → conflict, revert to vanilla.
                    var outputByH4 = new Dictionary<(uint, int, int, int), CEntityDef>();
                    var outputExtras = new List<CEntityDef>(); // float-precision duplicates
                    var vanillaH4 = new HashSet<(uint, int, int, int)>();
                    if (vanilla?.CEntityDefs != null)
                    {
                        foreach (var ve in vanilla.CEntityDefs)
                        {
                            var vc = ve;
                            var h4 = EntityComparer.ComputeHash4(ref vc);
                            outputByH4.TryAdd(h4, ve);
                            vanillaH4.Add(h4);
                        }
                    }

                    // Vanilla Z lookup for the stale-game-version direction check.
                    // Also build H3→H4 so we can remove vanilla entities that a mod deleted.
                    var vanillaZbyH3 = new Dictionary<(uint, int, int), float>();
                    var vanillaH3toH4 = new Dictionary<(uint, int, int), (uint, int, int, int)>();
                    if (vanilla?.CEntityDefs != null)
                        foreach (var ve in vanilla.CEntityDefs)
                        {
                            var vc = ve;
                            var h3v = EntityComparer.ComputeHash(ref vc);
                            vanillaZbyH3.TryAdd(h3v, vc.position.Z);
                            vanillaH3toH4.TryAdd(h3v, EntityComparer.ComputeHash4(ref vc));
                        }

                    // Collect mod entities grouped by H3, tracking the source mod index.
                    var modsByH3 = new Dictionary<(uint, int, int), List<(CEntityDef e, int modIdx)>>();
                    for (int mi = 0; mi < allCustomYmaps.Count; mi++)
                    {
                        if (allCustomYmaps[mi].CEntityDefs == null) continue;
                        foreach (var e in allCustomYmaps[mi].CEntityDefs)
                        {
                            var ec = e;
                            var h3 = EntityComparer.ComputeHash(ref ec);
                            if (!modsByH3.TryGetValue(h3, out var bucket))
                                modsByH3[h3] = bucket = new List<(CEntityDef, int)>();
                            bucket.Add((e, mi));
                        }
                    }

                    int conflictCount = 0;
                    foreach (var (h3, modEntries) in modsByH3)
                    {
                        int modCount = modEntries.Select(t => t.modIdx).Distinct().Count();

                        // Deduplicate by H4 (first-seen per H4 wins).
                        var distinctH4 = new Dictionary<(uint, int, int, int), CEntityDef>();
                        foreach (var (e, _) in modEntries)
                        {
                            var ec = e;
                            var h4 = EntityComparer.ComputeHash4(ref ec);
                            distinctH4.TryAdd(h4, e);
                        }

                        var newEntries = distinctH4.Where(kv => !vanillaH4.Contains(kv.Key)).ToList();

                        if (newEntries.Count == 0)
                        {
                            // All mod entities match vanilla exactly — nothing to add.
                        }
                        else if (newEntries.Count == 1)
                        {
                            bool add = true;
                            if (vanillaZbyH3.TryGetValue(h3, out float vZ))
                            {
                                float underground = vZ - newEntries[0].Value.position.Z;
                                if (underground > 50f)
                                {
                                    if (Math.Abs(underground - downDistance) <= 50f)
                                    {
                                        // Intentional underground deletion (matches the configured
                                        // down distance): remove vanilla entity from output so the
                                        // underground position takes its place instead of both
                                        // appearing side by side.
                                        if (vanillaH3toH4.TryGetValue(h3, out var vanH4))
                                            outputByH4.Remove(vanH4);
                                    }
                                    else
                                    {
                                        // Stale-game-version mismatch (~800 RPF offset): the mod was
                                        // built against an older GTA vanilla whose entities were
                                        // underground. Suppress this old-Z entity to avoid ghost
                                        // duplicates; keep the vanilla (patched) position.
                                        add = false;
                                    }
                                }
                            }
                            if (add)
                            {
                                var newH4 = newEntries[0].Key;
                                outputByH4.TryAdd(newH4, newEntries[0].Value);
                                // For uncontested single-mod additions vertex-hub keeps every raw
                                // occurrence in the mod file, even exact-position duplicates.
                                if (modCount == 1)
                                {
                                    var atNewH4 = modEntries.Where(t =>
                                    {
                                        var ec = t.e;
                                        return EntityComparer.ComputeHash4(ref ec) == newH4;
                                    });
                                    foreach (var (e, _) in atNewH4.Skip(1))
                                        outputExtras.Add(e);
                                }
                            }
                        }
                        else
                        {
                            // Multiple distinct new positions — conflict, revert to vanilla.
                            conflictCount++;
                        }
                    }
                    if (conflictCount > 0)
                        log($"  [{name}] {conflictCount} entity conflict(s), reverting to vanilla");

                    // Apply deletions: if any mod's diff marks an entity Removed, strip the
                    // vanilla copy from output. This covers both explicit deletes and moves
                    // (a move = Removed at old position + Added at new position).
                    int deletionCount = 0;
                    foreach (var modDiffs in allDiffs)
                        foreach (var diff in modDiffs)
                            if (diff.Kind == DiffKind.Removed)
                                if (vanillaH3toH4.TryGetValue(diff.EntityHash, out var h4toRemove))
                                    if (outputByH4.Remove(h4toRemove))
                                        deletionCount++;
                    if (deletionCount > 0)
                        log($"  [{name}] {deletionCount} vanilla entity deletion(s) applied");

                    var mergedEntities = outputByH4.Values.Concat(outputExtras).ToList();

                    // Merge LODLights: start from vanilla, apply each mod's diffs (last wins).
                    // If vanilla had 0 lights and a mod ships 0 lights, treat as explicit clear.
                    List<LODLightEntry>? mergedLodLights = null;
                    if (allLodDiffs.Any(d => d.Count > 0))
                    {
                        bool vanillaHadLights = (vanilla?.LODLights?.hash?.Length ?? 0) > 0;
                        var lodState = new Dictionary<uint, LODLightEntry?>();
                        if (vanilla?.LODLights?.hash != null)
                            for (int i = 0; i < vanilla.LODLights.hash.Length; i++)
                            {
                                var e = YmapDiffer.ExtractLODLightEntry(vanilla.LODLights, i);
                                lodState[e.Hash] = e;
                            }

                        for (int mi = 0; mi < allLodDiffs.Count; mi++)
                        {
                            if (!vanillaHadLights && allLodDiffs[mi].Count == 0)
                            {
                                log($"  [{name}] mod {mi + 1} ships empty LODLights — clearing {lodState.Count} accumulated light(s)");
                                lodState.Clear();
                            }
                            else
                            {
                                foreach (var d in allLodDiffs[mi])
                                {
                                    if (d.Kind == Removed) lodState[d.Hash] = null;
                                    else lodState[d.Hash] = d.Entry;
                                }
                            }
                        }

                        mergedLodLights = new List<LODLightEntry>();
                        foreach (var kv in lodState)
                            if (kv.Value != null) mergedLodLights.Add(kv.Value.Value);
                    }

                    // Merge DistantLODLights: same pattern, keyed by quantized position.
                    List<DistantLODLightEntry>? mergedDistLodLights = null;
                    if (allDistLodDiffs.Any(d => d.Count > 0))
                    {
                        bool vanillaHadDistLights = (vanilla?.DistantLODLights?.positions?.Length ?? 0) > 0;
                        var distState = new Dictionary<(int, int, int), DistantLODLightEntry?>();
                        if (vanilla?.DistantLODLights?.positions != null)
                        {
                            foreach (var kv in YmapDiffer.BuildDistantLODLightMap(vanilla.DistantLODLights))
                                distState[kv.Key] = kv.Value;
                        }

                        for (int mi = 0; mi < allDistLodDiffs.Count; mi++)
                        {
                            if (!vanillaHadDistLights && allDistLodDiffs[mi].Count == 0)
                            {
                                log($"  [{name}] mod {mi + 1} ships empty DistantLODLights — clearing {distState.Count} accumulated distant light(s)");
                                distState.Clear();
                            }
                            else
                            {
                                foreach (var d in allDistLodDiffs[mi])
                                {
                                    if (d.Kind == Removed) distState[d.Key] = null;
                                    else distState[d.Key] = d.Entry;
                                }
                            }
                        }

                        mergedDistLodLights = new List<DistantLODLightEntry>();
                        foreach (var kv in distState)
                            if (kv.Value != null) mergedDistLodLights.Add(kv.Value.Value);
                    }

                    finalYmaps[name] = (mergedEntities, vanilla, mergedLodLights, mergedDistLodLights, allCustomYmaps.FirstOrDefault());
                    log($"[ok] {name}: {mergedEntities.Count} entities");
                }
            });

            progress(55);

            var finalYbns = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            await Task.Run(() =>
            {
                foreach (var kv in allYbns.Where(kv => kv.Value.Count > 1))
                {
                    string name = kv.Key;
                    status($"Merging {name}.ybn...");
                    string? vPath = extractResult.GetPath(name, ".ybn");
                    try
                    {
                        var merged = YbnDiffer.MergeYbn(vPath, kv.Value, msg => log(msg));
                        if (merged != null)
                        {
                            finalYbns[name] = merged;
                            log($"[ok] {name}.ybn merged");
                        }
                        else
                        {
                            log($"  [{name}.ybn] merge returned null, skipped");
                        }
                    }
                    catch (Exception ex)
                    {
                        log($"  [{name}.ybn] merge failed: {ex.Message}");
                    }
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

                    try
                    {
                        var mergedBytes = YdrDiffer.MergeDrawable(vPath, kv.Value, msg => log(msg));
                        if (mergedBytes != null)
                        {
                            finalYdrs.Merged[name] = mergedBytes;
                            log($"[ok] {name}.ydr model-merge done");
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        log($"  [{name}.ydr] model merge failed ({ex.Message}), falling back to last-wins");
                    }

                    // fallback: last-wins whole-file copy
                    var diffsA = new List<YdrDiff> { YdrDiffer.Diff(kv.Value[0], vPath) };
                    var diffsB = kv.Value.Skip(1).Select(p => YdrDiffer.Diff(p, vPath)).ToList();
                    var fallback = YdrDiffer.Merge(diffsA, diffsB);
                    foreach (var kvw in fallback.Winners) finalYdrs.Winners[kvw.Key] = kvw.Value;
                    foreach (var c in fallback.Conflicts)
                    {
                        finalYdrs.Conflicts.Add(c);
                        log($"  [{name}.ydr] conflict — last mod wins");
                    }
                    log($"[ok] {name}.ydr resolved (last-wins fallback)");
                }
            });

            progress(85);
            status("Merging scenario/meta/heightmap files...");

            var finalYmts = new YmtMergeResult();
            var finalMetas = new MetaFileMergeResult();
            var finalHeightmap = new HeightmapMergeResult();

            await Task.Run(() =>
            {
                var allSpecial = ScanSpecialConflicts(modFolders,
                    new[] { "*.ymt", "*.meta", "water.xml", "heightmap.dat" });

                // Only process special files the user selected (or all if none were shown as options)
                var special = specialSelectedNames.Count > 0
                    ? allSpecial.Where(kv => specialSelectedNames.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value)
                    : allSpecial;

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

            if (finalOcclusionYmaps.Count > 0)
            {
                string streamDir = Path.Combine(outputDir, "snowy_merger", "stream");
                Directory.CreateDirectory(streamDir);
                foreach (var kvp in finalOcclusionYmaps)
                    File.WriteAllBytes(Path.Combine(streamDir, kvp.Key), kvp.Value);
            }

            progress(100);
        }

        private static Dictionary<string, List<string>> ScanSpecialConflicts(
            IReadOnlyList<string> modFolders, string[] patterns)
        {
            var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var modFolder in modFolders.Where(Directory.Exists))
                foreach (var pattern in patterns)
                    foreach (var file in Directory.GetFiles(modFolder, pattern, SearchOption.AllDirectories))
                    {
                        string key = Path.GetFileName(file);
                        if (!groups.TryGetValue(key, out var list))
                            groups[key] = list = new List<string>();
                        list.Add(file);
                    }
            return groups
                .Where(kv => kv.Value.Count > 1)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        }

        private static List<string> FindSiblings(IReadOnlyList<string> folders, List<string> baseNames, string ext)
        {
            var set = new HashSet<string>(baseNames, StringComparer.OrdinalIgnoreCase);
            return folders
                .Where(Directory.Exists)
                .SelectMany(folder => Directory.GetFiles(folder, "*" + ext, SearchOption.AllDirectories))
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
