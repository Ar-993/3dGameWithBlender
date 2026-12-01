using _3DLight.Collision;
using Microsoft.Xna.Framework;

namespace _3DLight;

// Перемещение капсулы персонажа: выталкивание, скольжение по стенам, подъём на ступени
// и прилипание к полу. Геометрию запрашивает у LevelGeometry.
internal sealed class CharacterMover(LevelGeometry geometry)
{
    // В модели level_one высота одной ступени равна 0.5.
    // Небольшой запас покрывает погрешность координат после импорта.
    public const float MaximumStepHeight = 0.55f;
    public const float MinimumGroundNormalY = 0.7f;
    private const float GroundProbeDistance = 0.025f;
    private const int MaximumSlideIterations = 8;

    private readonly record struct SlideResult(Vector3 Position, bool HitWall, bool HitCeiling, bool HitActor);

    public Vector3 Move(
        Vector3 position,
        Vector3 movement,
        float radius,
        float height,
        LevelPlatform? currentPlatform,
        ref float verticalVelocity,
        out LevelPlatform? groundPlatform,
        ReadOnlySpan<CapsuleShape> obstacles)
    {
        if (!float.IsFinite(radius) || radius <= 0f)
            throw new ArgumentOutOfRangeException(nameof(radius));

        if (!float.IsFinite(height) || height < 2f * radius)
            throw new ArgumentOutOfRangeException(nameof(height), "Capsule height must include both hemispheres.");

        groundPlatform = null;

        var capsule = geometry.RecoverPenetration(new CapsuleShape(position, radius, height), obstacles);
        bool canUseSteps = currentPlatform is not null && movement.Y <= 0f;
        Vector3 horizontalMovement = new(movement.X, 0f, movement.Z);

        SlideResult horizontal = MoveCapsule(capsule, horizontalMovement, horizontalPass: true, obstacles);
        if (canUseSteps && horizontal.HitWall &&
            TryCapsuleStep(capsule, horizontalMovement, horizontal.Position, out Vector3 stepped, obstacles))
        {
            horizontal = horizontal with { Position = stepped };
        }

        capsule = capsule with { Feet = horizontal.Position };

        SlideResult vertical = MoveCapsule(capsule, new Vector3(0f, movement.Y, 0f), horizontalPass: false, obstacles);
        capsule = capsule with { Feet = vertical.Position };

        if (vertical.HitActor || movement.Y > 0f && vertical.HitCeiling)
            verticalVelocity = 0f;

        if (movement.Y <= 0f)
        {
            float probeDistance = canUseSteps ? MaximumStepHeight + GroundProbeDistance : GroundProbeDistance;
            Vector3 probe = Vector3.Down * probeDistance;

            if (geometry.CastCapsule(capsule, probe, out var groundHit, obstacles) && IsWalkable(groundHit))
            {
                capsule = capsule with { Feet = capsule.Feet + probe * groundHit.Fraction };
                groundPlatform = geometry.GetSupport(groundHit.Triangle);
                verticalVelocity = 0f;
            }
        }

        return capsule.Feet;
    }

    private SlideResult MoveCapsule(
        CapsuleShape capsule,
        Vector3 movement,
        bool horizontalPass,
        ReadOnlySpan<CapsuleShape> obstacles)
    {
        Vector3 remaining = movement;
        bool hitWall = false;
        bool hitCeiling = false;
        bool hitActor = false;

        Span<Vector3> planes = stackalloc Vector3[MaximumSlideIterations];
        int planeCount = 0;

        for (int iteration = 0;
             iteration < MaximumSlideIterations && remaining.LengthSquared() > 0.0000000001f;
             iteration++)
        {
            if (!geometry.CastCapsule(capsule, remaining, out var hit, obstacles))
            {
                capsule = capsule with { Feet = capsule.Feet + remaining };
                break;
            }

            capsule = capsule with { Feet = capsule.Feet + remaining * hit.Fraction };
            remaining *= 1f - hit.Fraction;

            bool walkable = IsWalkable(hit);
            hitWall |= (!walkable || hit.Normal.Y < MinimumGroundNormalY) && hit.Normal.Y > -MinimumGroundNormalY;
            hitCeiling |= hit.Normal.Y < -0.01f;
            hitActor |= hit.IsActor;

            if (!horizontalPass &&
                ((movement.Y < 0f && walkable) || (movement.Y > 0f && hit.Normal.Y < -0.01f)))
            {
                break;
            }

            Vector3 normal = hit.Normal;
            if (horizontalPass && !walkable && normal.Y > 0f)
            {
                normal.Y = 0f;
                if (normal.LengthSquared() < 0.00000001f)
                    break;
                normal.Normalize();
            }

            planes[planeCount++] = normal;
            remaining = ClipAgainstPlanes(remaining, planes[..planeCount]);
        }

        return new SlideResult(capsule.Feet, hitWall, hitCeiling, hitActor);
    }

    private static Vector3 ClipAgainstPlanes(Vector3 movement, ReadOnlySpan<Vector3> planes)
    {
        for (int pass = 0; pass < planes.Length + 1; pass++)
        {
            foreach (Vector3 normal in planes)
            {
                float intoSurface = Vector3.Dot(movement, normal);
                if (intoSurface < 0f)
                    movement -= normal * intoSurface;
            }
        }

        foreach (Vector3 normal in planes)
        {
            if (Vector3.Dot(movement, normal) < -0.00001f)
                return Vector3.Zero;
        }

        return movement;
    }

    private bool TryCapsuleStep(
        CapsuleShape capsule,
        Vector3 movement,
        Vector3 blockedPosition,
        out Vector3 result,
        ReadOnlySpan<CapsuleShape> obstacles)
    {
        result = blockedPosition;
        if (movement.LengthSquared() < 0.00000001f)
            return false;

        Vector3 up = Vector3.Up * MaximumStepHeight;
        if (geometry.CastCapsule(capsule, up, out var ceiling, obstacles))
            up *= ceiling.Fraction;

        if (up.Y <= CapsuleCollision.SkinWidth)
            return false;

        CapsuleShape raised = capsule with { Feet = capsule.Feet + up };
        SlideResult forward = MoveCapsule(raised, movement, horizontalPass: true, obstacles);

        Vector3 direction = Vector3.Normalize(movement);
        float oldProgress = Vector3.Dot(blockedPosition - capsule.Feet, direction);
        float stepProgress = Vector3.Dot(forward.Position - capsule.Feet, direction);
        if (stepProgress <= oldProgress + 0.0001f)
            return false;

        raised = raised with { Feet = forward.Position };

        float dropDistance = raised.Feet.Y - capsule.Feet.Y + GroundProbeDistance;
        if (dropDistance <= 0f)
            return false;

        Vector3 down = Vector3.Down * dropDistance;
        if (!geometry.CastCapsule(raised, down, out var landing, obstacles) || !IsWalkable(landing))
            return false;

        Vector3 destination = raised.Feet + down * landing.Fraction;
        if (destination.Y > capsule.Feet.Y + MaximumStepHeight + CapsuleCollision.SkinWidth)
            return false;
        if (destination.Y < capsule.Feet.Y - GroundProbeDistance)
            return false;

        result = destination;
        return true;
    }

    private static bool IsWalkable(CapsuleCollision.Hit hit) =>
        !hit.IsActor && hit.Normal.Y > 0.01f &&
        MathF.Abs(hit.Triangle.Normal.Y) >= MinimumGroundNormalY;
}
