using _3DLight.Collision;
using Microsoft.Xna.Framework;

namespace _3DLight;

internal readonly record struct RigidItemContact(Vector3 Point, Vector3 Normal, float Penetration);

internal readonly record struct RigidItemSweepHit(float Fraction, RigidItemContact Contact);

// Запросы физики предметов к уровню: свипы и контакты сфер/капсул твёрдых тел,
// точка отпускания, линия видимости и простое капсульное движение предмета.
// Снаружи используется через адаптер LevelItemWorld.
internal sealed class ItemCollision(LevelGeometry geometry)
{
    // Малый запас сохраняет опору при дрожании. Движение останавливается по точной границе.
    private const float ContactMargin = 0.002f;

    private readonly List<TriangleCollider> sweepCandidates = [];
    private readonly List<(TriangleCollider Triangle, CapsuleCollision.Contact Contact)> capsuleCandidates = [];
    // Общий буфер контактов текущего запроса: по нему отсекаются скрытые рёбра соседних треугольников.
    private readonly List<(CapsuleCollision.Contact Contact, TriangleCollider Triangle)> touching = [];

    public void Clear()
    {
        sweepCandidates.Clear();
        capsuleCandidates.Clear();
        touching.Clear();
    }

    // ---------- Сфера ----------

    public bool SweepSphere(Vector3 center, Vector3 movement, float radius, Vector3 contactVelocity,
        out RigidItemSweepHit result)
    {
        CapsuleShape sphere = Sphere(center, radius);
        Vector3 extent = new(radius + CapsuleCollision.SkinWidth + ContactMargin);
        BoundingBox sweptBounds = new(
            Vector3.Min(center, center + movement) - extent,
            Vector3.Max(center, center + movement) + extent);

        sweepCandidates.Clear();
        touching.Clear();
        foreach (TriangleCollider triangle in geometry.GetCandidates(sweptBounds))
        {
            CapsuleCollision.Contact contact = CapsuleCollision.GetContact(sphere, triangle);
            sweepCandidates.Add(triangle);
            if (contact.Penetration >= -ContactMargin)
                touching.Add((contact, triangle));
        }

        for (int index = sweepCandidates.Count - 1; index >= 0; index--)
        {
            TriangleCollider triangle = sweepCandidates[index];
            CapsuleCollision.Contact contact = CapsuleCollision.GetContact(sphere, triangle);
            // Небольшое проникновение при вращении на опоре исправится в конце шага.
            if (IsHiddenEdge(contact, triangle) ||
                (contact.Penetration >= -ContactMargin &&
                 Vector3.Dot(contactVelocity, contact.Normal) >= -0.002f &&
                 Vector3.Dot(movement, contact.Normal) >= -CapsuleCollision.SkinWidth * 0.5f))
            {
                sweepCandidates.RemoveAt(index);
            }
        }

        if (!CapsuleCollision.Cast(sphere, movement, sweepCandidates, out var hit))
        {
            result = default;
            return false;
        }

        CapsuleCollision.Contact atHit = CapsuleCollision.GetContact(
            sphere with { Feet = sphere.Feet + movement * hit.Fraction }, hit.Triangle);
        result = new(hit.Fraction, new(atHit.SurfacePoint, hit.Normal, atHit.Penetration));
        return true;
    }

    public void GetSphereContacts(Vector3 center, float radius, List<RigidItemContact> contacts)
    {
        CapsuleShape sphere = Sphere(center, radius);
        Vector3 extent = new(radius + CapsuleCollision.SkinWidth + ContactMargin);
        touching.Clear();
        foreach (TriangleCollider triangle in geometry.GetCandidates(new(center - extent, center + extent)))
        {
            CapsuleCollision.Contact contact = CapsuleCollision.GetContact(sphere, triangle);
            if (contact.Penetration >= -ContactMargin)
                touching.Add((contact, triangle));
        }

        AppendVisibleContacts(contacts);
    }

    // ---------- Капсула ----------

    public bool SweepCapsule(Vector3 start, Vector3 end, Vector3 startMovement, Vector3 endMovement,
        float radius, Vector3 startVelocity, Vector3 endVelocity, out RigidItemSweepHit result)
    {
        float maximumMovement = MathF.Max(startMovement.Length(), endMovement.Length());
        if (maximumMovement < 0.000001f)
        {
            result = default;
            return false;
        }

        var sweep = new CapsuleSweep(start, end, startMovement, endMovement, radius, startVelocity, endVelocity);
        GatherCapsuleCandidates(GetSweepBounds(sweep), start, end, radius);

        float timeTolerance = 0.00001f / maximumMovement;
        RigidItemSweepHit? firstHit = FindFirstCapsuleHit(sweep, timeTolerance);
        result = firstHit.GetValueOrDefault();
        return firstHit.HasValue;
    }

