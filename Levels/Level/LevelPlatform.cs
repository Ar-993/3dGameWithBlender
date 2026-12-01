using Microsoft.Xna.Framework;

namespace _3DLight;

// Один меш уровня как опора: идентификатор, имя узла и мировые границы.
public sealed record LevelPlatform(int Id, string Name, BoundingBox Bounds)
{
    public float SurfaceY => Bounds.Max.Y;

    public bool ContainsHorizontal(Vector3 position, float margin = 0f) =>
        position.X >= Bounds.Min.X + margin && position.X <= Bounds.Max.X - margin &&
        position.Z >= Bounds.Min.Z + margin && position.Z <= Bounds.Max.Z - margin;
}
