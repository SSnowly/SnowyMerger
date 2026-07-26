using CodeWalker.GameFiles;
using SharpDX;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YmapMerger.Models;

namespace YmapMerger.Core
{
    public static class ResourceWriter
    {
        public static void WriteResource(
            string outputDir,
            Dictionary<string, List<CEntityDef>> mergedYmaps,
            Dictionary<string, YbnMergeResult> mergedYbns,
            YdrMergeResult mergedYdrs)
        {
            string resourceDir = Path.Combine(outputDir, "snowy_merger");
            string streamDir = Path.Combine(resourceDir, "stream");
            Directory.CreateDirectory(streamDir);

            // Write one ymap per conflict, keeping original filename
            foreach (var kvp in mergedYmaps)
            {
                byte[] ymapBytes = BuildYmap(kvp.Value, kvp.Key);
                File.WriteAllBytes(Path.Combine(streamDir, kvp.Key + ".ymap"), ymapBytes);
            }

            foreach (var kvp in mergedYbns)
            {
                byte[] ybnBytes = BuildYbn(kvp.Value);
                File.WriteAllBytes(Path.Combine(streamDir, kvp.Key + ".ybn"), ybnBytes);
            }

            foreach (var kvp in mergedYdrs.Winners)
            {
                File.Copy(kvp.Value, Path.Combine(streamDir, kvp.Key + ".ydr"), overwrite: true);
            }

            WriteFxManifest(resourceDir);
        }

        private static byte[] BuildYmap(List<CEntityDef> entities, string name = "merged")
        {
            var ymap = new YmapFile();
            ymap.Name = name + ".ymap";
            var allEntities = new List<YmapEntityDef>(entities.Count);
            for (int i = 0; i < entities.Count; i++)
            {
                var def = entities[i];
                // Parent indices reference positions within the original ymap's entity list.
                // After merging across multiple ymaps those indices are meaningless, so clear
                // them so the game doesn't follow stale links.
                def.parentIndex = -1;
                allEntities.Add(new YmapEntityDef(ymap, i, ref def));
            }
            ymap.AllEntities = allEntities.ToArray();
            ymap.RootEntities = allEntities.ToArray(); // safe: all parentIndex == -1
            ymap.CMapData = ComputeMapData(allEntities);
            return ymap.Save();
        }

        private static byte[] BuildYbn(YbnMergeResult merged)
        {
            var ybn = new YbnFile();
            var composite = new BoundComposite();
            composite.Children = new ResourcePointerArray64<Bounds>();
            composite.Children.data_items = merged.Children.ToArray();
            composite.UpdateChildrenBounds();
            composite.BuildBVH();
            ybn.Bounds = composite;
            return ybn.Save();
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

        private static void WriteFxManifest(string resourceDir)
        {
            string manifest =
@"fx_version 'cerulean'
game 'gta5'

this_is_a_map 'yes'

client_scripts {
    'client.js'
}

server_scripts {
    'server.js'
}
";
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
