using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Ars3D.Rendering;

/// <summary>
/// Собирает геометрию всего кадра. Ресурсы остаются у моделей; матрицы каждого
/// экземпляра копируются, чтобы общая модель могла встречаться в кадре много раз.
/// </summary>
public sealed class SceneRenderQueue
{
    private readonly GraphicsDevice graphicsDevice;
    private readonly List<QueuedMesh> meshPool = [];
    private readonly List<QueuedMesh> transparentMeshes = [];
    private readonly Dictionary<Effect, EffectParameterCache> parameterCaches = [];
    private readonly List<Effect> passEffects = [];
    private Matrix[] staticBones = [];

    public int Count { get; private set; }
    public int OpaqueCount { get; private set; }
    public int TransparentCount => Count - OpaqueCount;

    public SceneRenderQueue(GraphicsDevice graphicsDevice)
    {
        this.graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
    }

    // Память сохраняем для следующего кадра. В текущем кадре используются
    // только первые Count записей meshPool, а не весь список.
    public void Clear()
    {
        Count = 0;
        OpaqueCount = 0;
        transparentMeshes.Clear();
    }

    internal void Add(VertexBuffer vertices, IndexBuffer indices, Effect effect,
        Texture2D texture, Matrix world, Matrix[] bones, BoundingBox localBounds,
        bool skinned, bool transparent, float opacity, float alphaCutoff, bool isLamp = false)
    {
        if (vertices.GraphicsDevice != graphicsDevice)
            throw new ArgumentException("Модель и очередь должны использовать один GraphicsDevice.");

        if (Count == meshPool.Count)
            meshPool.Add(new QueuedMesh());

        QueuedMesh mesh = meshPool[Count];
        mesh.Vertices = vertices;
        mesh.Indices = indices;
        mesh.Effect = effect;
        mesh.Texture = texture;
        mesh.World = world;
        mesh.LocalBounds = localBounds;
        mesh.Skinned = skinned;
        mesh.Transparent = transparent;
        mesh.Opacity = opacity;
        mesh.AlphaCutoff = alphaCutoff;
        mesh.IsLamp = isLamp;
        mesh.SubmissionIndex = Count;

        if (skinned)
        {
            if (mesh.OwnedBones.Length != bones.Length)
                mesh.OwnedBones = new Matrix[bones.Length];
            Array.Copy(bones, mesh.OwnedBones, bones.Length);
            mesh.Bones = mesh.OwnedBones;
        }
        else
        {
            if (staticBones.Length != bones.Length)
            {
                staticBones = new Matrix[bones.Length];
                Array.Fill(staticBones, Matrix.Identity);
            }
            mesh.Bones = staticBones;
        }

        Count++;
        if (!transparent)
            OpaqueCount++;
    }

    public void DrawDepth(Matrix view, Matrix projection, SceneLighting lighting,
        Effect depthEffect, float depthFar)
    {
        ArgumentNullException.ThrowIfNull(depthEffect);
        if (!float.IsFinite(depthFar) || depthFar <= 0f)
            throw new ArgumentOutOfRangeException(nameof(depthFar));
        DrawPass(view, projection, lighting, GeometryPass.Depth, depthEffect, depthFar);
    }

    public void DrawOpaque(Matrix view, Matrix projection, SceneLighting lighting)
    {
        DrawPass(view, projection, lighting, GeometryPass.Opaque);
    }

    public void DrawTransparent(Matrix view, Matrix projection, SceneLighting lighting)
    {
        DrawPass(view, projection, lighting, GeometryPass.Transparent);
    }

    private void DrawPass(Matrix view, Matrix projection, SceneLighting lighting,
        GeometryPass geometryPass, Effect? depthEffect = null, float depthFar = 0f)
    {
        ArgumentNullException.ThrowIfNull(lighting);
        BlendState previousBlend = graphicsDevice.BlendState;
        DepthStencilState previousDepth = graphicsDevice.DepthStencilState;
        RasterizerState previousRasterizer = graphicsDevice.RasterizerState;
        Vector3 cameraPosition = Matrix.Invert(view).Translation;

        try
        {
            SetRenderStates(geometryPass);

            if (geometryPass == GeometryPass.Transparent)
            {
                PrepareTransparentMeshes(view, lighting, cameraPosition);
                ApplySharedParameters(view, projection, cameraPosition, lighting,
                    geometryPass, depthEffect, depthFar);
                foreach (QueuedMesh mesh in transparentMeshes)
                    DrawMesh(mesh, geometryPass, depthEffect);
            }
            else
            {
                ApplySharedParameters(view, projection, cameraPosition, lighting,
                    geometryPass, depthEffect, depthFar);
                DrawOpaqueMeshes(cameraPosition, lighting, geometryPass, depthEffect);
            }
        }
        finally
        {
            graphicsDevice.BlendState = previousBlend;
            graphicsDevice.DepthStencilState = previousDepth;
            graphicsDevice.RasterizerState = previousRasterizer;
        }
    }

