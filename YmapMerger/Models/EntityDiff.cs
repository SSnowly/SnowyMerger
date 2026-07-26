using CodeWalker.GameFiles;

namespace YmapMerger.Models
{
    public enum DiffKind { Added, Removed, Modified }

    public class EntityDiff
    {
        public DiffKind Kind { get; }
        public CEntityDef Entity { get; }
        public CEntityDef? VanillaEntity { get; }
        public uint EntityHash { get; }

        public EntityDiff(DiffKind kind, CEntityDef entity, uint hash, CEntityDef? vanilla = null)
        {
            Kind = kind;
            Entity = entity;
            EntityHash = hash;
            VanillaEntity = vanilla;
        }
    }
}
