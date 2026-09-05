using CodeWalker.GameFiles;
using SharpDX;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using YmapMerger.Core;
using YmapMerger.Models;

namespace YmapMerger.Core
{
    public static class ResourceWriter
    {
        public static void WriteResource(
            string outputDir,
            Dictionary<string, (List<CEntityDef> entities, YmapFile? vanilla, List<LODLightEntry>? lodLights, List<DistantLODLightEntry>? distLodLights, YmapFile? firstMod)> mergedYmaps,
            Dictionary<string, byte[]> mergedYbns,
            YdrMergeResult mergedYdrs,
            YmtMergeResult mergedYmts = null,
            MetaFileMergeResult mergedMetas = null,
            HeightmapMergeResult mergedHeightmap = null)
        {
            string resourceDir = Path.Combine(outputDir, "snowy_merger");
            string streamDir = Path.Combine(resourceDir, "stream");
            Directory.CreateDirectory(streamDir);

            foreach (var kvp in mergedYmaps)
            {
                byte[] ymapBytes = BuildYmap(kvp.Value.entities, kvp.Value.vanilla, kvp.Value.lodLights, kvp.Value.distLodLights, kvp.Key, kvp.Value.firstMod);
                File.WriteAllBytes(Path.Combine(streamDir, kvp.Key + ".ymap"), ymapBytes);
            }

            foreach (var kvp in mergedYbns)
                File.WriteAllBytes(Path.Combine(streamDir, kvp.Key + ".ybn"), kvp.Value);

            foreach (var kvp in mergedYdrs.Merged)
                File.WriteAllBytes(Path.Combine(streamDir, kvp.Key + ".ydr"), kvp.Value);

            foreach (var kvp in mergedYdrs.Winners)
            {
                if (!mergedYdrs.Merged.ContainsKey(kvp.Key))
                    File.Copy(kvp.Value, Path.Combine(streamDir, kvp.Key + ".ydr"), overwrite: true);
            }

            if (mergedYmts != null)
            {
                foreach (var kvp in mergedYmts.Merged)
                    File.WriteAllBytes(Path.Combine(streamDir, kvp.Key + ".ymt"), kvp.Value);
            }

            var dataFiles = new List<(string type, string path)>();

            if (mergedMetas != null)
            {
                foreach (var kvp in mergedMetas.Merged)
                {
                    File.WriteAllText(Path.Combine(resourceDir, kvp.Key), kvp.Value, Encoding.UTF8);
                    dataFiles.Add((GetDataFileType(kvp.Key), kvp.Key));
                }
            }

            if (mergedHeightmap?.MergedData != null)
            {
                File.WriteAllBytes(Path.Combine(resourceDir, "heightmap.dat"), mergedHeightmap.MergedData);
                dataFiles.Add(("HEIGHTMAP", "heightmap.dat"));
            }

            WriteFxManifest(resourceDir, dataFiles);
        }

        private static string GetDataFileType(string fileName)
        {
            string name = Path.GetFileName(fileName).ToLowerInvariant();
            if (name == "heightmap.dat") return "HEIGHTMAP";
            if (name == "water.xml") return "WATER_TUNE_FILE";
            if (name == "gta5.meta") return "GTA_CONTENT_DATA_FILE";
            return "EXTRA_CONTENT_FILE";
        }

