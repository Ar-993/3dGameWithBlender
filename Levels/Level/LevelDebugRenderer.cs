using Items;
using _3DLight.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace _3DLight;

// Отладочная отрисовка коллизий (клавиша переключения коллайдеров): треугольники уровня,
// капсулы персонажей и коллайдеры предметов линиями.
internal sealed class LevelDebugRenderer(LevelGeometry geometry) : IDisposable
{
    private BasicEffect? effect;

    public void EnsureEffect(GraphicsDevice graphicsDevice)
    {
        effect ??= new BasicEffect(graphicsDevice)
        {
            VertexColorEnabled = true,
            LightingEnabled = false
        };
    }

    public void Draw(
        Matrix view,
        Matrix projection,
        BoundingBox playerBounds,
        BoundingBox skeletonBounds,
        ReadOnlySpan<CapsuleShape> npcCapsules,
        IReadOnlyList<WorldItem> items)
    {
        if (effect is null)
            return;

        var lines = new List<VertexPositionColor>(geometry.StaticTriangles.Count * 6 + 600);

        foreach (TriangleCollider triangle in geometry.AllTriangles)
        {
            Color color = MathF.Abs(triangle.Normal.Y) >= CharacterMover.MinimumGroundNormalY
                ? Color.LimeGreen
                : Color.CornflowerBlue;
            AppendLine(lines, triangle.A, triangle.B, color);
            AppendLine(lines, triangle.B, triangle.C, color);
            AppendLine(lines, triangle.C, triangle.A, color);
        }

        AppendCapsuleLines(lines, playerBounds, Color.Red);
        AppendCapsuleLines(lines, skeletonBounds, Color.Orange);
        foreach (CapsuleShape npc in npcCapsules)
            AppendCapsuleLines(lines, npc.Bounds, Color.Cyan);
        AppendItemColliders(lines, items);

        if (lines.Count == 0)
            return;

        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;

        VertexPositionColor[] vertices = lines.ToArray();
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            effect.GraphicsDevice.DrawUserPrimitives(PrimitiveType.LineList, vertices, 0, vertices.Length / 2);
        }
    }

    public void Dispose()
    {
        effect?.Dispose();
        effect = null;
    }

    private static void AppendItemColliders(List<VertexPositionColor> lines, IReadOnlyList<WorldItem> items)
    {
        foreach (WorldItem item in items)
        {
            if (item.IsHeld)
                continue;
            var body = item.State.Body;
            for (int index = 0; index < body.ColliderPartCount; index++)
            {
                var part = body.GetWorldColliderPart(index);
                AppendCapsuleLines(lines, ItemMath.ToGame(part.Start), ItemMath.ToGame(part.End),
                    part.Radius, Color.Gold);
            }
        }
    }

    private static void AppendCapsuleLines(List<VertexPositionColor> destination, BoundingBox bounds, Color color)
    {
        float radius = (bounds.Max.X - bounds.Min.X) * 0.5f;
        Vector3 feet = new((bounds.Min.X + bounds.Max.X) * 0.5f, bounds.Min.Y, (bounds.Min.Z + bounds.Max.Z) * 0.5f);
        CapsuleShape capsule = new(feet, radius, bounds.Max.Y - bounds.Min.Y);
        AppendCapsuleLines(destination, capsule.AxisStart, capsule.AxisEnd, radius, color);
    }

    private static void AppendCapsuleLines(List<VertexPositionColor> destination,
        Vector3 start, Vector3 end, float radius, Color color)
    {
        Vector3 axis = end - start;
        axis = axis.LengthSquared() > 0f ? Vector3.Normalize(axis) : Vector3.Up;
        Vector3 reference = MathF.Abs(axis.Y) > 0.9f ? Vector3.Right : Vector3.Up;
        Vector3 right = Vector3.Normalize(Vector3.Cross(axis, reference));
        Vector3 forward = Vector3.Cross(axis, right);

        const int segments = 24;
        for (int i = 0; i < segments; i++)
        {
            float first = MathHelper.TwoPi * i / segments;
            float second = MathHelper.TwoPi * (i + 1) / segments;
            Vector3 a = Radial(first) * radius;
            Vector3 b = Radial(second) * radius;
            AppendLine(destination, start + a, start + b, color);
            AppendLine(destination, end + a, end + b, color);
        }
        for (int meridian = 0; meridian < 4; meridian++)
        {
            float angle = meridian * MathHelper.PiOver2;
            Vector3 radial = Radial(angle);
            AppendLine(destination, start + radial * radius, end + radial * radius, color);
            for (int i = 0; i < 12; i++)
            {
                float a = MathHelper.PiOver2 * i / 12f;
                float b = MathHelper.PiOver2 * (i + 1) / 12f;
                Vector3 firstRadial = radial * (radius * MathF.Cos(a));
                Vector3 secondRadial = radial * (radius * MathF.Cos(b));
                Vector3 firstAxial = axis * (radius * MathF.Sin(a));
                Vector3 secondAxial = axis * (radius * MathF.Sin(b));
                AppendLine(destination, end + firstRadial + firstAxial, end + secondRadial + secondAxial, color);
                AppendLine(destination, start + firstRadial - firstAxial, start + secondRadial - secondAxial, color);
            }
        }

        Vector3 Radial(float angle) => right * MathF.Cos(angle) + forward * MathF.Sin(angle);
    }

    private static void AppendLine(List<VertexPositionColor> destination, Vector3 start, Vector3 end, Color color)
    {
        destination.Add(new VertexPositionColor(start, color));
        destination.Add(new VertexPositionColor(end, color));
    }
}