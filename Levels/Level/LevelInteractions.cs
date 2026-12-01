using _3DLight.Interaction;
using Microsoft.Xna.Framework;

namespace _3DLight;

// Интерактивные объекты уровня (сейчас — двери) и проверка, не загорожены ли они геометрией.
internal sealed class LevelInteractions(LevelGeometry geometry)
{
    private readonly List<IInteractable> interactables = [];

    public IEnumerable<IInteractable> All => interactables;

    public void Add(IInteractable interactable) => interactables.Add(interactable);

    public void Reset(IEnumerable<IInteractable> replacement)
    {
        interactables.Clear();
        interactables.AddRange(replacement);
    }

    public void Clear() => interactables.Clear();

    // ignoredMeshes — меши самого объекта: дверь не должна загораживать сама себя.
    public bool IsVisible(Ray ray, float distance, IReadOnlySet<int> ignoredMeshes)
    {
        Vector3 end = ray.Position + ray.Direction * distance;
        Vector3 margin = new(0.01f);
        BoundingBox query = new(Vector3.Min(ray.Position, end) - margin, Vector3.Max(ray.Position, end) + margin);
        foreach (TriangleCollider triangle in geometry.GetCandidates(query))
        {
            if (triangle.SupportPlatform is { } platform && ignoredMeshes.Contains(platform.Id))
                continue;
            if (RayHit(ray, triangle) is { } hit && hit < distance - 0.02f)
                return false;
        }
        return true;
    }

    // Möller–Trumbore: расстояние вдоль луча до треугольника или null.
    private static float? RayHit(Ray ray, TriangleCollider triangle)
    {
        Vector3 edge1 = triangle.B - triangle.A;
        Vector3 edge2 = triangle.C - triangle.A;
        Vector3 cross = Vector3.Cross(ray.Direction, edge2);
        float determinant = Vector3.Dot(edge1, cross);
        if (MathF.Abs(determinant) < 0.000001f)
            return null;
        float inverse = 1f / determinant;
        Vector3 offset = ray.Position - triangle.A;
        float u = Vector3.Dot(offset, cross) * inverse;
        Vector3 q = Vector3.Cross(offset, edge1);
        float v = Vector3.Dot(ray.Direction, q) * inverse;
        if (u < 0f || v < 0f || u + v > 1f)
            return null;
        float distance = Vector3.Dot(edge2, q) * inverse;
        return distance >= 0f ? distance : null;
    }
}