        private static byte[] BuildYmap(List<CEntityDef> entities, YmapFile? vanilla, List<LODLightEntry>? lodLights, List<DistantLODLightEntry>? distLodLights, string name = "merged", YmapFile? firstMod = null)
        {
            // Build key → merged index so we can remap parentIndex.
            var mergedIndex = new Dictionary<(uint, int, int), int>();
            for (int i = 0; i < entities.Count; i++)
            {
                var ec = entities[i];
                var h = EntityComparer.ComputeHash(ref ec);
                if (!mergedIndex.ContainsKey(h)) mergedIndex[h] = i;
            }

            // From vanilla, build child-key → parent-key so we can restore LOD links.
            var parentOf = new Dictionary<(uint, int, int), (uint, int, int)>();
            if (vanilla?.CEntityDefs != null)
            {
                var vd = vanilla.CEntityDefs;
                var vhash = new (uint, int, int)[vd.Length];
                for (int i = 0; i < vd.Length; i++) { var vc = vd[i]; vhash[i] = EntityComparer.ComputeHash(ref vc); }
                for (int i = 0; i < vd.Length; i++)
                {
                    int p = vd[i].parentIndex;
                    if (p >= 0 && p < vd.Length && !parentOf.ContainsKey(vhash[i]))
                        parentOf[vhash[i]] = vhash[p];
                }
            }

            var ymap = new YmapFile();
            ymap.Name = name + ".ymap";
            var allEntities = new List<YmapEntityDef>(entities.Count);
            for (int i = 0; i < entities.Count; i++)
            {
                var def = entities[i];
                var defCopy = def;
                var h = EntityComparer.ComputeHash(ref defCopy);

                if (parentOf.TryGetValue(h, out var ph) && mergedIndex.TryGetValue(ph, out int newP))
                    def.parentIndex = newP;
                else
                    def.parentIndex = -1;

                allEntities.Add(new YmapEntityDef(ymap, i, ref def));
            }

            ymap.AllEntities = allEntities.ToArray();
            ymap.RootEntities = allEntities.Where(e => e._CEntityDef.parentIndex < 0).ToArray();
            // Entity extents: always compute from the actual merged entity set.
            // Streaming extents: copy from the first mod (vertex-hub behaviour) or fall back to vanilla.
            var cmap = allEntities.Count > 0 ? ComputeMapData(allEntities) : new CMapData();
            var streamSrc = firstMod ?? vanilla;
            if (streamSrc != null)
            {
                cmap.streamingExtentsMin = streamSrc.CMapData.streamingExtentsMin;
                cmap.streamingExtentsMax = streamSrc.CMapData.streamingExtentsMax;
            }
            if (vanilla != null)
            {
                cmap.flags        = vanilla.CMapData.flags;
                cmap.contentFlags = vanilla.CMapData.contentFlags;
                cmap.parent       = vanilla.CMapData.parent;
            }
            ymap.CMapData = cmap;

            // Apply merged LODLights
            if (lodLights != null && lodLights.Count > 0)
            {
                var ll = new YmapLODLights();
                ll.Ymap = ymap;
                ll.LodLights = lodLights.Select(e =>
                {
                    var l = new YmapLODLight();
                    l.Direction = new Vector3(e.Direction.x, e.Direction.y, e.Direction.z);
                    l.Falloff = e.Falloff;
                    l.FalloffExponent = e.FalloffExponent;
                    l.TimeAndStateFlags = e.TimeAndStateFlags;
                    l.Hash = e.Hash;
                    l.ConeInnerAngle = e.ConeInnerAngle;
                    l.ConeOuterAngleOrCapExt = e.ConeOuterAngleOrCapExt;
                    l.CoronaIntensity = e.CoronaIntensity;
                    return l;
                }).ToArray();
                ymap.LODLights = ll;
            }
            else if (lodLights == null && vanilla?.LODLights != null)
            {
                ymap.LODLights = vanilla.LODLights;
            }
            // empty list → LODLights stays null → 0 lights in output

            // Apply merged DistantLODLights
            if (distLodLights != null && distLodLights.Count > 0)
            {
                var dll = new YmapDistantLODLights();
                if (vanilla?.DistantLODLights != null)
                    dll.CDistantLODLight = vanilla.DistantLODLights.CDistantLODLight;
                dll.positions = distLodLights.Select(e => e.Position).ToArray();
                dll.colours   = distLodLights.Select(e => e.Colour).ToArray();
                ymap.DistantLODLights = dll;
            }
            else if (distLodLights == null && vanilla?.DistantLODLights != null)
            {
                ymap.DistantLODLights = vanilla.DistantLODLights;
            }
            // empty list → DistantLODLights stays null → 0 distant lights in output

            return ymap.Save();
        }