    private void SetRenderStates(GeometryPass geometryPass)
    {
        if (geometryPass == GeometryPass.Transparent)
        {
            graphicsDevice.BlendState = BlendState.NonPremultiplied;
            graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
        }
        else
        {
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }
        graphicsDevice.RasterizerState = RasterizerState.CullNone;
    }

    // Общие параметры (камера, освещение, туман) выставляются один раз на эффект
    // за проход, а не на каждый меш.
    private void ApplySharedParameters(Matrix view, Matrix projection, Vector3 cameraPosition,
        SceneLighting lighting, GeometryPass geometryPass, Effect? depthEffect, float depthFar)
    {
        passEffects.Clear();

        if (geometryPass == GeometryPass.Transparent)
        {
            foreach (QueuedMesh mesh in transparentMeshes)
                AddPassEffect(mesh.Effect);
        }
        else if (geometryPass == GeometryPass.Depth)
        {
            if (depthEffect is not null && Count > 0)
                passEffects.Add(depthEffect);
        }
        else
        {
            for (int index = 0; index < Count; index++)
            {
                QueuedMesh mesh = meshPool[index];
                if (!mesh.Transparent)
                    AddPassEffect(mesh.Effect);
            }
        }

        foreach (Effect effect in passEffects)
        {
            GetParameterCache(effect).ApplyShared(
                view, projection, cameraPosition, lighting, geometryPass, depthFar);
        }
    }

    private void AddPassEffect(Effect effect)
    {
        if (!passEffects.Contains(effect))
            passEffects.Add(effect);
    }

    private void DrawOpaqueMeshes(Vector3 cameraPosition, SceneLighting lighting,
        GeometryPass geometryPass, Effect? depthEffect)
    {
        // И глубина, и непрозрачный цвет рисуют один и тот же набор мешей.
        for (int index = 0; index < Count; index++)
        {
            QueuedMesh mesh = meshPool[index];
            if (mesh.Transparent || IsHiddenByFog(mesh, lighting, cameraPosition))
                continue;

            DrawMesh(mesh, geometryPass, depthEffect);
        }
    }

    private void PrepareTransparentMeshes(Matrix view, SceneLighting lighting, Vector3 cameraPosition)
    {
        transparentMeshes.Clear();
        for (int index = 0; index < Count; index++)
        {
            QueuedMesh mesh = meshPool[index];
            if (!mesh.Transparent || IsHiddenByFog(mesh, lighting, cameraPosition))
                continue;

            Vector3 localCenter = (mesh.LocalBounds.Min + mesh.LocalBounds.Max) * 0.5f;
            Vector3 worldCenter = Vector3.Transform(localCenter, mesh.World);
            Vector3 viewCenter = Vector3.Transform(worldCenter, view);
            mesh.ViewDepth = -viewCenter.Z;
            transparentMeshes.Add(mesh);
        }
        transparentMeshes.Sort(CompareBackToFront);
    }

    private static int CompareBackToFront(QueuedMesh first, QueuedMesh second)
    {
        // Отрицательное число ставит first раньше second.
        // Сравниваем в обратном порядке: дальний меш должен рисоваться первым.
        int depthOrder = second.ViewDepth.CompareTo(first.ViewDepth);
        if (depthOrder != 0)
            return depthOrder;

        // На одинаковой глубине сохраняем порядок добавления в очередь.
        return first.SubmissionIndex.CompareTo(second.SubmissionIndex);
    }

    private static bool IsHiddenByFog(QueuedMesh mesh, SceneLighting lighting, Vector3 cameraPosition)
    {
        if (mesh.Skinned)
            return false;

        return lighting.Fog.IsFullyFogged(mesh.LocalBounds, mesh.World, cameraPosition);
    }

