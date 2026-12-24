using Microsoft.Xna.Framework;

namespace _3DLight;

internal sealed class LevelPoint
{
    public string? Marker { get; init; }
    public float[]? Position { get; init; }

    public Vector3 Resolve(Level level, string owner)
    {
        switch (Position, Marker)
        {
            case ([var x, var y, var z], null) when float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z):
                return new(x, y, z);
            case (null, string marker) when !string.IsNullOrWhiteSpace(marker):
                if (level.TryGetMarkerPosition(marker, out Vector3 point))
                    return point;
                throw new InvalidDataException($"{owner}: нет маркера '{marker}'.");
            default:
                throw new InvalidDataException($"{owner}: укажи position [x, y, z] или marker.");
        }
    }
}
