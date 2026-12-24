using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;

namespace _3DLight.Gameplay;

public sealed class AudioSystem : IDisposable
{
    private readonly Dictionary<string, SoundEffect> effects =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, PositionalVoice> positionalVoices = [];
    private readonly List<int> staleVoiceKeys = [];

    private Song? music;

    [JsonInclude]
    public float MasterVolume { get; private set; } = 0.8f;

    [JsonInclude]
    public float MusicVolume { get; private set; } = 0.25f;

    [JsonInclude]
    public float EffectsVolume { get; private set; } = 0.65f;

    public static AudioSystem Load(string directory)
    {
        AudioSystem audio = ReadSettings(directory);

        try
        {
            audio.LoadEffects(directory);
            audio.StartMusic(directory);
            return audio;
        }
        catch (NoAudioHardwareException)
        {
            audio.Dispose();
            return audio;
        }
        catch
        {
            audio.Dispose();
            throw;
        }
    }

    public void SetMasterVolume(float value)
    {
        MasterVolume = Math.Clamp(value, 0f, 1f);
        ApplyMusicVolume();
    }

    public void SetMusicVolume(float value)
    {
        MusicVolume = Math.Clamp(value, 0f, 1f);
        ApplyMusicVolume();
    }

    public void SetEffectsVolume(float value)
    {
        EffectsVolume = Math.Clamp(value, 0f, 1f);
    }

    public void Play(string name)
        => Play(effects.GetValueOrDefault(name));

    // Пространственный звук: громкость падает с расстоянием, pan зависит от стороны от слушателя.
    public void PlayAt(string name, Vector3 position, Vector3 listenerPosition,
        Vector3 listenerRight, float range, float volumeScale = 1f)
    {
        SoundEffect? effect = effects.GetValueOrDefault(name);
        if (effect is null || !float.IsFinite(range) || range <= 0f)
            return;

        Vector3 delta = position - listenerPosition;
        float distance = delta.Length();
        if (distance >= range)
            return;

        float inner = range * 0.15f;
        float attenuation = distance <= inner
            ? 1f
            : MathF.Pow(1f - (distance - inner) / MathF.Max(0.001f, range - inner), 2f);

        float pan = 0f;
        if (distance > 0.001f && listenerRight.LengthSquared() > 0.001f)
            pan = Math.Clamp(Vector3.Dot(delta / distance, Vector3.Normalize(listenerRight)), -1f, 1f) * 0.75f;

        float volume = MasterVolume * EffectsVolume *
            Math.Clamp(volumeScale, 0f, 1f) * attenuation;
        if (volume > 0.001f)
            effect.Play(volume, pitch: 0f, pan: pan);
    }

    // Управляемые позиционные источники (лампы): голос играет, пока источник активен
    // и слушатель внутри радиуса; при выключении или уходе — останавливается.
    public void UpdatePositionalSounds(ReadOnlySpan<LampSoundSource> sources,
        Vector3 listenerPosition, Vector3 listenerRight)
    {
        foreach (PositionalVoice voice in positionalVoices.Values)
            voice.Seen = false;

        for (int i = 0; i < sources.Length; i++)
        {
            LampSoundSource source = sources[i];
            if (string.IsNullOrWhiteSpace(source.Name))
                continue;

            bool audible = source.Active && float.IsFinite(source.Range) && source.Range > 0f;
            float volume = 0f;
            float pan = 0f;
            if (audible)
            {
                Vector3 delta = source.Position - listenerPosition;
                float distance = delta.Length();
                if (distance >= source.Range)
                {
                    audible = false;
                }
                else
                {
                    float inner = source.Range * 0.15f;
                    float attenuation = distance <= inner
                        ? 1f
                        : MathF.Pow(1f - (distance - inner) / MathF.Max(0.001f, source.Range - inner), 2f);
                    volume = MasterVolume * EffectsVolume *
                        Math.Clamp(source.Volume, 0f, 1f) * attenuation;
                    if (volume <= 0.001f)
                        audible = false;
                    else if (distance > 0.001f && listenerRight.LengthSquared() > 0.001f)
                        pan = Math.Clamp(Vector3.Dot(delta / distance, Vector3.Normalize(listenerRight)), -1f, 1f) * 0.75f;
                }
            }

            if (!positionalVoices.TryGetValue(source.Index, out PositionalVoice? voice))
            {
                if (!audible)
                    continue;
                SoundEffect? effect = effects.GetValueOrDefault(source.Name);
                if (effect is null)
                    continue;
                voice = new PositionalVoice
                {
                    Name = source.Name,
                    Instance = effect.CreateInstance()
                };
                voice.Instance.IsLooped = true;
                positionalVoices.Add(source.Index, voice);
            }
            else if (!string.Equals(voice.Name, source.Name, StringComparison.OrdinalIgnoreCase))
            {
                voice.Instance.Stop();
                voice.Dispose();
                SoundEffect? effect = effects.GetValueOrDefault(source.Name);
                if (effect is null)
                {
                    positionalVoices.Remove(source.Index);
                    continue;
                }
                voice = new PositionalVoice
                {
                    Name = source.Name,
                    Instance = effect.CreateInstance()
                };
                voice.Instance.IsLooped = true;
                positionalVoices[source.Index] = voice;
            }

            voice.Seen = true;
            if (!audible)
            {
                if (voice.Instance.State != SoundState.Stopped)
                    voice.Instance.Stop();
                continue;
            }

            voice.Instance.Volume = volume;
            voice.Instance.Pan = pan;
            if (voice.Instance.State != SoundState.Playing)
                voice.Instance.Play();
        }

        staleVoiceKeys.Clear();
        foreach ((int key, PositionalVoice voice) in positionalVoices)
        {
            if (!voice.Seen)
                staleVoiceKeys.Add(key);
        }
        foreach (int key in staleVoiceKeys)
        {
            PositionalVoice voice = positionalVoices[key];
            voice.Instance.Stop();
            voice.Dispose();
            positionalVoices.Remove(key);
        }
    }

