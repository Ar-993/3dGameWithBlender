using _3DLight.Collision;
using Ars3D.ModelFormat;
using Ars3D.Rendering;
using Levels.Doors;
using Microsoft.Xna.Framework;

namespace _3DLight;

// Геометрия коллизий уровня: платформы, статические треугольники с пространственным индексом
// и подвижные створки дверей. Остальные менеджеры уровня делают запросы только через этот класс.
internal sealed class LevelGeometry
{
    private TriangleSpatialIndex? index;
    private readonly List<int> candidateIndices = [];
    private readonly List<TriangleCollider> candidates = [];

    // Списки открыты внутри сборки, чтобы тесты могли собирать уровень из треугольников вручную.
    // Индекс пересобирается сам, когда меняется число статических треугольников.
    internal List<LevelPlatform> Platforms { get; } = [];
    internal List<TriangleCollider> StaticTriangles { get; } = [];
    internal LevelDoors? Doors { get; private set; }

    public IEnumerable<TriangleCollider> DoorTriangles => Doors?.Colliders ?? [];
    public IEnumerable<TriangleCollider> AllTriangles => StaticTriangles.Concat(DoorTriangles);

    // Пересобирает платформы, треугольники и двери из модели. Возвращает найденные двери.
    public LevelDoors Rebuild(ModelData data, ModelHierarchy hierarchy, IReadOnlyList<DoorDefinition> definitions)
    {
        List<LevelPlatform> newPlatforms = LevelGeometryBuilder.BuildPlatforms(data, hierarchy.BindPoseGlobalTransforms);
        List<TriangleCollider> newTriangles = LevelGeometryBuilder.BuildTriangleColliders(data, hierarchy.BindPoseGlobalTransforms);
        var newDoors = new LevelDoors(data, hierarchy, definitions, discoverNamedDoors: true);
        newTriangles.RemoveAll(triangle => newDoors.MeshIds.Contains(triangle.SupportPlatform!.Id));

        Platforms.Clear();
        Platforms.AddRange(newPlatforms);
        StaticTriangles.Clear();
        StaticTriangles.AddRange(newTriangles);
        Doors = newDoors.MeshIds.Count == 0 ? null : newDoors;
        index = null;
        return newDoors;
    }

    public void UpdateDoors(float seconds, ReadOnlySpan<CapsuleShape> occupants)
    {
        if (Doors is null || !Doors.Update(seconds, occupants))
            return;

        foreach (LevelPlatform platform in Doors.Colliders.Select(triangle => triangle.SupportPlatform!).DistinctBy(value => value.Id))
        {
            int platformIndex = Platforms.FindIndex(previous => previous.Id == platform.Id);
            Platforms[platformIndex] = platform;
        }
    }

    public void Clear()
    {
        Platforms.Clear();
        StaticTriangles.Clear();
        Doors = null;
        index = null;
        candidateIndices.Clear();
        candidates.Clear();
    }

    // Возвращает переиспользуемый список: результат действителен до следующего вызова.
    public IReadOnlyList<TriangleCollider> GetCandidates(BoundingBox bounds)
    {
        if (index is null || index.SourceCount != StaticTriangles.Count)
            index = new TriangleSpatialIndex(StaticTriangles);

        index.Query(bounds, candidateIndices);

        candidates.Clear();
        foreach (int candidateIndex in candidateIndices)
            candidates.Add(index[candidateIndex]);

        // Движущиеся створки проверяются отдельно: статическое дерево уровня не пересобирается.
        foreach (TriangleCollider triangle in DoorTriangles)
            if (CapsuleCollision.Overlaps(bounds, triangle.Bounds))
                candidates.Add(triangle);

        return candidates;
    }

    public bool CastCapsule(
        CapsuleShape capsule,
        Vector3 movement,
        out CapsuleCollision.Hit hit,
        ReadOnlySpan<CapsuleShape> obstacles = default)
    {
        if (movement.LengthSquared() <= 0.000000000001f)
        {
            hit = default;
            return false;
        }

        BoundingBox startBounds = capsule.Bounds;
        BoundingBox sweptBounds = new(
            Vector3.Min(startBounds.Min, startBounds.Min + movement) - new Vector3(CapsuleCollision.SkinWidth),
            Vector3.Max(startBounds.Max, startBounds.Max + movement) + new Vector3(CapsuleCollision.SkinWidth));

        bool found = CapsuleCollision.Cast(capsule, movement, GetCandidates(sweptBounds), out hit);
        foreach (CapsuleShape obstacle in obstacles)
        {
            if (!CapsuleCollision.Overlaps(sweptBounds, obstacle.Bounds) ||
                !CapsuleCollision.Cast(capsule, movement, obstacle, found ? hit.Fraction : 1f, out var candidate))
                continue;
            hit = candidate;
            found = true;
        }
        return found;
    }

    // Выталкивает капсулу из самого глубокого пересечения, пока пересечения не закончатся.
    public CapsuleShape RecoverPenetration(CapsuleShape capsule, ReadOnlySpan<CapsuleShape> obstacles = default)
    {
        for (int iteration = 0; iteration < 12; iteration++)
        {
            float deepest = 0.00001f;
            Vector3 normal = Vector3.Zero;

            BoundingBox bounds = capsule.Bounds;
            bounds.Min -= new Vector3(CapsuleCollision.SkinWidth);
            bounds.Max += new Vector3(CapsuleCollision.SkinWidth);

            foreach (TriangleCollider triangle in GetCandidates(bounds))
            {
                if (!CapsuleCollision.Overlaps(bounds, triangle.Bounds))
                    continue;

                var contact = CapsuleCollision.GetContact(capsule, triangle);
                if (contact.Penetration <= deepest)
                    continue;

                deepest = contact.Penetration;
                normal = contact.Normal;
            }

            foreach (CapsuleShape obstacle in obstacles)
            {
                if (!CapsuleCollision.Overlaps(bounds, obstacle.Bounds))
                    continue;
                var contact = CapsuleCollision.GetContact(capsule, obstacle);
                if (contact.Penetration <= deepest)
                    continue;
                deepest = contact.Penetration;
                normal = contact.Normal;
            }

            if (normal == Vector3.Zero)
                break;

            capsule = capsule with { Feet = capsule.Feet + normal * deepest };
        }

        return capsule;
    }

    public LevelPlatform GetSupport(TriangleCollider triangle) =>
        triangle.SupportPlatform ??
        Platforms.FirstOrDefault(platform => platform.Name == triangle.Name) ??
        new LevelPlatform(StaticTriangles.IndexOf(triangle), triangle.Name, triangle.Bounds);

    public Vector3 ResolveCameraPosition(Vector3 target, Vector3 desiredPosition, float cameraRadius,
        float minimumDistance)
    {
        Vector3 offset = desiredPosition - target;
        float desiredDistance = offset.Length();
        if (desiredDistance <= 0.0001f)
            return target;

        Vector3 direction = offset / desiredDistance;
        var ray = new Ray(target, direction);
        float allowedDistance = desiredDistance;

        foreach (LevelPlatform platform in Platforms)
        {
            var expandedBounds = new BoundingBox(
                platform.Bounds.Min - new Vector3(cameraRadius),
                platform.Bounds.Max + new Vector3(cameraRadius));

            if (ray.Intersects(expandedBounds) is { } distance && distance >= 0f && distance < allowedDistance)
                allowedDistance = distance;
        }

        // Небольшой отступ не даёт near plane камеры войти в стену.
        allowedDistance = MathHelper.Clamp(allowedDistance - 0.05f, minimumDistance, desiredDistance);
        return target + direction * allowedDistance;
    }
}