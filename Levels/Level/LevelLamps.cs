using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ars3D.ModelFormat;
using Ars3D.Rendering;
using Microsoft.Xna.Framework;

namespace _3DLight;

internal enum LampMode
{
    Steady,
    Flicker,
    Broken
}

public readonly record struct LampSoundSource(
    int Index,
    string Name,
    Vector3 Position,
    float Range,
    float Volume,
    bool Active);

internal sealed class LampFlickerSettings
{
    public float? OnMinSeconds { get; init; }
    public float? OnMaxSeconds { get; init; }
    public float? OffMinSeconds { get; init; }
    public float? OffMaxSeconds { get; init; }
    public float? MinBrightness { get; init; }
    public float? MaxBrightness { get; init; }
}

// Описание одной лампы из <уровень>.lamps.json. Неуказанные поля берут значения по умолчанию.
internal sealed class LampDefinition
{
    public static readonly Vector3 DefaultColor = new(0.55f, 0.86f, 1f);
    public const float DefaultIntensity = 4f;
    public const float DefaultRange = 14f;
    public const float DefaultInnerAngle = 18f;
    public const float DefaultOuterAngle = 38f;
    public const float DefaultSoundRange = 16f;
    public const float DefaultSoundVolume = 1f;
    public const float DefaultSoundMinInterval = 0.5f;

    public string? Node { get; init; }
    public float[]? Position { get; init; }
    public string Mode { get; init; } = "steady";
    public float[]? Color { get; init; }
    public float? Intensity { get; init; }
    public float? Range { get; init; }
    public float? InnerAngle { get; init; }
    public float? OuterAngle { get; init; }
    public LampFlickerSettings? Flicker { get; init; }
    public string? Sound { get; init; }
    public float? SoundRange { get; init; }
    public float? SoundVolume { get; init; }
    public float? SoundMinInterval { get; init; }

    public static LampDefinition[] Load(string levelName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Content", "Levels", levelName + ".lamps.json");
        if (!File.Exists(path))
            return [];

        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        LampDefinition[] definitions =
            JsonSerializer.Deserialize<LampDefinition[]>(File.ReadAllText(path), options)
            ?? throw new InvalidDataException($"Пустые настройки ламп: {path}");

        foreach (LampDefinition definition in definitions)
            definition.Validate(levelName);

        return definitions;
    }

    public static LampDefinition Default(string node) => new() { Node = node };

    public Vector3 ResolveColor() => Color is [var r, var g, var b]
        ? new Vector3(r, g, b)
        : DefaultColor;

    public float ResolveIntensity() => Intensity ?? DefaultIntensity;
    public float ResolveRange() => Range ?? DefaultRange;
    public float ResolveInnerAngle() => InnerAngle ?? DefaultInnerAngle;
    public float ResolveOuterAngle() => OuterAngle ?? DefaultOuterAngle;
    public float ResolveSoundRange() => SoundRange ?? DefaultSoundRange;
    public float ResolveSoundVolume() => SoundVolume ?? DefaultSoundVolume;
    public float ResolveSoundMinInterval() => SoundMinInterval ?? DefaultSoundMinInterval;

    public LampMode ResolveMode() => Mode switch
    {
        "flicker" => LampMode.Flicker,
        "broken" => LampMode.Broken,
        _ => LampMode.Steady
    };

    public Vector3 ResolvePosition() => new(Position![0], Position[1], Position[2]);

    public LampFlickerSettings ResolveFlicker()
    {
        bool broken = ResolveMode() == LampMode.Broken;
        return new LampFlickerSettings
        {
            OnMinSeconds = Flicker?.OnMinSeconds ?? (broken ? 0.03f : 0.05f),
            OnMaxSeconds = Flicker?.OnMaxSeconds ?? (broken ? 0.15f : 1.0f),
            OffMinSeconds = Flicker?.OffMinSeconds ?? (broken ? 2.0f : 0.04f),
            OffMaxSeconds = Flicker?.OffMaxSeconds ?? (broken ? 7.0f : 0.35f),
            MinBrightness = Flicker?.MinBrightness ?? (broken ? 0.25f : 0.35f),
            MaxBrightness = Flicker?.MaxBrightness ?? 1.0f
        };
    }

