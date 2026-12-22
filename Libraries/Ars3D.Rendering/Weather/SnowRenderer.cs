using Microsoft.Xna.Framework; // Матрицы и векторы
using Microsoft.Xna.Framework.Graphics; // Эффекты, вершины и графические состояния

namespace Ars3D.Rendering; // То же пространство имён, что у SceneRenderer

internal sealed class SnowRenderer // Вспомогательный рендер доступен внутри библиотеки
{ // Начало класса
    private const int Limit = 12000; // Верхняя граница количества снежинок
    private readonly VertexPositionTexture[] vertices = new VertexPositionTexture[Limit * 6]; // По шесть вершин на квадрат
    private readonly Effect effect; // Эффект принадлежит ContentManager
    private double elapsed; // Накопленное время симуляции

    public SnowSettings Settings { get; } = new(); // Независимые настройки текущей сцены

    public SnowRenderer(Effect effect) // Получаем уже загруженный эффект
    { // Начинаем подготовку статических данных
        this.effect = effect; // Запоминаем эффект для будущих кадров
        var random = new Random(421); // Одинаковый стартовый рисунок удобен при отладке
        Vector2[] corners = // Описываем два треугольника через смещения углов
        [ // Координаты от −1 до +1 задают половины размера
            new(-1, -1), new(1, -1), new(1, 1), // Первый треугольник
            new(-1, -1), new(1, 1), new(-1, 1) // Второй треугольник с общей диагональю
        ]; // Конец списка углов
        for (int i = 0; i < Limit; i++) // Генерируем весь запас частиц один раз
        { // Начало одного квадрата
            var seed = new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()); // Три случайных числа от 0 до 1
            for (int j = 0; j < 6; j++) // Перебираем шесть вершин
                vertices[i * 6 + j] = new VertexPositionTexture(seed, corners[j]); // Вместо обычных UV передаём угол квадрата
        } // Все вершины одной снежинки имеют одинаковый seed
    } // Геометрия готова

    public void Update(double seconds) // Игра передаёт длительность шага симуляции
    { // Начало обновления времени
        if (Settings.Enabled) // На выключенный эффект время не тратим
            elapsed += seconds; // Накопление не зависит от частоты отрисовки
    } // Конец обновления

    public void Draw(Matrix view, Matrix projection, SceneLighting lighting) // Принимаем те же матрицы и освещение, что и мир
    { // Начало прохода
        var s = Settings; // Короткое имя для настроек этой сцены
        int count = Math.Clamp(s.Count, 0, Limit); // Не читаем за границей массива
        if (!s.Enabled || count == 0 || s.Size <= 0) // Если видимого результата нет
            return; // Пропускаем графические команды
        var device = effect.GraphicsDevice; // Используем устройство, которому принадлежит эффект
        var p = effect.Parameters; // Доступ к параметрам SnowShader.fx
        int fps = Math.Clamp(s.AnimationFps, 1, 240); // Исключаем нулевой делитель
        float time = (float)(Math.Floor(elapsed * fps) / fps); // Округляем только движение снега, матрицы не округляем
        p["Time"].SetValue(time); // Отправляем время в секундах
        p["Eye"].SetValue(Matrix.Invert(view).Translation); // Из обратной матрицы вида получаем позицию камеры
        p["ViewProjection"].SetValue(view * projection); // В MonoGame сначала вид, затем проекция
        p["Pixel"].SetValue(new Vector2(1f / device.Viewport.Width, 1f / device.Viewport.Height)); // Размер пикселя пересчитываем после изменения окна
        p["Range"].SetValue(MathF.Max(1f, s.Range)); // Минимальная дальность защищает деление в шейдере
        p["Speed"].SetValue(s.Speed); // Передаём скорость падения
        p["Wind"].SetValue(s.Wind); // Передаём снос вдоль X
        p["Size"].SetValue(s.Size); // Задаём масштаб квадрата
        p["Brightness"].SetValue(s.Brightness); // Задаём яркость вне фонарика
        lighting.Apply(p); // Существующий метод передаёт параметры фонарика по совпадающим именам
        lighting.Fog.Apply(p); // Передаём активность и дальность тумана
        p["SnowZoneMin"].SetValue(lighting.SnowZoneMin); // Отправляем нижние углы и флаги на GPU
        p["SnowZoneMax"].SetValue(lighting.SnowZoneMax); // Отправляем верхние углы на GPU
        var blend = device.BlendState; // Запоминаем исходный режим смешивания
        var depth = device.DepthStencilState; // Запоминаем режим глубины
        var raster = device.RasterizerState; // Запоминаем отсечение граней
        try // Даже при исключении вернём графические состояния
        { // Начало временных изменений
            device.BlendState = BlendState.NonPremultiplied; // Альфа из SnowPS управляет смешиванием с фоном
            device.DepthStencilState = DepthStencilState.DepthRead; // Проверяем стены и пол, не записываем глубину снега
            device.RasterizerState = RasterizerState.CullNone; // Рисуем независимо от порядка обхода вершин
            effect.CurrentTechnique.Passes[0].Apply(); // Активируем пару SnowVS и SnowPS
            device.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, count * 2); // Передаём число треугольников, а не вершин
        } // Отрисовка завершена
        finally // Этот блок выполнится и при ошибке
        { // Начало восстановления
            device.BlendState = blend; // Возвращаем смешивание
            device.DepthStencilState = depth; // Возвращаем настройки глубины
            device.RasterizerState = raster; // Возвращаем отсечение граней
        } // Конец восстановления
    } // Конец Draw
} // Конец SnowRenderer
