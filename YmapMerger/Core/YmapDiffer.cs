using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using SharpDX;
using YmapMerger.Models;

namespace YmapMerger.Core
{
    public static class YmapDiffer
    {
        public static List<EntityDiff> Diff(YmapFile custom, YmapFile? vanilla)
        {
            var result = new List<EntityDiff>();

            if (custom.CEntityDefs == null) return result;

            var vanillaLookup = new Dictionary<(uint, int, int), CEntityDef>();
            if (vanilla?.CEntityDefs != null)
            {
                foreach (var ve in vanilla.CEntityDefs)
                {
                    var veCopy = ve;
                    var h = EntityComparer.ComputeHash(ref veCopy);
                    vanillaLookup[h] = ve;
                }
            }

            foreach (var ce in custom.CEntityDefs)
            {
                var ceCopy = ce;
                var h = EntityComparer.ComputeHash(ref ceCopy);

                if (vanillaLookup.TryGetValue(h, out var ve))
                {
                    var veCopy = ve;
                    if (!EntityComparer.PositionsEqual(ce.position, veCopy.position)
                        || !EntityComparer.RotationsEqual(ce.rotation, veCopy.rotation)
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
                var customHashes = new HashSet<(uint, int, int)>();
                foreach (var ce in custom.CEntityDefs)
                {
                    var ceCopy = ce;
                    customHashes.Add(EntityComparer.ComputeHash(ref ceCopy));
                }

                foreach (var ve in vanilla.CEntityDefs)
                {
                    var veCopy = ve;
                    var h = EntityComparer.ComputeHash(ref veCopy);
                    if (!customHashes.Contains(h))
                        result.Add(new EntityDiff(DiffKind.Removed, ve, h));
                }
            }

            return result;
        }
        // LODLights (SOA keyed by hash)


        public static List<LODLightDiff> DiffLODLights(YmapFile custom, YmapFile? vanilla)
        {
            var result = new List<LODLightDiff>();
            var vanillaMap = BuildLODLightMap(vanilla?.LODLights);

            if (custom.LODLights?.hash != null && custom.LODLights.hash.Length > 0)
            {
                var seen = new HashSet<uint>();
                for (int i = 0; i < custom.LODLights.hash.Length; i++)
                {
                    uint h = custom.LODLights.hash[i];
                    seen.Add(h);
                    var e = ExtractLODLightEntry(custom.LODLights, i);
                    if (vanillaMap.TryGetValue(h, out var ve))
                    {
                        if (!LODLightEntryEqual(e, ve))
                            result.Add(new LODLightDiff(LODLightDiffKind.Modified, h, e));
                    }
                    else
                    {
                        result.Add(new LODLightDiff(LODLightDiffKind.Added, h, e));
                    }
                }
                foreach (var kv in vanillaMap)
                    if (!seen.Contains(kv.Key))
                        result.Add(new LODLightDiff(LODLightDiffKind.Removed, kv.Key, kv.Value));
            }
            else
            {
                // custom has no LODLights — every vanilla light is removed
                foreach (var kv in vanillaMap)
                    result.Add(new LODLightDiff(LODLightDiffKind.Removed, kv.Key, kv.Value));
            }

            return result;
        }

        public static Dictionary<uint, LODLightEntry> BuildLODLightMap(YmapLODLights? lights)
        {
            var map = new Dictionary<uint, LODLightEntry>();
            if (lights?.hash == null) return map;
            for (int i = 0; i < lights.hash.Length; i++)
                map[lights.hash[i]] = ExtractLODLightEntry(lights, i);
            return map;
        }

        public static LODLightEntry ExtractLODLightEntry(YmapLODLights lights, int i)
        {
            int n = lights.hash?.Length ?? 0;
            return new LODLightEntry
            {
                Hash                 = i < n ? lights.hash[i] : 0,
                Direction            = lights.direction != null && i < lights.direction.Length ? lights.direction[i] : default,
                Falloff              = lights.falloff != null && i < lights.falloff.Length ? lights.falloff[i] : 0,
                FalloffExponent      = lights.falloffExponent != null && i < lights.falloffExponent.Length ? lights.falloffExponent[i] : 0,
                TimeAndStateFlags    = lights.timeAndStateFlags != null && i < lights.timeAndStateFlags.Length ? lights.timeAndStateFlags[i] : 0,
                ConeInnerAngle       = lights.coneInnerAngle != null && i < lights.coneInnerAngle.Length ? lights.coneInnerAngle[i] : (byte)0,
                ConeOuterAngleOrCapExt = lights.coneOuterAngleOrCapExt != null && i < lights.coneOuterAngleOrCapExt.Length ? lights.coneOuterAngleOrCapExt[i] : (byte)0,
                CoronaIntensity      = lights.coronaIntensity != null && i < lights.coronaIntensity.Length ? lights.coronaIntensity[i] : (byte)0,
            };
        }

        private static bool LODLightEntryEqual(LODLightEntry a, LODLightEntry b)
        {
            return a.Direction.x == b.Direction.x
                && a.Direction.y == b.Direction.y
                && a.Direction.z == b.Direction.z
                && a.Falloff == b.Falloff
                && a.FalloffExponent == b.FalloffExponent
                && a.TimeAndStateFlags == b.TimeAndStateFlags
                && a.ConeInnerAngle == b.ConeInnerAngle
                && a.ConeOuterAngleOrCapExt == b.ConeOuterAngleOrCapExt
                && a.CoronaIntensity == b.CoronaIntensity;
        }

        // DistantLODLights (SOA keyed by quantized position, not hash)

        public static List<DistantLODLightDiff> DiffDistantLODLights(YmapFile custom, YmapFile? vanilla)
        {
            var result = new List<DistantLODLightDiff>();
            var vanillaMap = BuildDistantLODLightMap(vanilla?.DistantLODLights);

            var customPositions = custom.DistantLODLights?.positions;
            var customColours   = custom.DistantLODLights?.colours;

            if (customPositions != null && customPositions.Length > 0)
            {
                var seen = new HashSet<(int, int, int)>();
                for (int i = 0; i < customPositions.Length; i++)
                {
                    var key = DistantKey(customPositions[i]);
                    seen.Add(key);
                    uint col = (customColours != null && i < customColours.Length) ? customColours[i] : 0;
                    var e = new DistantLODLightEntry { Position = customPositions[i], Colour = col };
                    if (vanillaMap.TryGetValue(key, out var ve))
                    {
                        if (ve.Colour != col)
                            result.Add(new DistantLODLightDiff(LODLightDiffKind.Modified, key, e));
                    }
                    else
                    {
                        result.Add(new DistantLODLightDiff(LODLightDiffKind.Added, key, e));
                    }
                }
                foreach (var kv in vanillaMap)
                    if (!seen.Contains(kv.Key))
                        result.Add(new DistantLODLightDiff(LODLightDiffKind.Removed, kv.Key, kv.Value));
            }
            else
            {
                // custom has no positions — every vanilla distant light is removed
                foreach (var kv in vanillaMap)
                    result.Add(new DistantLODLightDiff(LODLightDiffKind.Removed, kv.Key, kv.Value));
            }

            return result;
        }

        public static Dictionary<(int, int, int), DistantLODLightEntry> BuildDistantLODLightMap(YmapDistantLODLights? lights)
        {
            var map = new Dictionary<(int, int, int), DistantLODLightEntry>();
            if (lights?.positions == null) return map;
            for (int i = 0; i < lights.positions.Length; i++)
            {
                var key = DistantKey(lights.positions[i]);
                uint col = (lights.colours != null && i < lights.colours.Length) ? lights.colours[i] : 0;
                map[key] = new DistantLODLightEntry { Position = lights.positions[i], Colour = col };
            }
            return map;
        }

        private static (int, int, int) DistantKey(MetaVECTOR3 p) =>
            ((int)(p.x * 100), (int)(p.y * 100), (int)(p.z * 100));

        public static bool OcclusionChanged(YmapFile custom, YmapFile? vanilla)
        {
            return BoxOccludersChanged(custom.CBoxOccluders, vanilla?.CBoxOccluders)
                || OccludeModelsChanged(custom.OccludeModels, vanilla?.OccludeModels);
        }

        private static bool BoxOccludersChanged(BoxOccluder[]? a, BoxOccluder[]? b)
        {
            var setA = BoxSet(a);
            var setB = BoxSet(b);
            return !setA.SetEquals(setB);
        }

        private static HashSet<(short, short, short, short, short, short, short, short)> BoxSet(BoxOccluder[]? boxes)
        {
            var set = new HashSet<(short, short, short, short, short, short, short, short)>();
            if (boxes == null) return set;
            foreach (var b in boxes)
                set.Add((b.iCenterX, b.iCenterY, b.iCenterZ, b.iCosZ, b.iLength, b.iWidth, b.iHeight, b.iSinZ));
            return set;
        }

        private static bool OccludeModelsChanged(YmapOccludeModel[]? a, YmapOccludeModel[]? b)
        {
            var setA = ModelSet(a);
            var setB = ModelSet(b);
            return !setA.SetEquals(setB);
        }

        private static HashSet<string> ModelSet(YmapOccludeModel[]? models)
        {
            var set = new HashSet<string>();
            if (models == null) return set;
            foreach (var m in models)
                set.Add(m.Data != null ? Convert.ToHexString(m.Data) : string.Empty);
            return set;
        }
    }
}

