using Ars3D.Rendering;
using Microsoft.Xna.Framework;

namespace _3DLight;

// Видимая часть уровня: скомпилированная модель, декали и маркеры (Empty из Blender).
internal sealed class LevelVisuals : IDisposable
{
    private CompiledModel? model;
    private LevelDecals? decals;

    // Забирает владение новой моделью и декалями, освобождает предыдущие.
    public void Replace(CompiledModel replacementModel, LevelDecals? replacementDecals)
    {
        CompiledModel? previousModel = model;
        LevelDecals? previousDecals = decals;
        model = replacementModel;
        decals = replacementDecals;
        previousDecals?.Dispose();
        previousModel?.Dispose();
    }

    public bool TryGetMarkerPosition(string markerName, out Vector3 position)
    {
        if (model is not null)
            return model.Hierarchy.TryGetNodePosition(markerName, out position);

        position = default;
        return false;
    }

    // nodeLocalTransforms — матрицы узлов с учётом открытых дверей; null — bind pose.
    public void Draw(Matrix[]? nodeLocalTransforms, Matrix view, Matrix projection, SceneLighting lighting,
        SceneRenderQueue? renderQueue)
    {
        if (model is null)
            return;

        if (nodeLocalTransforms is null)
            model.Draw(Matrix.Identity, view, projection, lighting, renderQueue);
        else
            model.DrawTransforms(nodeLocalTransforms, Matrix.Identity, view, projection, lighting, renderQueue);
        decals?.Draw(view, projection, lighting, renderQueue);
    }

    public void Dispose()
    {
        decals?.Dispose();
        decals = null;
        model?.Dispose();
        model = null;
    }
}