using _3DLight.Items;
using _3DLight.Npcs;
using Microsoft.Xna.Framework;

namespace _3DLight.Gameplay
{
    internal readonly record struct WeaponHit(Vector3 Position, bool HitTarget, NpcController? Npc = null);

    internal static class WeaponRaycast
    {
        public static WeaponHit Cast(Level level, Vector3 origin, Vector3 direction,
    float range, BoundingBox? skeletonBounds, IReadOnlyList<NpcController>? npcs = null)
        {
            if (direction.LengthSquared() <= 0.00000001f || range <= 0f)
                return new(origin, false);
            direction.Normalize();
            float distance = range;
            bool targetHit = false;
            if (level.ItemWorld.SweepSphere(ItemMath.ToLibrary(origin),
                    ItemMath.ToLibrary(direction * range), 0.005f, ItemMath.ToLibrary(direction), out var wall))
                distance = range * wall.Fraction;
            Ray ray = new(origin, direction);
            if (skeletonBounds is { } bounds && ray.Intersects(bounds) is { } targetDistance &&
                targetDistance < distance)
            {
                distance = targetDistance;
                targetHit = true;
            }
            NpcController? hitNpc = null;
            if (npcs is not null)
            {
                foreach (NpcController npc in npcs)
                {
                    if (npc.Health is not > 0 || ray.Intersects(npc.Capsule.Bounds) is not { } npcDistance ||
                        npcDistance >= distance)
                        continue;

                    distance = npcDistance;
                    hitNpc = npc;
                }
            }

            return new(origin + direction * distance, targetHit || hitNpc is not null, hitNpc);
        }
    }
}
