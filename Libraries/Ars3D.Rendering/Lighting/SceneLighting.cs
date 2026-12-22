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

    private readonly Vector4[] lamps = new Vector4[25];
    public Vector3 LampColor { get; set; } = new(0.45f, 0.82f, 1f);
    public float LampRange { get; set; } = 12.5f;
    public float LampIntensity { get; set; } = 2.6f;
    // Half angles measured from world down, in degrees.
    public float LampInnerAngle { get; set; } = 13f;
    public float LampOuterAngle { get; set; } = 24f;

    public void SetLampCenters(ReadOnlySpan<Vector3> centers)
    {
        int count = Math.Min(centers.Length, lamps.Length);
        for (int i = 0; i < count; i++)
            lamps[i] = new Vector4(centers[i], 1f);
        lamps.AsSpan(count).Clear();
    }

    internal void Apply(EffectParameterCollection parameters)
    {
        parameters["LightingEnabled"]?.SetValue(Enabled ? 1f : 0f);
        parameters["Lamps"]?.SetValue(lamps);
        parameters["LampColor"]?.SetValue(LampColor);
        parameters["LampIntensity"]?.SetValue(LampIntensity);
        float outer = Math.Clamp(LampOuterAngle, 1f, 89f);
        float inner = Math.Clamp(LampInnerAngle, 0f, outer - 0.5f);
        parameters["LampConeCos"]?.SetValue(new Vector2(
            MathF.Cos(MathHelper.ToRadians(outer)), MathF.Cos(MathHelper.ToRadians(inner))));
        parameters["LampInvRangeSq"]?.SetValue(1f / MathF.Max(0.001f, LampRange * LampRange));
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
