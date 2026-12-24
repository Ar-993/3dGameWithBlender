using _3DLight.Interaction;
using _3DLight.Items;
using _3DLight.Models;
using Items;
using Ars3D.ModelFormat;
using Ars3D.Rendering;
using Levels.Doors;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace _3DLight;

// Фасад уровня. Сам ничего не считает: собирает менеджеры, загружает модель
// и раздаёт вызовы. Логика живёт в соседних файлах этой папки:
//   LevelGeometry      — платформы, треугольники, индекс, двери, базовые свипы капсулы;
//   CharacterMover     — движение персонажа (скольжение, ступени, пол);
//   ItemCollision      — запросы физики предметов;
//   LevelInteractions  — интерактивные объекты и их видимость;
//   LevelVisuals       — модель, декали, маркеры;
//   LevelDebugRenderer — отрисовка коллайдеров.
public sealed class Level : IDisposable
{
    private const string DefaultTexturePath = "Assets/level.fbm/palette_0";

    private readonly LevelVisuals visuals = new();
    private readonly LevelLamps lamps = new();
    private readonly Vector4[] snowMin = new Vector4[8]; // Запоминаем минимумы для восьми зон уровня
    private readonly Vector4[] snowMax = new Vector4[8]; // Запоминаем максимумы в том же порядке

    private readonly CharacterMover mover;
    private readonly LevelDebugRenderer debugRenderer;
    private LevelItemWorld? itemWorld;

    internal LevelGeometry Geometry { get; } = new();
    internal ItemCollision ItemCollision { get; }
    internal LevelInteractions Interactions { get; }

    // Адаптер для библиотеки Ars3D.Items: переводит её векторы и вызывает ItemCollision.
    internal LevelItemWorld ItemWorld => itemWorld ??= new LevelItemWorld(ItemCollision);

    public Level()
    {
        mover = new CharacterMover(Geometry);
        ItemCollision = new ItemCollision(Geometry);
        Interactions = new LevelInteractions(Geometry);
        debugRenderer = new LevelDebugRenderer(Geometry);
    }

    public ReadOnlySpan<LampSoundSource> LampSounds => lamps.SoundSources;

    // ---------- Загрузка ----------

    public void LoadContent(ContentManager content, string modelName, string texturePath = DefaultTexturePath)
    {
        LoadModel(content, modelName, texturePath, modelBytes: null);
    }

    // Горячая перезагрузка: модель приходит байтами из LevelHotReload.
    public void ReloadContent(
        ContentManager content,
        byte[] modelBytes,
        string modelName,
        string texturePath = DefaultTexturePath)
    {
        LoadModel(content, modelName, texturePath, modelBytes);
    }

    private void LoadModel(ContentManager content, string modelName, string texturePath, byte[]? modelBytes)
    {
        GraphicsDevice graphicsDevice = GetGraphicsDevice(content);
        debugRenderer.EnsureEffect(graphicsDevice);

        Texture2D texture = content.Load<Texture2D>(texturePath);
        Effect toonEffect = content.Load<Effect>("ToonShader");
        DoorDefinition[] doors = DoorDefinition.Load(modelName);
        string textureDirectory = ModelPaths.TextureDirectory(modelName);

        CompiledModel replacement = modelBytes is null
            ? ModelAssetLoader.Load(graphicsDevice, ModelPaths.ModelFile(modelName), texture, toonEffect, textureDirectory)
            : ModelAssetLoader.LoadFromBytes(graphicsDevice, modelBytes, texture, toonEffect, textureDirectory);

        // Сначала строим всё новое; старая модель освобождается, только если сборка удалась.
        LevelDecals? replacementDecals = null;
        try
        {
            replacementDecals = LevelDecals.Load(graphicsDevice, toonEffect, modelName,
                replacement.Data, replacement.Hierarchy);
            InitializeGeometry(replacement.Data, replacement.Hierarchy, doors);
            lamps.Rebuild(Geometry, replacement.Data, modelName);
        }
        catch
        {
            replacementDecals?.Dispose();
            replacement.Dispose();
            throw;
        }

        visuals.Replace(replacement, replacementDecals); // Модель должна быть активна до поиска маркеров

        Array.Clear(snowMin); // Сбрасываем активность старых зон при перезагрузке
        Array.Clear(snowMax); // Очищаем прежние границы
        for (int i = 0; i < snowMin.Length; i++) // Проверяем восемь возможных пар
        { // Начинаем проверку одной коробки
            string prefix = $"NoSnow_{i + 1}_"; // Индекс 0 в C# соответствует номеру 1 в Blender
            bool hasA = TryGetMarkerPosition(prefix + "A", out Vector3 a); // Получаем первый угол в мире игры
            bool hasB = TryGetMarkerPosition(prefix + "B", out Vector3 b); // Получаем второй угол
            if (!hasA && !hasB) continue; // Номер свободен, пропускаем его
            Vector3 size = Vector3.Max(a, b) - Vector3.Min(a, b); // Измеряем ширину, высоту и глубину
            if (!hasA || !hasB || size.X < 0.01f || size.Y < 0.01f || size.Z < 0.01f) // Неполная пара или плоская коробка
            { // Ошибочная зона не должна останавливать загрузку
                System.Diagnostics.Debug.WriteLine($"Проверь углы {prefix}A и {prefix}B"); // Предупреждение в окне вывода Debug
                continue; // Оставляем W равным нулю
            } // Переходим к обработке корректной пары
            snowMin[i] = new Vector4(Vector3.Min(a, b), 1f); // Берём меньшее значение по каждой оси и включаем зону
            snowMax[i] = new Vector4(Vector3.Max(a, b), 0f); // Берём большее значение по каждой оси
        } // Все координаты готовы до первого кадра
    }

