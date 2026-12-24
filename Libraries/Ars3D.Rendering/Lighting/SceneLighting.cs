using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Ars3D.Rendering;

/// <summary>
/// Единые настройки света для всей сцены.
/// </summary>
public sealed class SceneLighting
{
    private Vector3 sunDirection = Vector3.Normalize(
        new Vector3(-0.55f, -1f, -0.35f));
    public Vector4[] SnowZoneMin { get; } = new Vector4[8]; // XYZ хранят нижние границы, W включает зону
    public Vector4[] SnowZoneMax { get; } = new Vector4[8]; // XYZ хранят верхние границы, W оставляем нулём

    public bool FlashlightEnabled { get; set; }
    public Vector3 FlashlightPosition { get; set; }
    public Vector3 FlashlightDirection { get; set; } = Vector3.Forward;

    public bool Enabled { get; set; } = true;

    public SceneFog Fog { get; } = new();

    public Vector3 AmbientColor { get; set; } = new(0.28f, 0.32f, 0.42f);

    public Vector3 SunDirection
    {
        get => sunDirection;
        set => sunDirection = value.LengthSquared() > 0.0001f
            ? Vector3.Normalize(value)
            : sunDirection;
    }

    public Vector3 SunColor { get; set; } = new(1f, 0.92f, 0.76f);
    public float SunIntensity { get; set; } = 1.05f;

    public Vector3 PointPosition { get; set; }
    public Vector3 PointColor { get; set; } = new(1f, 0.52f, 0.20f);
    public float PointIntensity { get; set; } = 1.45f;
    public float PointRange { get; set; } = 5.5f;

    public const int MaxLamps = 25;

    // xyz = world position, w = current brightness 0..1 (0 turns the lamp off).
    private readonly Vector4[] lamps = new Vector4[MaxLamps];
    // rgb = color, a = intensity.
    private readonly Vector4[] lampColors = new Vector4[MaxLamps];
    // x = 1 / range^2, y = cos(outer angle), z = cos(inner angle), w = unused.
    private readonly Vector4[] lampParams = new Vector4[MaxLamps];

    public void SetLamps(ReadOnlySpan<SceneLamp> states)
    {
        int count = Math.Min(states.Length, MaxLamps);
        for (int i = 0; i < count; i++)
        {
            SceneLamp lamp = states[i];
            Vector3 color = new(
                MathF.Max(0f, lamp.Color.X),
                MathF.Max(0f, lamp.Color.Y),
                MathF.Max(0f, lamp.Color.Z));
            float intensity = float.IsFinite(lamp.Intensity) ? MathF.Max(0f, lamp.Intensity) : 0f;
            float range = float.IsFinite(lamp.Range) && lamp.Range > 0f ? lamp.Range : 1f;
            float outer = float.IsFinite(lamp.OuterAngle)
                ? Math.Clamp(lamp.OuterAngle, 1f, 89f)
                : 24f;
            float inner = float.IsFinite(lamp.InnerAngle)
                ? Math.Clamp(lamp.InnerAngle, 0f, outer - 0.5f)
                : MathF.Max(0f, outer - 10f);
            float brightness = float.IsFinite(lamp.Brightness)
                ? Math.Clamp(lamp.Brightness, 0f, 1f)
                : 0f;

            lamps[i] = new Vector4(lamp.Position, brightness);
            lampColors[i] = new Vector4(color.X, color.Y, color.Z, intensity);
            lampParams[i] = new Vector4(
                1f / MathF.Max(0.001f, range * range),
                MathF.Cos(MathHelper.ToRadians(outer)),
                MathF.Cos(MathHelper.ToRadians(inner)),
                0f);
        }

        for (int i = count; i < MaxLamps; i++)
        {
            lamps[i] = Vector4.Zero;
            lampColors[i] = Vector4.Zero;
            lampParams[i] = Vector4.Zero;
        }
    }

    internal void Apply(EffectParameterCollection parameters)
    {
        parameters["LightingEnabled"]?.SetValue(Enabled ? 1f : 0f);
        parameters["Lamps"]?.SetValue(lamps);
        parameters["LampColors"]?.SetValue(lampColors);
        parameters["LampParams"]?.SetValue(lampParams);
        parameters["AmbientColor"]?.SetValue(AmbientColor);
        parameters["SunDirection"]?.SetValue(sunDirection);
        parameters["SunColor"]?.SetValue(SunColor);
        parameters["SunIntensity"]?.SetValue(MathF.Max(0f, SunIntensity));
        parameters["PointLightPosition"]?.SetValue(PointPosition);
        parameters["PointLightColor"]?.SetValue(PointColor);
        parameters["PointLightIntensity"]?.SetValue(MathF.Max(0f, PointIntensity));
        parameters["PointLightRange"]?.SetValue(MathF.Max(0.001f, PointRange));
        parameters["FlashlightPosition"]?.SetValue(FlashlightPosition);
        parameters["FlashlightDirection"]?.SetValue(FlashlightDirection);
        parameters["FlashlightColor"]?.SetValue(new Vector3(1f, 0.96f, 0.85f));
        parameters["FlashlightRange"]?.SetValue(15f);
        parameters["FlashlightConeAngle"]?.SetValue(0.8944f);
        parameters["FlashlightIntensity"]?.SetValue(FlashlightEnabled ? 2f : 0f);
    }
}

/// <summary>One configured lamp: position, look and current brightness multiplier.</summary>
public readonly record struct SceneLamp(
    Vector3 Position,
    Vector3 Color,
    float Intensity,
    float Range,
    float InnerAngle,
    float OuterAngle,
    float Brightness);
