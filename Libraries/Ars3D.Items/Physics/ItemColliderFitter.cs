using System.Numerics;

namespace Ars3D.Items.Physics;

internal static class ItemColliderFitter
{
    public static ItemCollider Fit(Vector3 center, Vector3 halfExtents)
    {
        (Vector3 Direction, float Extent)[] axes =
        [
            (Vector3.UnitX, halfExtents.X),
            (Vector3.UnitY, halfExtents.Y),
            (Vector3.UnitZ, halfExtents.Z)
        ];
        Array.Sort(axes, (first, second) => second.Extent.CompareTo(first.Extent));
        var length = axes[0];
        var width = axes[1];
        float thickness = axes[2].Extent;

        // Одной капсулы достаточно, когда поперечные размеры близки.
        if (width.Extent <= thickness * 1.25f)
        {
            Vector3 offset = length.Direction * (length.Extent - thickness);
            return new ItemCollider([CreateCapsule(center, offset, thickness)]);
        }

        // Две соседние капсулы перекрываются и вместе покрывают ширину модели.
        float radius = MathF.Max(thickness, width.Extent * 0.5f);
        Vector3 endOffset = length.Direction * (length.Extent - radius);
        Vector3 sideOffset = width.Direction * (width.Extent - radius);
        return new ItemCollider(
        [
            CreateCapsule(center - sideOffset, endOffset, radius),
            CreateCapsule(center + sideOffset, endOffset, radius)
        ]);
    }

    private static ColliderCapsule CreateCapsule(Vector3 center, Vector3 endOffset, float radius) =>
        new(center - endOffset, center + endOffset, radius);
}