using _3DLight.Collision;
using Ars3D.ModelFormat;
using Ars3D.Rendering;
using Microsoft.Xna.Framework;
using NumericsVector2 = System.Numerics.Vector2;
using NumericsVector3 = System.Numerics.Vector3;

namespace _3DLight;

// Строит меш декали: находит внешнюю плоскость стены и обрезает её треугольники
// прямоугольником декали. Без графики — поэтому вызывается и из тестов.
internal static class DecalFitter
{
    private const float PlaneTolerance = 0.025f;
    private const float SurfaceOffset = 0.003f;

    // Треугольники указанных узлов в исходной позе уровня, сгруппированные по имени узла.
    // Двери здесь не исключаются: декаль можно повесить и на створку.
    public static ILookup<string, TriangleCollider> CollectWallTriangles(
        ModelData data, ModelHierarchy hierarchy, IEnumerable<string> wallNames)
    {
        var nodes = wallNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var meshIds = Enumerable.Range(0, data.Meshes.Count)
            .Where(index => nodes.Contains(data.Nodes[data.Meshes[index].Node].Name)).ToHashSet();
        return LevelGeometryBuilder.BuildTriangleColliders(data, hierarchy.BindPoseGlobalTransforms, meshIds)
            .ToLookup(triangle => triangle.Name, StringComparer.OrdinalIgnoreCase);
    }

    public static MeshData? Fit(IEnumerable<TriangleCollider> triangles, Vector3 normal,
        Vector2 position, Vector2 size, string name, float opacity)
    {
        WallPlane? wall = FindWall(triangles, normal);
        if (wall is null)
            return null;

        WallFrame frame = GetFrame(wall, normal, position);
        var vertices = new List<VertexData>();
        var indices = new List<int>();
        foreach (TriangleCollider triangle in wall.Triangles)
        {
            List<Vector3> polygon = ClipTriangle(triangle, frame, size * 0.5f);
            AppendPolygon(polygon, frame, size, vertices, indices);
        }

        return indices.Count == 0 ? null : new MeshData
        {
            Name = name,
            Vertices = vertices.ToArray(),
            Indices = indices.ToArray(),
            MaterialOpacity = opacity
        };
    }

    private static WallPlane? FindWall(IEnumerable<TriangleCollider> triangles, Vector3 normal)
    {
        var faces = triangles
            .Where(triangle => MathF.Abs(Vector3.Dot(triangle.Normal, normal)) >= 0.95f)
            .Select(triangle => (
                Triangle: triangle,
                Depth: Vector3.Dot((triangle.A + triangle.B + triangle.C) / 3f, normal)))
            .OrderBy(face => face.Depth);

        // Треугольники почти на одной глубине образуют одну плоскость стены.
        var planes = new List<WallPlane>();
        foreach (var face in faces)
        {
            if (planes.Count == 0 || face.Depth - planes[^1].Depth > PlaneTolerance)
                planes.Add(new WallPlane(face.Depth));
            planes[^1].Add(face.Triangle);
        }

        if (planes.Count == 0)
            return null;

        // Сторона задаёт внешнюю половину узла. Площадь отличает стену от наличников и карниза.
        float middle = (planes[0].Depth + planes[^1].Depth) * 0.5f;
        return planes.Where(plane => plane.Depth >= middle)
            .OrderByDescending(plane => plane.Area)
            .ThenByDescending(plane => plane.Depth)
            .First();
    }

    private static WallFrame GetFrame(WallPlane wall, Vector3 normal, Vector2 position)
    {
        Vector3 right = Vector3.Cross(Vector3.Up, normal);
        float left = float.PositiveInfinity;
        float bottom = float.PositiveInfinity;
        foreach (TriangleCollider triangle in wall.Triangles)
        {
            left = MathF.Min(left, MathF.Min(Vector3.Dot(triangle.A, right),
                MathF.Min(Vector3.Dot(triangle.B, right), Vector3.Dot(triangle.C, right))));
            bottom = MathF.Min(bottom, triangle.Bounds.Min.Y);
        }

        Vector3 center = normal * wall.Depth +
            right * (left + position.X) + Vector3.Up * (bottom + position.Y);
        return new WallFrame(center, normal, right);
    }

    private static List<Vector3> ClipTriangle(TriangleCollider triangle, WallFrame frame, Vector2 half)
    {
        List<Vector3> polygon = [frame.ToLocal(triangle.A), frame.ToLocal(triangle.B), frame.ToLocal(triangle.C)];
        polygon = Clip(polygon, Vector3.Right, half.X);
        polygon = Clip(polygon, Vector3.Left, half.X);
        polygon = Clip(polygon, Vector3.Up, half.Y);
        return Clip(polygon, Vector3.Down, half.Y);
    }

    private static List<Vector3> Clip(List<Vector3> polygon, Vector3 axis, float limit)
    {
        if (polygon.Count == 0)
            return polygon;

        var result = new List<Vector3>(polygon.Count + 1);
        Vector3 previous = polygon[^1];
        float previousDistance = limit - Vector3.Dot(previous, axis);
        foreach (Vector3 current in polygon)
        {
            float distance = limit - Vector3.Dot(current, axis);
            if ((distance >= 0f) != (previousDistance >= 0f))
                result.Add(Vector3.Lerp(previous, current, previousDistance / (previousDistance - distance)));
            if (distance >= 0f)
                result.Add(current);
            previous = current;
            previousDistance = distance;
        }
        return result;
    }

    private static void AppendPolygon(List<Vector3> polygon, WallFrame frame, Vector2 size,
        List<VertexData> vertices, List<int> indices)
    {
        if (polygon.Count < 3)
            return;

        int first = vertices.Count;
        foreach (Vector3 point in polygon)
        {
            Vector3 world = frame.ToWorld(point) + frame.Normal * SurfaceOffset;
            var uv = new NumericsVector2(point.X / size.X + 0.5f, 0.5f - point.Y / size.Y);
            vertices.Add(new VertexData(ToNumerics(world), ToNumerics(frame.Normal), uv,
                0, 0, 0, 0, System.Numerics.Vector4.UnitX));
        }
        for (int i = 1; i + 1 < polygon.Count; i++)
        {
            Vector3 a = polygon[i] - polygon[0];
            Vector3 b = polygon[i + 1] - polygon[0];
            if (a.X * b.Y == a.Y * b.X)
                continue;

            indices.Add(first);
            indices.Add(first + i);
            indices.Add(first + i + 1);
        }
    }

    private static NumericsVector3 ToNumerics(Vector3 value) => new(value.X, value.Y, value.Z);

    private readonly record struct WallFrame(Vector3 Center, Vector3 Normal, Vector3 Right)
    {
        public Vector3 ToLocal(Vector3 point)
        {
            Vector3 relative = point - Center;
            return new Vector3(Vector3.Dot(relative, Right), relative.Y, Vector3.Dot(relative, Normal));
        }

        public Vector3 ToWorld(Vector3 point) => Center + point.X * Right + point.Y * Vector3.Up + point.Z * Normal;
    }

    private sealed class WallPlane(float depth)
    {
        public float Depth { get; } = depth;
        public float Area { get; private set; }
        public List<TriangleCollider> Triangles { get; } = [];

        public void Add(TriangleCollider triangle)
        {
            Triangles.Add(triangle);
            Area += Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A).Length() * 0.5f;
        }
    }
}