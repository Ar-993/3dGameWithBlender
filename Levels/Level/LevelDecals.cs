using Ars3D.ModelFormat;
using Ars3D.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace _3DLight;

// Декали уровня: читает <уровень>.decals.json, подгоняет каждую декаль под стену через DecalFitter
// и владеет получившимися моделями и текстурами. Принадлежит LevelVisuals.
internal sealed class LevelDecals : IDisposable
{
    private readonly List<CompiledModel> models = [];
    private readonly Dictionary<(string File, bool WhiteBackground), Texture2D> textures = [];

    public static LevelDecals? Load(GraphicsDevice graphics, Effect effect, string levelName,
        ModelData data, ModelHierarchy hierarchy)
    {
        string content = Path.Combine(AppContext.BaseDirectory, "Content");
        string path = Path.Combine(content, "Levels", levelName + ".decals.json");
        if (!File.Exists(path))
            return null;

        DecalDefinition[] entries = DecalDefinition.ReadAll(path);
        ILookup<string, TriangleCollider> receivers = DecalFitter.CollectWallTriangles(
            data, hierarchy, entries.Select(entry => entry.Wall));
        string textureDirectory = Path.Combine(content, "Decals");
        var decals = new LevelDecals();
        try
        {
            foreach (DecalDefinition entry in entries)
                decals.AddDecal(graphics, effect, textureDirectory, entry, receivers[entry.Wall]);
            return decals;
        }
        catch
        {
            decals.Dispose();
            throw;
        }
    }

    private void AddDecal(GraphicsDevice graphics, Effect effect, string textureDirectory,
        DecalDefinition entry, IEnumerable<TriangleCollider> triangles)
    {
        MeshData? mesh = DecalFitter.Fit(triangles, entry.WallNormal, entry.Position, entry.Dimensions,
            entry.Texture, entry.Opacity);
        if (mesh is null)
        {
            Console.WriteLine($"Декаль '{entry.Texture}': стена '{entry.Wall}' ({entry.Side}), x={entry.X}, y={entry.Y}: поверхность не найдена.");
            return;
        }

        Texture2D texture = GetTexture(graphics, textureDirectory, entry);
        models.Add(ModelAssetLoader.CreateDecal(graphics, mesh, texture, effect));
    }

    private Texture2D GetTexture(GraphicsDevice graphics, string folder, DecalDefinition entry)
    {
        var key = (entry.Texture, entry.WhiteBackground);
        if (textures.TryGetValue(key, out Texture2D? texture))
            return texture;

        using FileStream stream = File.OpenRead(Path.Combine(folder, entry.Texture));
        texture = entry.WhiteBackground
            ? Texture2D.FromStream(graphics, stream, ApplyInkMask)
            : Texture2D.FromStream(graphics, stream);
        try
        {
            textures.Add(key, texture);
            return texture;
        }
        catch
        {
            texture.Dispose();
            throw;
        }
    }

    private static void ApplyInkMask(byte[] pixels)
    {
        // Для одноцветного рисунка яркость фона превращаем в прозрачность.
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int brightness = (pixels[i] * 54 + pixels[i + 1] * 183 + pixels[i + 2] * 19) / 256;
            pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
            pixels[i + 3] = (byte)((255 - brightness) * pixels[i + 3] / 255);
        }
    }

    public void Draw(Matrix view, Matrix projection, SceneLighting lighting, SceneRenderQueue? queue)
    {
        foreach (CompiledModel model in models)
            model.Draw(Matrix.Identity, view, projection, lighting, queue);
    }

    public void Dispose()
    {
        // Модели ссылаются на общие текстуры, поэтому освобождаем текстуры после моделей.
        foreach (CompiledModel model in models)
            model.Dispose();
        foreach (Texture2D texture in textures.Values)
            texture.Dispose();
    }
}