    public void GetCapsuleContacts(Vector3 start, Vector3 end, float radius, List<RigidItemContact> contacts)
    {
        Vector3 extent = new(radius + CapsuleCollision.SkinWidth + ContactMargin);
        touching.Clear();
        foreach (TriangleCollider triangle in geometry.GetCandidates(new(
            Vector3.Min(start, end) - extent, Vector3.Max(start, end) + extent)))
        {
            Add(CapsuleCollision.GetContact(start, end, radius, triangle), triangle);
            // Контакты обоих концов дают капсуле устойчивую опору на плоскости.
            Add(CapsuleCollision.GetContact(start, start, radius, triangle), triangle);
            Add(CapsuleCollision.GetContact(end, end, radius, triangle), triangle);
        }
        AppendVisibleContacts(contacts);

        void Add(CapsuleCollision.Contact contact, TriangleCollider triangle)
        {
            if (contact.Penetration >= -ContactMargin)
                touching.Add((contact, triangle));
        }
    }

    private static BoundingBox GetSweepBounds(CapsuleSweep sweep)
    {
        Vector3 finalStart = sweep.Start + sweep.StartMovement;
        Vector3 finalEnd = sweep.End + sweep.EndMovement;
        Vector3 min = Vector3.Min(Vector3.Min(sweep.Start, sweep.End), Vector3.Min(finalStart, finalEnd));
        Vector3 max = Vector3.Max(Vector3.Max(sweep.Start, sweep.End), Vector3.Max(finalStart, finalEnd));
        Vector3 padding = new(sweep.Radius + CapsuleCollision.SkinWidth + ContactMargin);
        return new BoundingBox(min - padding, max + padding);
    }

    private void GatherCapsuleCandidates(BoundingBox bounds, Vector3 start, Vector3 end, float radius)
    {
        capsuleCandidates.Clear();
        touching.Clear();
        foreach (TriangleCollider triangle in geometry.GetCandidates(bounds))
        {
            var contact = CapsuleCollision.GetContact(start, end, radius, triangle);
            capsuleCandidates.Add((triangle, contact));
            if (contact.Penetration >= -ContactMargin)
                touching.Add((contact, triangle));
        }
    }

    private RigidItemSweepHit? FindFirstCapsuleHit(CapsuleSweep sweep, float timeTolerance)
    {
        RigidItemSweepHit? firstHit = null;
        foreach (var (triangle, initialContact) in capsuleCandidates)
        {
            if (IsHiddenEdge(initialContact, triangle) || IsSeparating(sweep, initialContact))
                continue;

            float firstTime = firstHit?.Fraction ?? 1f;
            float castLimit = MathF.Min(1f, firstTime + timeTolerance);
            if (!CastMovingCapsuleTriangle(sweep, triangle, castLimit, out float time, out var contact))
                continue;

            if (firstHit is { } previous && !IsPreferredHit(time, contact, previous, timeTolerance))
                continue;

            // При близких попаданиях сохраняем самое раннее время движения.
            float fraction = MathF.Min(firstTime, time);
            firstHit = new RigidItemSweepHit(fraction, new(contact.SurfacePoint, contact.Normal, contact.Penetration));
        }

        return firstHit;
    }

    private static bool IsPreferredHit(float time, CapsuleCollision.Contact contact,
        RigidItemSweepHit previous, float tolerance)
    {
        // При почти одновременных попаданиях предпочитаем нормаль, направленную ближе к вертикали вверх.
        return time < previous.Fraction - tolerance ||
            (MathF.Abs(time - previous.Fraction) <= tolerance && contact.Normal.Y > previous.Contact.Normal.Y);
    }

    private static bool IsSeparating(CapsuleSweep sweep, CapsuleCollision.Contact contact)
    {
        if (contact.Penetration < -ContactMargin)
            return false;

        float amount = sweep.AmountAlongAxis(contact.AxisPoint);
        Vector3 velocity = Vector3.Lerp(sweep.StartVelocity, sweep.EndVelocity, amount);
        Vector3 movement = Vector3.Lerp(sweep.StartMovement, sweep.EndMovement, amount);
        return Vector3.Dot(velocity, contact.Normal) >= -0.002f &&
            Vector3.Dot(movement, contact.Normal) >= -CapsuleCollision.SkinWidth * 0.5f;
    }

    private static bool CastMovingCapsuleTriangle(CapsuleSweep sweep, TriangleCollider triangle,
        float maximumTime, out float time, out CapsuleCollision.Contact contact)
    {
        time = 0f;
        contact = default;
        for (int iteration = 0; iteration < 48; iteration++)
        {
            Vector3 start = sweep.Start + sweep.StartMovement * time;
            Vector3 end = sweep.End + sweep.EndMovement * time;
            contact = CapsuleCollision.GetContact(start, end, sweep.Radius, triangle);

            // Самый быстро приближающийся конец ограничивает скорость сближения всего отрезка.
            float closing = MathF.Max(-Vector3.Dot(sweep.StartMovement, contact.Normal),
                -Vector3.Dot(sweep.EndMovement, contact.Normal));
            if (closing <= 0.0000001f)
                return false;

            float gap = contact.Distance - sweep.Radius - CapsuleCollision.SkinWidth;
            if (gap <= 0.00001f)
                return true;

            float nextTime = time + gap / closing;
            if (nextTime > maximumTime)
                return false;
            if (nextTime <= time)
                return true;

            time = nextTime;
        }

        // При исчерпании итераций останавливаем тело на последней рассчитанной позиции.
        return true;
    }

