using System.Text.Json;
using _3DLight;
using Ars3D.ModelFormat;
using Ars3D.Rendering;
using Microsoft.Xna.Framework;

internal static class DecalFitterChecks
{
    public static void Run(Action<string, Action> run)
    {
        run("both gas station decals fit their configured exterior walls", () =>
        {
            string content = Path.Combine(AppContext.BaseDirectory, "Content");
            using FileStream modelStream = File.OpenRead(Path.Combine(content, "Models", "gas_station.3dmodel"));
            ModelData data = ModelDataIo.Read(modelStream);
            var hierarchy = new ModelHierarchy(data);
            using JsonDocument config = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(content, "Levels", "gas_station.decals.json")));
            float[] centers = new float[2];
            int sideIndex = 0;
            foreach (JsonElement entry in config.RootElement.EnumerateArray())
            {
                string wall = entry.GetProperty("wall").GetString()!;
                var triangles = DecalFitter.CollectWallTriangles(data, hierarchy, [wall])[wall];
                Vector3 normal = entry.GetProperty("side").GetString() == "-x" ? Vector3.Left : Vector3.Right;
                Vector2 center = new(entry.GetProperty("x").GetSingle(), entry.GetProperty("y").GetSingle());
                JsonElement size = entry.GetProperty("size");
                MeshData mesh = DecalFitter.Fit(triangles, normal, center,
                    new Vector2(size[0].GetSingle(), size[1].GetSingle()), "sigil", 1f)
                    ?? throw new InvalidOperationException($"No surface fitted on the {normal} wall");
                if (mesh.Indices.Length < 3 || mesh.Vertices.Any(vertex =>
                    vertex.Uv.X is < -0.00001f or > 1.00001f || vertex.Uv.Y is < -0.00001f or > 1.00001f))
                    throw new InvalidOperationException("Decal geometry escaped its texture rectangle");
                centers[sideIndex++] = mesh.Vertices.Average(vertex => vertex.Position.X);
            }

            if (sideIndex != 2 || centers[1] - centers[0] < 10f)
                throw new InvalidOperationException("The decals did not fit opposite sides of the store");
        });
    }
}
