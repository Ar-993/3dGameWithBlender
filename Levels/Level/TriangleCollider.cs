using Microsoft.Xna.Framework;

public readonly record struct TriangleCollider(
            string Name,
            Vector3 A,
            Vector3 B,
            Vector3 C,
            Vector3 Normal,
            BoundingBox Bounds)
{
    public LevelPlatform? SupportPlatform { get; init; }
}