    public void StopPositionalSounds()
    {
        foreach (PositionalVoice voice in positionalVoices.Values)
        {
            voice.Instance.Stop();
            voice.Dispose();
        }
        positionalVoices.Clear();
    }

    internal void PlayFootstep(string prefix, int variant)
        => Play(FindFootstep(prefix, variant) ??
            FindFootstep("step_default", variant) ??
            FindFootstep("step_asphalt", variant));

    private SoundEffect? FindFootstep(string prefix, int variant)
    {
        if (effects.TryGetValue($"{prefix}_{variant}", out SoundEffect? selected))
            return selected;

        int alternateVariant = variant == 1 ? 2 : 1;
        if (effects.TryGetValue($"{prefix}_{alternateVariant}", out SoundEffect? alternate))
            return alternate;

        return effects.GetValueOrDefault(prefix);
    }

    private void Play(SoundEffect? effect)
    {
        float volume = MasterVolume * EffectsVolume;
        if (volume > 0f)
            effect?.Play(volume, pitch: 0f, pan: 0f);
    }

    private void LoadEffects(string directory)
    {
        foreach (string path in Directory.EnumerateFiles(directory, "step_*.mp3"))
            effects.Add(Path.GetFileNameWithoutExtension(path), Mp3Footstep.Load(path));

        foreach (string path in Directory.EnumerateFiles(directory, "*.wav"))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (name.Equals("music", StringComparison.OrdinalIgnoreCase) || effects.ContainsKey(name))
                continue;

            effects.Add(name, LoadWave(path));
        }
    }

    private void StartMusic(string directory)
    {
        string path = Path.GetFullPath(Path.Combine(directory, "Surveillance.ogg"));

        music = Song.FromUri("Surveillance", new Uri(path));
        MediaPlayer.IsRepeating = true;
        ApplyMusicVolume();
        MediaPlayer.Play(music);
    }

    private void ApplyMusicVolume()
    {
        MediaPlayer.Volume = MasterVolume * MusicVolume;
    }


    private static SoundEffect LoadWave(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return SoundEffect.FromStream(stream);
    }

    private static AudioSystem ReadSettings(string directory)
    {
        string path = Path.Combine(directory, "audio.json");
        if (!File.Exists(path))
            return new AudioSystem();

        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        return JsonSerializer.Deserialize<AudioSystem>(
            File.ReadAllText(path), options) ?? new AudioSystem();
    }

    public void Dispose()
    {
        StopPositionalSounds();
        if (music is not null)
        {
            MediaPlayer.Stop();
            music.Dispose();
            music = null;
        }

        foreach (SoundEffect effect in effects.Values)
            effect.Dispose();

        effects.Clear();
    }

    private sealed class PositionalVoice : IDisposable
    {
        public SoundEffectInstance Instance = null!;
        public string Name = "";
        public bool Seen;

        public void Dispose() => Instance.Dispose();
    }
}