    private void DrawMesh(QueuedMesh mesh, GeometryPass geometryPass, Effect? depthEffect = null)
    {
        Effect effect;
        if (geometryPass == GeometryPass.Depth)
        {
            ArgumentNullException.ThrowIfNull(depthEffect);
            effect = depthEffect;
        }
        else
            effect = mesh.Effect;

        GetParameterCache(effect).ApplyPerMesh(mesh, geometryPass);

        graphicsDevice.SetVertexBuffer(mesh.Vertices);
        graphicsDevice.Indices = mesh.Indices;
        foreach (EffectPass effectPass in effect.CurrentTechnique.Passes)
        {
            effectPass.Apply();
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList,
                baseVertex: 0, startIndex: 0, primitiveCount: mesh.Indices.IndexCount / 3);
        }
    }

    private EffectParameterCache GetParameterCache(Effect effect)
    {
        if (!parameterCaches.TryGetValue(effect, out EffectParameterCache? cache))
        {
            cache = new EffectParameterCache(effect);
            parameterCaches.Add(effect, cache);
        }
        return cache;
    }

    private enum GeometryPass
    {
        Depth,
        Opaque,
        Transparent
    }

    private sealed class QueuedMesh
    {
        public VertexBuffer Vertices = null!;
        public IndexBuffer Indices = null!;
        public Effect Effect = null!;
        public Texture2D Texture = null!;
        public Matrix World;
        public Matrix[] Bones = [];
        public Matrix[] OwnedBones = [];
        public BoundingBox LocalBounds;
        public bool Skinned;
        public bool Transparent;
        public float Opacity;
        public float AlphaCutoff;
        public bool IsLamp;
        public float ViewDepth;
        public int SubmissionIndex;
    }

    // Кэширует ссылки на параметры эффекта, чтобы не искать их по имени на каждом меше.
    private sealed class EffectParameterCache
    {
        private readonly EffectParameterCollection parameters;
        private readonly EffectParameter? world;
        private readonly EffectParameter? view;
        private readonly EffectParameter? projection;
        private readonly EffectParameter? cameraPosition;
        private readonly EffectParameter? bones;
        private readonly EffectParameter? modelTexture;
        private readonly EffectParameter? alphaCutoff;
        private readonly EffectParameter? depthFar;
        private readonly EffectParameter? alpha;
        private readonly EffectParameter? isLamp;
        private readonly EffectParameter? useTexture;
        private readonly EffectParameter? fogEnabled;

        private Matrix[]? lastBones;
        private Texture2D? lastTexture;
        private float lastAlpha = float.NaN;
        private float lastAlphaCutoff = float.NaN;
        private bool? lastIsLamp;

        public EffectParameterCache(Effect effect)
        {
            parameters = effect.Parameters;
            world = parameters["World"];
            view = parameters["View"];
            projection = parameters["Projection"];
            cameraPosition = parameters["CameraPosition"];
            bones = parameters["Bones"];
            modelTexture = parameters["ModelTexture"];
            alphaCutoff = parameters["AlphaCutoff"];
            depthFar = parameters["DepthFar"];
            alpha = parameters["Alpha"];
            isLamp = parameters["IsLamp"];
            useTexture = parameters["UseTexture"];
            fogEnabled = parameters["FogEnabled"];
        }

        public void ApplyShared(Matrix viewMatrix, Matrix projectionMatrix, Vector3 camera,
            SceneLighting lighting, GeometryPass geometryPass, float depthFarValue)
        {
            view?.SetValue(viewMatrix);
            projection?.SetValue(projectionMatrix);
            cameraPosition?.SetValue(camera);
            lastBones = null;
            lastTexture = null;
            lastAlpha = float.NaN;
            lastAlphaCutoff = float.NaN;
            lastIsLamp = null;

            if (geometryPass == GeometryPass.Depth)
            {
                depthFar?.SetValue(depthFarValue);
                return;
            }

            useTexture?.SetValue(1f);
            lighting.Apply(parameters);
            lighting.Fog.Apply(parameters);

            // Непрозрачный цвет получает туман позже отдельным проходом.
            // Стеклу нужен туман по его собственному расстоянию.
            float enabledFog = geometryPass == GeometryPass.Transparent && lighting.Fog.Enabled ? 1f : 0f;
            fogEnabled?.SetValue(enabledFog);
        }

        public void ApplyPerMesh(QueuedMesh mesh, GeometryPass geometryPass)
        {
            world?.SetValue(mesh.World);

            // Для статики все меши используют общий массив единичных костей,
            // поэтому повторно заливать его не нужно. Скиннингу — всегда.
            if (mesh.Skinned || !ReferenceEquals(lastBones, mesh.Bones))
            {
                bones?.SetValue(mesh.Bones);
                lastBones = mesh.Bones;
            }

            if (!ReferenceEquals(lastTexture, mesh.Texture))
            {
                modelTexture?.SetValue(mesh.Texture);
                lastTexture = mesh.Texture;
            }

            if (lastAlphaCutoff != mesh.AlphaCutoff)
            {
                alphaCutoff?.SetValue(mesh.AlphaCutoff);
                lastAlphaCutoff = mesh.AlphaCutoff;
            }

            if (geometryPass == GeometryPass.Depth)
                return;

            float meshAlpha = mesh.Transparent ? mesh.Opacity : 1f;
            if (lastAlpha != meshAlpha)
            {
                alpha?.SetValue(meshAlpha);
                lastAlpha = meshAlpha;
            }

            if (lastIsLamp != mesh.IsLamp)
            {
                isLamp?.SetValue(mesh.IsLamp ? 1f : 0f);
                lastIsLamp = mesh.IsLamp;
            }
        }
    }
}
