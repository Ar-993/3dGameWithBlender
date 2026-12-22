#include "ShaderPlatform.fxh" // Подключаем профили шейдеров проекта для DesktopGL
#include "SceneFog.fxh" // Используем ту же формулу тумана, что и для моделей

float4x4 ViewProjection; // Общая матрица вида и перспективы
float3 Eye; // Мировая позиция камеры
float2 Pixel; // Обратные ширина и высота текущего кадра
float Time; // Время после округления до шага анимации
float Range; // Половина стороны куба вокруг камеры
float Speed; // Скорость падения
float Wind; // Скорость горизонтального дрейфа
float Size; // Масштаб экранного квадрата
float Brightness; // Яркость вне луча
float3 FlashlightPosition; // Положение линзы в мире
float3 FlashlightDirection; // Единичный вектор из линзы к цели
float FlashlightIntensity; // Ноль при выключенном фонарике
float FlashlightRange; // Дальность луча
float FlashlightConeAngle; // Косинус угла на границе луча

float4 SnowZoneMin[8]; // Нижние границы и признак включения W
float4 SnowZoneMax[8]; // Верхние границы в том же порядке


struct SnowVertex // Данные от вершинного этапа к пиксельному
{ // Начало структуры
    float4 Position : SV_POSITION; // Положение угла квадрата после проекции
    float2 LightAlpha : TEXCOORD0; // X хранит яркость, Y хранит непрозрачность
}; // Конец структуры

SnowVertex SnowVS(float3 seed : POSITION0, float2 corner : TEXCOORD0) // Берём случайную точку и знаки угла
{ // Начало расчёта вершины
    SnowVertex o; // Сюда запишем результат
    float side = 2.0 * Range; // Куб тянется на Range в обе стороны от камеры
    float phase = seed.z * 6.2831853; // Индивидуальная начальная фаза покачивания в радианах
    float fall = Speed * (0.75 + 0.5 * seed.x); // Разброс скорости от 75 до 125 процентов
    float sway = 0.18 * sin(Time * 1.6 + phase); // Небольшое колебание по горизонтали
    float3 drift = float3(Wind * Time + sway, -fall * Time, 0); // Отрицательный Y направляет снег вниз
    float3 local = (frac(seed + (drift - Eye) / side + 0.5) - 0.5) * side; // Выбираем ближайшую к камере копию частицы
    float3 world = Eye + local; // Возвращаем точку в мировые координаты
    float d = length(local); // Расстояние до камеры
    float fade = 1.0 - smoothstep(Range * 0.75, Range, d); // Скрываем перенос на краях куба
    fade *= smoothstep(0.3, 0.9, d); // Убираем слишком близкие снежинки у лица
    fade *= 1.0 - CalculateFogAmount(d); // Учитываем туман один раз, после тумана основной сцены
    [unroll] // Просим компилятор развернуть короткий цикл
    for (int i = 0; i < 8; ++i) // Проверяем каждую зону
    { // Начинаем проверку центра снежинки
        float3 aboveMin = step(SnowZoneMin[i].xyz, world); // По каждой оси получаем 1, если координата не ниже минимума
        float3 belowMax = step(world, SnowZoneMax[i].xyz); // Проверяем верхние границы по тем же осям
        float3 axes = aboveMin * belowMax; // Для каждой оси должны выполниться обе проверки
        float mask = axes.x * axes.y * axes.z * SnowZoneMin[i].w; // Единица только внутри активной коробки по всем осям
        fade *= 1.0 - mask; // Обнуляем видимость и не возвращаем её на следующих итерациях
    } // Дальше оставляем расчёт фонарика из основного гайда
    float3 roomMin = float3(0.0, 0.0, -14.0); // Пример минимальных X, Y, Z комнаты
    float3 roomMax = float3(7.0, 5.0, -8.0); // Пример максимальных X, Y, Z комнаты
    float3 inside = step(roomMin, world) * step(world, roomMax); // Компонента равна единице, если точка между границами по этой оси
    fade *= 1.0 - inside.x * inside.y * inside.z; // Прячем частицу только при совпадении всех трёх осей
    float3 ray = world - FlashlightPosition; // Направление от фонарика к снежинке
    float dist = max(length(ray), 0.001); // Не делим на ноль в центре линзы
    float alignment = dot(ray / dist, FlashlightDirection); // Единица означает попадание на ось луча
    float cone = smoothstep(FlashlightConeAngle, FlashlightConeAngle + 0.04, alignment); // Мягкая граница конуса
    float attenuation = saturate(1.0 - dist / max(FlashlightRange, 0.001)); // Ограничиваем вклад дальностью луча
    float light = Brightness + FlashlightIntensity * cone * attenuation * attenuation; // Подсвечиваем частицы в луче
    float pixels = 1.0 + floor(3.99 * saturate(1.0 - d / Range)); // Четыре ступени размера от 1 до 4 пикселей
    o.Position = mul(float4(world, 1.0), ViewProjection); // Проецируем центр, сохраняя глубину сцены
    o.Position.xy += corner * Pixel * pixels * Size * o.Position.w; // Раздвигаем углы в экранных координатах с поправкой на перспективу
    o.LightAlpha = float2(light, fade * (0.45 + seed.y * 0.5)); // Различаем прозрачность частиц
    return o; // Передаём вершину растеризатору
} // Конец вершинного этапа

float4 SnowPS(SnowVertex input) : COLOR0 // Вычисляем цвет пикселя внутри квадрата
{ // Начало пиксельного этапа
    float3 tint = float3(0.77, 0.88, 1.0); // Холодный оттенок снега
    return float4(saturate(tint * input.LightAlpha.x), input.LightAlpha.y); // Возвращаем RGB и отдельную альфу без предварительного умножения
} // Конец пиксельного этапа

technique Snow // Единственная техника эффекта
{ // Начало списка проходов
    pass P0 // Один проход рисует все квадраты
    { // Связываем обе программы
        VertexShader = compile VS_SHADERMODEL SnowVS(); // Вычисляем движение и экранные координаты
        PixelShader = compile PS_SHADERMODEL SnowPS(); // Окрашиваем квадрат
    } // Завершаем проход
}; // Завершаем технику