    public void Validate(string levelName)
    {
        string name = string.IsNullOrWhiteSpace(Node) ? "position" : Node;

        if (string.IsNullOrWhiteSpace(Node) && Position is null)
            throw new InvalidDataException($"У лампы в {levelName}.lamps.json укажи node или position.");
        if (Position is not null && (Position.Length != 3 || !Position.All(float.IsFinite)))
            throw new InvalidDataException($"У лампы '{name}' position должен состоять из трёх конечных чисел.");
        if (Mode is not ("steady" or "flicker" or "broken"))
            throw new InvalidDataException($"У лампы '{name}' неизвестный mode '{Mode}' (steady, flicker, broken).");
        if (Color is not null && (Color.Length != 3 || Color.Any(c => !float.IsFinite(c) || c < 0f)))
            throw new InvalidDataException($"У лампы '{name}' color должен состоять из трёх неотрицательных чисел.");
        if (Intensity is { } intensity && (!float.IsFinite(intensity) || intensity < 0f))
            throw new InvalidDataException($"У лампы '{name}' intensity должен быть неотрицательным.");
        if (Range is { } range && (!float.IsFinite(range) || range <= 0f))
            throw new InvalidDataException($"У лампы '{name}' range должен быть больше нуля.");

        float inner = ResolveInnerAngle();
        float outer = ResolveOuterAngle();
        if (!float.IsFinite(inner) || !float.IsFinite(outer) ||
            inner < 0f || outer <= inner || outer >= 90f)
            throw new InvalidDataException(
                $"У лампы '{name}' углы должны удовлетворять 0 <= innerAngle < outerAngle < 90.");

        LampFlickerSettings flicker = ResolveFlicker();
        bool validTimings =
            float.IsFinite(flicker.OnMinSeconds!.Value) && float.IsFinite(flicker.OnMaxSeconds!.Value) &&
            float.IsFinite(flicker.OffMinSeconds!.Value) && float.IsFinite(flicker.OffMaxSeconds!.Value) &&
            flicker.OnMinSeconds > 0f && flicker.OnMaxSeconds >= flicker.OnMinSeconds &&
            flicker.OffMinSeconds > 0f && flicker.OffMaxSeconds >= flicker.OffMinSeconds;
        if (!validTimings)
            throw new InvalidDataException(
                $"У лампы '{name}' интервалы flicker должны быть положительными и min не больше max.");

        bool validBrightness =
            float.IsFinite(flicker.MinBrightness!.Value) && float.IsFinite(flicker.MaxBrightness!.Value) &&
            flicker.MinBrightness >= 0f && flicker.MaxBrightness <= 1f &&
            flicker.MinBrightness <= flicker.MaxBrightness;
        if (!validBrightness)
            throw new InvalidDataException(
                $"У лампы '{name}' brightness должны быть в диапазоне 0..1 и min не больше max.");

        float soundRange = ResolveSoundRange();
        float soundVolume = ResolveSoundVolume();
        float soundMinInterval = ResolveSoundMinInterval();
        if (!float.IsFinite(soundRange) || soundRange <= 0f)
            throw new InvalidDataException($"У лампы '{name}' soundRange должен быть больше нуля.");
        if (!float.IsFinite(soundVolume) || soundVolume < 0f || soundVolume > 1f)
            throw new InvalidDataException($"У лампы '{name}' soundVolume должен быть в диапазоне 0..1.");
        if (!float.IsFinite(soundMinInterval) || soundMinInterval < 0f)
            throw new InvalidDataException($"У лампы '{name}' soundMinInterval не может быть отрицательным.");
    }
}

// Лампы уровня: берут позиции из мешей материала Light и обновляют состояния flicker/broken.
internal sealed class LevelLamps
{
    private readonly List<LampRuntime> lamps = [];
    private readonly SceneLamp[] buffer = new SceneLamp[SceneLighting.MaxLamps];
    private readonly LampSoundSource[] soundBuffer = new LampSoundSource[SceneLighting.MaxLamps];
    private readonly Random random = new(431);
    private int soundCount;

    public ReadOnlySpan<LampSoundSource> SoundSources => soundBuffer.AsSpan(0, soundCount);

    public void Rebuild(LevelGeometry geometry, ModelData model, string levelName)
    {
        lamps.Clear();
        LampDefinition[] definitions = LampDefinition.Load(levelName);

        var byNode = new Dictionary<string, LampDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (LampDefinition definition in definitions)
        {
            if (!string.IsNullOrWhiteSpace(definition.Node) && !byNode.TryAdd(definition.Node, definition))
                throw new InvalidDataException(
                    $"Повторяется лампа '{definition.Node}' в {levelName}.lamps.json.");
        }

        var used = new HashSet<LampDefinition>();
        foreach (LevelPlatform platform in geometry.Platforms)
        {
            if (model.Meshes[platform.Id].MaterialName != "Light")
                continue;

            LampDefinition definition = byNode.TryGetValue(platform.Name, out LampDefinition? configured)
                ? configured
                : LampDefinition.Default(platform.Name);
            used.Add(definition);
            Add(definition, (platform.Bounds.Min + platform.Bounds.Max) * 0.5f);
        }

        foreach (LampDefinition definition in definitions)
        {
            if (used.Contains(definition))
                continue;
            if (string.IsNullOrWhiteSpace(definition.Node))
            {
                Add(definition, definition.ResolvePosition());
                continue;
            }
            Debug.WriteLine(
                $"Лампа '{definition.Node}' из {levelName}.lamps.json не найдена среди мешей материала Light.");
        }

        RefreshSoundSources();
    }

