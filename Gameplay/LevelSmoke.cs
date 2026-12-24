using Ars3D.Rendering; // SmokeEmitter
using Ars3D.Rendering.Weather;
using Microsoft.Xna.Framework; // Vector3
using System.Text.Json; // Чтение JSON
using System.Text.Json.Serialization; // Запрет неизвестных полей

namespace _3DLight.Gameplay; // Рядом с EventSystem

internal static class LevelSmoke // Превращает JSON в список источников
{
    private sealed class Entry // Одна запись файла
    {
        public LevelPoint? At { get; init; } // Координаты или имя Empty из Blender
        public float[]? Color { get; init; } // Необязательные поля берут значения SmokeEmitter
        public float? Height { get; init; }
        public float? Radius { get; init; }
        public float? Size { get; init; }
        public float? Speed { get; init; }
        public float? Wind { get; init; }
        public float? Density { get; init; }
    }

    public static List<SmokeEmitter> Load(Level level, string name)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Content", "Levels", name + ".smoke.json"); // Папка запуска игры
        if (!File.Exists(path)) // Уровень без дыма не ошибка
            return [];

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) // height в файле соответствует Height
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow // Опечатка в имени поля даст ошибку
        };
        Entry[] entries = JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(path), options) ?? [];
        var result = new List<SmokeEmitter>();
        var defaults = new SmokeEmitter(); // Источник значений по умолчанию
        for (int i = 0; i < entries.Length; i++)
        {
            Entry e = entries[i];
            string owner = $"{name}.smoke.json, запись {i + 1}"; // Подпись для понятной ошибки
            if (e.At is null)
                throw new InvalidDataException($"{owner}: нет поля at.");
            if (e.Color is not (null or [_, _, _]))
                throw new InvalidDataException($"{owner}: color должен содержать три числа.");

            result.Add(new SmokeEmitter
            {
                Position = e.At.Resolve(level, owner), // Тот же способ, что у событий
                Color = e.Color is [var r, var g, var b] ? new Vector3(r, g, b) : defaults.Color,
                Height = e.Height ?? defaults.Height, // ?? подставляет правое значение вместо null
                Radius = e.Radius ?? defaults.Radius,
                Size = e.Size ?? defaults.Size,
                Speed = e.Speed ?? defaults.Speed,
                Wind = e.Wind ?? defaults.Wind,
                Density = e.Density ?? defaults.Density
            });
        }
        return result;
    }
}