        private static CMapData ComputeMapData(List<YmapEntityDef> entities)
        {
            if (entities.Count == 0) return new CMapData();

            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            foreach (var e in entities)
            {
                var p = e.Position;
                if (p.X < min.X) min.X = p.X;
                if (p.Y < min.Y) min.Y = p.Y;
                if (p.Z < min.Z) min.Z = p.Z;
                if (p.X > max.X) max.X = p.X;
                if (p.Y > max.Y) max.Y = p.Y;
                if (p.Z > max.Z) max.Z = p.Z;
            }

            const float buf = 10f;
            return new CMapData
            {
                entitiesExtentsMin = min,
                entitiesExtentsMax = max,
                streamingExtentsMin = new Vector3(min.X - buf, min.Y - buf, min.Z - buf),
                streamingExtentsMax = new Vector3(max.X + buf, max.Y + buf, max.Z + buf),
            };
        }

        private static void WriteFxManifest(string resourceDir, List<(string type, string path)> dataFiles = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("fx_version 'cerulean'");
            sb.AppendLine("game 'gta5'");
            sb.AppendLine();
            sb.AppendLine("this_is_a_map 'yes'");

            if (dataFiles != null && dataFiles.Count > 0)
            {
                sb.AppendLine();
                foreach (var (type, path) in dataFiles)
                    sb.AppendLine($"data_file '{type}' '{path}'");
            }

            sb.AppendLine();
            sb.AppendLine("client_scripts {");
            sb.AppendLine("    'client.js'");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("server_scripts {");
            sb.AppendLine("    'server.js'");
            sb.AppendLine("}");

            string manifest = sb.ToString();
            File.WriteAllText(Path.Combine(resourceDir, "fxmanifest.lua"), manifest);

            string serverJs =
@"const fs = require('fs');
const path = require('path');

const resourceName = GetCurrentResourceName();
const resourcePath = GetResourcePath(resourceName);
const resourceStreamPath = path.join(resourcePath, 'stream');

const walk = (dir) => fs.readdirSync(dir, { withFileTypes: true }).flatMap(
    (file) => file.isDirectory() ? walk(path.join(dir, file.name)) : path.join(dir, file.name)
);

const resources = [];
for (const streamFile of walk(resourceStreamPath)) {
    const relativePath = path.relative(resourcePath, streamFile);
    const baseName = path.basename(streamFile);
    const cacheString = RegisterResourceAsset(resourceName, relativePath);
    resources.push({ fileName: baseName, cacheString });
}

onNet(`${resourceName}:requestFiles`, () => {
    emitNet(`${resourceName}:receiveFiles`, source, JSON.stringify(resources));
});
";
            File.WriteAllText(Path.Combine(resourceDir, "server.js"), serverJs);

            string clientJs =
@"const resourceName = GetCurrentResourceName();

emitNet(`${resourceName}:requestFiles`);

onNet(`${resourceName}:receiveFiles`, (resourcesDto) => {
    const resources = JSON.parse(resourcesDto);
    for (const { fileName, cacheString } of resources) {
        RegisterStreamingFileFromCache(resourceName, fileName, cacheString);
    }
});
";
            File.WriteAllText(Path.Combine(resourceDir, "client.js"), clientJs);
        }

        // Walk up the path to find the folder directly above 'stream/'
        public static string GetResourceName(string filePath)
        {
            var dir = Path.GetDirectoryName(filePath);
            while (dir != null)
            {
                if (Path.GetFileName(dir).Equals("stream", System.StringComparison.OrdinalIgnoreCase))
                    return Path.GetFileName(Path.GetDirectoryName(dir)) ?? "";
                dir = Path.GetDirectoryName(dir);
            }
            return Path.GetFileName(Path.GetDirectoryName(filePath)) ?? "";
        }
    }
}