    // ---------- Общее для контактов ----------

    private void AppendVisibleContacts(List<RigidItemContact> contacts)
    {
        // Стык треугольников в одной плоскости не должен поворачивать предмет.
        foreach (var (contact, triangle) in touching)
        {
            if (!IsHiddenEdge(contact, triangle))
                contacts.Add(new(contact.SurfacePoint, contact.Normal, contact.Penetration));
        }
    }

    private bool IsHiddenEdge(CapsuleCollision.Contact contact, TriangleCollider triangle)
    {
        if (contact.Penetration < -ContactMargin ||
            MathF.Abs(Vector3.Dot(contact.Normal, triangle.Normal)) >= 0.9999f)
            return false;

        foreach (var other in touching)
        {
            if (MathF.Abs(Vector3.Dot(other.Contact.Normal, other.Triangle.Normal)) >= 0.9999f &&
                MathF.Abs(Vector3.Dot(triangle.Normal, other.Triangle.Normal)) >= 0.9999f &&
                MathF.Abs(Vector3.Dot(triangle.A - other.Triangle.A, triangle.Normal)) < 0.0001f &&
                other.Contact.Distance <= contact.Distance + 0.00001f)
                return true;
        }
        return false;
    }

    private static CapsuleShape Sphere(Vector3 center, float radius) =>
        new(center - Vector3.Up * radius, radius, 2f * radius);

    // ---------- Размещение и видимость ----------

    public Vector3 ResolveReleasePosition(Vector3 source, Vector3 destination, float radius, float height)
    {
        CapsuleShape capsule = geometry.RecoverPenetration(new(source, radius, height));
        Vector3 movement = destination - capsule.Feet;
        return geometry.CastCapsule(capsule, movement, out var hit)
            ? capsule.Feet + movement * hit.Fraction
            : destination;
    }

    public bool HasLineOfSight(Vector3 eyePosition, Vector3 target)
    {
        const float probeRadius = 0.005f;
        CapsuleShape probe = new(eyePosition - Vector3.Up * probeRadius, probeRadius, 2f * probeRadius);
        return !geometry.CastCapsule(probe, target - eyePosition, out _);
    }

    // Простое движение капсулы предмета без вращения (старая модель, до RigidBody).
    // Свип всей капсулы ловит тонкие стены и полы при быстром броске.
    public Vector3 MoveCapsuleItem(Vector3 position, float radius, float height, float seconds,
        ref Vector3 velocity, out bool supported)
    {
        CapsuleShape capsule = geometry.RecoverPenetration(new(position, radius, height));
        supported = false;
        float remainingTime = seconds;

        for (int iteration = 0; iteration < 8 && remainingTime > 0.000001f; iteration++)
        {
            Vector3 movement = velocity * remainingTime;
            if (movement.LengthSquared() < 0.0000000001f)
                break;

            if (!geometry.CastCapsule(capsule, movement, out var hit))
            {
                capsule = capsule with { Feet = capsule.Feet + movement };
                break;
            }

            capsule = capsule with { Feet = capsule.Feet + movement * hit.Fraction };
            remainingTime *= 1f - hit.Fraction;

            float normalSpeed = Vector3.Dot(velocity, hit.Normal);
            if (normalSpeed < 0f)
            {
                Vector3 tangent = velocity - hit.Normal * normalSpeed;
                // Слабые удары гасятся, а не отскакивают вечно. Трение зависит от времени, а не от FPS.
                bool floor = hit.Normal.Y > 0.45f;
                if (floor)
                    tangent *= MathF.Exp(-8f * seconds);

                float bounce = normalSpeed < -1.6f ? -normalSpeed * 0.16f : 0f;
                velocity = tangent + hit.Normal * bounce;
                supported |= floor && bounce == 0f;
            }
        }

        if (supported && velocity.LengthSquared() < 0.008f)
            velocity = Vector3.Zero;

        return capsule.Feet;
    }

    private readonly record struct CapsuleSweep(
        Vector3 Start,
        Vector3 End,
        Vector3 StartMovement,
        Vector3 EndMovement,
        float Radius,
        Vector3 StartVelocity,
        Vector3 EndVelocity)
    {
        public float AmountAlongAxis(Vector3 point)
        {
            Vector3 axis = End - Start;
            float lengthSquared = axis.LengthSquared();
            if (lengthSquared <= 0.000000000001f)
                return 0f;

            return MathHelper.Clamp(Vector3.Dot(point - Start, axis) / lengthSquared, 0f, 1f);
        }
    }
}