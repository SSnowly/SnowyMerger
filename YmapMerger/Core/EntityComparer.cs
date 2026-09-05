using CodeWalker.GameFiles;
using SharpDX;
using System;

namespace YmapMerger.Core
{
    public static class EntityComparer
    {
        public static (uint Arch, int Qx, int Qy) ComputeHash(ref CEntityDef e)
        {
            return (
                e.archetypeName.Hash,
                (int)(e.position.X * 100),
                (int)(e.position.Y * 100)
            );
        }

        public static (uint Arch, int Qx, int Qy, int Qz) ComputeHash4(ref CEntityDef e)
        {
            return (
                e.archetypeName.Hash,
                (int)(e.position.X * 100),
                (int)(e.position.Y * 100),
                (int)(e.position.Z * 100)
            );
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
