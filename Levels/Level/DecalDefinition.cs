using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;

namespace _3DLight;

// Одна запись Content/Levels/<уровень>.decals.json: на какую стену, с какой стороны,
// где и какого размера наклеить текстуру.
internal sealed class DecalDefinition
{
    public string Wall { get; init; } = "";
    public string Side { get; init; } = "";
    public string Texture { get; init; } = "";
    public float X { get; init; } = float.NaN;
    public float Y { get; init; } = float.NaN;
    public float[] Size { get; init; } = [];
    public float Opacity { get; init; } = 1f;
    public bool WhiteBackground { get; init; }

    public Vector3 WallNormal => Side switch
    {
        "+x" => Vector3.UnitX,
        "-x" => -Vector3.UnitX,
        "+z" => Vector3.UnitZ,
        "-z" => -Vector3.UnitZ,
        _ => Vector3.Zero
    };

    public Vector2 Position => new(X, Y);
    public Vector2 Dimensions => new(Size[0], Size[1]);

    public static DecalDefinition[] ReadAll(string path)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var entries = JsonSerializer.Deserialize<DecalDefinition[]>(File.ReadAllText(path), options)
            ?? throw new InvalidDataException($"Пустая конфигурация декалей: {path}");

        foreach (DecalDefinition entry in entries)
        {
            if (entry is null)
                throw new InvalidDataException($"Пустая запись в {path}.");
            entry.Validate();
        }
        return entries;
    }

    public void Validate()
    {
        bool validTexture = !string.IsNullOrWhiteSpace(Texture) && Path.GetFileName(Texture) == Texture &&
            Texture.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        bool validPlacement = float.IsFinite(X) && X >= 0f && float.IsFinite(Y) && Y >= 0f &&
            Size is { Length: 2 } && Size.All(value => float.IsFinite(value) && value > 0f);

        if (string.IsNullOrWhiteSpace(Wall) || WallNormal == Vector3.Zero ||
            !validTexture || !validPlacement || Opacity is not (>= 0f and <= 1f))
        {
            throw new InvalidDataException($"Некорректная декаль '{Texture}' для стены '{Wall}' ({Side}).");
        }
    }
}