    private static GraphicsDevice GetGraphicsDevice(ContentManager content)
    {
        var service = (IGraphicsDeviceService?)content.ServiceProvider.GetService(typeof(IGraphicsDeviceService));
        return service?.GraphicsDevice ?? throw new InvalidOperationException("GraphicsDevice unavailable.");
    }

    // Строит коллизии и интерактивные объекты по данным модели (тесты вызывают без графики).
    internal void InitializeGeometry(
        ModelData data,
        ModelHierarchy hierarchy,
        IReadOnlyList<DoorDefinition> doors)
    {
        LevelDoors builtDoors = Geometry.Rebuild(data, hierarchy, doors);
        Interactions.Reset(builtDoors.Interactables);
    }

    public void Dispose()
    {
        lamps.Clear();
        visuals.Dispose();
        debugRenderer.Dispose();
        Geometry.Clear();
        ItemCollision.Clear();
        Interactions.Clear();
        itemWorld = null;
    }

    // ---------- Мир ----------

    public bool TryGetMarkerPosition(string markerName, out Vector3 position) =>
        visuals.TryGetMarkerPosition(markerName, out position);

    internal void UpdateDoors(float seconds, ReadOnlySpan<CapsuleShape> occupants) =>
        Geometry.UpdateDoors(seconds, occupants);

    internal IEnumerable<IInteractable> Interactables => Interactions.All;

    internal bool IsInteractionVisible(Ray ray, float distance, IReadOnlySet<int> ignoredMeshes) =>
        Interactions.IsVisible(ray, distance, ignoredMeshes);

    public Vector3 ResolveCameraPosition(
        Vector3 target,
        Vector3 desiredPosition,
        float cameraRadius,
        float minimumDistance)
    {
        return Geometry.ResolveCameraPosition(target, desiredPosition, cameraRadius, minimumDistance);
    }

    // ---------- Персонажи ----------

    public Vector3 MoveCharacter(
        Vector3 position,
        Vector3 movement,
        float radius,
        float height,
        LevelPlatform? currentPlatform,
        ref float verticalVelocity,
        out LevelPlatform? groundPlatform)
    {
        return MoveCharacter(position, movement, radius, height, currentPlatform,
            ref verticalVelocity, out groundPlatform, obstacles: []);
    }

    // obstacles — капсулы других персонажей, которых нельзя проходить насквозь.
    internal Vector3 MoveCharacter(
        Vector3 position,
        Vector3 movement,
        float radius,
        float height,
        LevelPlatform? currentPlatform,
        ref float verticalVelocity,
        out LevelPlatform? groundPlatform,
        ReadOnlySpan<CapsuleShape> obstacles)
    {
        return mover.Move(position, movement, radius, height, currentPlatform,
            ref verticalVelocity, out groundPlatform, obstacles);
    }

    // ---------- Отрисовка ----------

    public void UpdateLamps(float seconds) => lamps.Update(seconds);

    public void Draw(Matrix view, Matrix projection, SceneLighting lighting, SceneRenderQueue? renderQueue = null)
    {
        Matrix[]? doorTransforms = Geometry.Doors?.LocalTransforms;
        lamps.Apply(lighting);
        snowMin.CopyTo(lighting.SnowZoneMin, 0); // Копируем минимумы и флаги без создания массива
        snowMax.CopyTo(lighting.SnowZoneMax, 0); // Копируем соответствующие максимумы
        visuals.Draw(doorTransforms, view, projection, lighting, renderQueue);
    }

    // Отладочный режим: рисует коллизии уровня, капсулы персонажей и коллайдеры предметов.
    internal void DrawColliders(
        Matrix view,
        Matrix projection,
        BoundingBox playerBounds,
        BoundingBox skeletonBounds,
        ReadOnlySpan<CapsuleShape> npcCapsules,
        IReadOnlyList<WorldItem> items)
    {
        debugRenderer.Draw(view, projection, playerBounds, skeletonBounds, npcCapsules, items);
    }
}