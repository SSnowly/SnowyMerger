using CodeWalker.GameFiles;
using SharpDX;
using System;

namespace YmapMerger.Core
{
    public static class EntityComparer
    {
        public static uint ComputeHash(ref CEntityDef e)
        {
            // Cast via int first so negative coordinates preserve their bit pattern
            // instead of collapsing to 0 (C# float→uint is 0 for any negative value).
            uint xh = (uint)(int)(e.position.X * 100);
            uint yh = (uint)(int)(e.position.Y * 100);
            uint zh = (uint)(int)(e.position.Z * 100);
            return (e.archetypeName.Hash ^ xh ^ yh ^ zh) & 0xFFFFFFFF;
        }

        public static bool PositionsEqual(Vector3 a, Vector3 b, float epsilon = 0.05f)
        {
            return Vector3.Distance(a, b) <= epsilon;
        }

        public static bool RotationsEqual(Vector4 a, Vector4 b, float epsilon = 0.001f)
        {
            return Math.Abs(a.X - b.X) <= epsilon
                && Math.Abs(a.Y - b.Y) <= epsilon
                && Math.Abs(a.Z - b.Z) <= epsilon
                && Math.Abs(a.W - b.W) <= epsilon;
        }

        public static bool EntityEquals(ref CEntityDef a, ref CEntityDef b)
        {
            return a.archetypeName.Hash == b.archetypeName.Hash
                && PositionsEqual(a.position, b.position);
        }
    }
}