    private void Add(LampDefinition definition, Vector3 position)
    {
        if (lamps.Count >= SceneLighting.MaxLamps)
        {
            Debug.WriteLine($"Слишком много ламп: максимум {SceneLighting.MaxLamps}.");
            return;
        }
        lamps.Add(new LampRuntime(definition, position, random));
    }

    public void Update(float seconds)
    {
        if (float.IsFinite(seconds) && seconds > 0f)
        {
            foreach (LampRuntime lamp in lamps)
                lamp.Update(seconds, random);
        }
        RefreshSoundSources();
    }

    private void RefreshSoundSources()
    {
        soundCount = 0;
        for (int i = 0; i < lamps.Count && soundCount < soundBuffer.Length; i++)
        {
            if (lamps[i].TryGetSoundSource(i, out LampSoundSource source))
                soundBuffer[soundCount++] = source;
        }
    }

    public void Apply(SceneLighting lighting)
    {
        int count = Math.Min(lamps.Count, buffer.Length);
        for (int i = 0; i < count; i++)
            buffer[i] = lamps[i].ToSceneLamp();
        lighting.SetLamps(buffer.AsSpan(0, count));
    }

    public void Clear()
    {
        lamps.Clear();
        soundCount = 0;
    }

    private sealed class LampRuntime
    {
        private readonly Vector3 position;
        private readonly Vector3 color;
        private readonly float intensity;
        private readonly float range;
        private readonly float innerAngle;
        private readonly float outerAngle;
        private readonly LampMode mode;
        private readonly float onMin;
        private readonly float onMax;
        private readonly float offMin;
        private readonly float offMax;
        private readonly float minBrightness;
        private readonly float maxBrightness;
        private readonly string? sound;
        private readonly float soundRange;
        private readonly float soundVolume;

        private bool isOn;
        private float brightness;
        private float timer;

        public LampRuntime(LampDefinition definition, Vector3 position, Random random)
        {
            this.position = position;
            color = definition.ResolveColor();
            intensity = definition.ResolveIntensity();
            range = definition.ResolveRange();
            innerAngle = definition.ResolveInnerAngle();
            outerAngle = definition.ResolveOuterAngle();
            mode = definition.ResolveMode();
            LampFlickerSettings flicker = definition.ResolveFlicker();
            onMin = flicker.OnMinSeconds!.Value;
            onMax = flicker.OnMaxSeconds!.Value;
            offMin = flicker.OffMinSeconds!.Value;
            offMax = flicker.OffMaxSeconds!.Value;
            minBrightness = flicker.MinBrightness!.Value;
            maxBrightness = flicker.MaxBrightness!.Value;
            sound = definition.Sound;
            soundRange = definition.ResolveSoundRange();
            soundVolume = definition.ResolveSoundVolume();

            switch (mode)
            {
                case LampMode.Steady:
                    isOn = true;
                    brightness = 1f;
                    timer = 0f;
                    break;
                case LampMode.Flicker:
                    isOn = true;
                    brightness = NextRange(random, minBrightness, maxBrightness);
                    timer = NextRange(random, onMin, onMax);
                    break;
                case LampMode.Broken:
                    isOn = false;
                    brightness = 0f;
                    timer = NextRange(random, offMin, offMax);
                    break;
            }
        }

        public void Update(float seconds, Random random)
        {
            if (mode == LampMode.Steady)
                return;

            timer -= seconds;
            int guard = 0;
            while (timer <= 0f && guard++ < 4)
            {
                if (isOn)
                {
                    isOn = false;
                    brightness = 0f;
                    timer += NextRange(random, offMin, offMax);
                }
                else
                {
                    isOn = true;
                    brightness = NextRange(random, minBrightness, maxBrightness);
                    timer += NextRange(random, onMin, onMax);
                }
            }
            if (timer <= 0f)
                timer = 0.001f;
        }

        public bool TryGetSoundSource(int index, out LampSoundSource source)
        {
            if (string.IsNullOrWhiteSpace(sound))
            {
                source = default;
                return false;
            }

            bool active = isOn && brightness > 0.001f;
            source = new LampSoundSource(index, sound, position, soundRange, soundVolume, active);
            return true;
        }

        public SceneLamp ToSceneLamp() => new(
            position, color, intensity, range, innerAngle, outerAngle, brightness);

        private static float NextRange(Random random, float min, float max) =>
            max <= min ? min : min + (max - min) * random.NextSingle();
    }
}
