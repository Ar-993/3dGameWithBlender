# Задание. Свет ламп не должен проходить сквозь стены

Пошаговое решение для ветки shader2.0 с новой системой ламп (`LevelLamps`, `lamps.json`) и кешем параметров шейдера. В игре оно ещё не подключено, шаги выполняешь ты.

Меняются три файла. Находи строки «Было» и заменяй их на «Стало». Старые строки, которые нужно сохранить, уже включены в «Стало».

| Файл | Что добавляем |
|---|---|
| [ToonShader.fx](ToonShader.fx) | Проверку «точка внутри комнаты лампы?» |
| [SceneLighting.cs](../Libraries/Ars3D.Rendering/Lighting/SceneLighting.cs) | Передачу комнат в шейдер |
| [LevelLamps.cs](../Levels/Level/LevelLamps.cs) | Поиск стен вокруг лампы при загрузке |

## Условие

Встань снаружи у глухой правой стены магазина. На асфальте лежит яркое пятно от ламп, которые висят внутри. Такие же полосы есть вокруг туалета. Убери их, но не меняй освещение внутри и под навесом.

## Почему свет проходит сквозь стены

Посмотри на функцию `CeilingLight` в ToonShader.fx. Для каждого пикселя она проверяет три вещи: далеко ли лампа (`falloff`), попадает ли точка в конус (`cone`) и повёрнута ли к лампе поверхность (`diffuse`). Вопроса «нет ли между нами стены» там нет.

Конус лампы расширяется на 38° в каждую сторону (`outerAngle` в lamps.json). Если лампа висит близко к стене, у пола круг света оказывается уже на улице.

## Идея

При загрузке уровня C# пускает от каждой лампы четыре луча: влево, вправо, назад и вперёд. Они находят стены, и получается прямоугольник комнаты. Шейдер обнуляет вклад лампы для точек снаружи.

~~~text
        вид сверху

   +-------------------+
   |         ^         |
   |         |         |   * пятно на улице:
   | <---- лампа ----> |     точка вне прямоугольника,
   |         |         |     вклад лампы равен 0
   |         v         |
   +-------------------+
~~~

## Что здесь кешируется

Чтобы понять, куда вставлять код, посмотри, как часто меняется каждое значение.

| Что | Как часто меняется | Где живёт |
|---|---|---|
| Стены вокруг лампы | Только при загрузке уровня | Поле `room` в `LampRuntime`. Это наш собственный кеш |
| Яркость мигающей лампы | Каждый кадр | `LampRuntime.brightness` |
| Лампы, камера, туман в шейдере | Один раз за проход | `EffectParameterCache.ApplyShared` |
| Матрица, текстура, `IsLamp` | У каждой модели | `EffectParameterCache.ApplyPerMesh` |

`EffectParameterCache` лежит в [SceneRenderQueue.cs](../Libraries/Ars3D.Rendering/Models/SceneRenderQueue.cs). Он один раз находит параметры шейдера по имени и не отправляет повторно то, что не изменилось. Раньше свет отправлялся для каждой модели, теперь один раз за проход.

Отсюда два вывода:

- Комнаты одинаковы для всех моделей, поэтому их место в `SceneLighting.Apply`. Его вызывает `ApplyShared`.
- **SceneRenderQueue.cs менять не нужно.** Новый массив попадёт в шейдер вместе с остальными данными ламп.

---

## Шаг 1. Объяви комнаты в шейдере

Открой [ToonShader.fx](ToonShader.fx).

**Было**

~~~hlsl
float4 LampParams[25]; // x = 1/range^2, y = cos(outer), z = cos(inner)
~~~

**Стало**

~~~hlsl
float4 LampParams[25]; // x = 1/range^2, y = cos(outer), z = cos(inner)
float4 LampRooms[25]; // Стены вокруг лампы: x = minX, y = minZ, z = maxX, w = maxZ
~~~

**Зачем.** `float4` хранит четыре числа, ровно столько нужно для прямоугольника. Комната номер `i` относится к лампе номер `i`. Высота не нужна, потому что лампы светят только вниз.

## Шаг 2. Проверь точку в цикле

Тот же файл, функция `CeilingLight`.

**Было**

~~~hlsl
        float strength = LampColors[i].a * Lamps[i].w;
        total += LampColors[i].rgb * (diffuse * falloff * falloff * cone * strength);
~~~

**Стало**

~~~hlsl
        float strength = LampColors[i].a * Lamps[i].w;
        // По каждой оси получаем 1, если точка между двумя стенами, иначе 0.
        float2 inRoom = step(LampRooms[i].xy, position.xz) * step(position.xz, LampRooms[i].zw);
        strength *= inRoom.x * inRoom.y; // Точка за стеной: сила этой лампы становится 0
        total += LampColors[i].rgb * (diffuse * falloff * falloff * cone * strength);
~~~

**Зачем.** `step(a, x)` даёт 1, если x не меньше a, иначе 0. Это «если» без if.

Подставим числа. Стены магазина по X стоят примерно на −2.9 и 12.6.

| Точка | `step(-2.9, x)` | `step(x, 12.6)` | Итог |
|---|---|---|---|
| Пол внутри, x = 10 | 1 | 1 | 1, свет прежний |
| Асфальт, x = 14 | 1 | 0 | 0, лампа не светит |

`position.xz` берёт сразу две координаты, поэтому одна строка проверяет обе оси. Умножение `inRoom.x * inRoom.y` работает как логическое «и».

Цикл с `IsLamp` ниже не трогай. Он красит саму лампу, а не пол.

## Шаг 3. Передай комнаты в шейдер

Открой [SceneLighting.cs](../Libraries/Ars3D.Rendering/Lighting/SceneLighting.cs). Здесь четыре замены.

### 3.1. Новое поле в описании лампы, самый конец файла

**Было**

~~~csharp
    float OuterAngle,
    float Brightness);
~~~

**Стало**

~~~csharp
    float OuterAngle,
    float Brightness,
    Vector4 Room); // Стены вокруг лампы: minX, minZ, maxX, maxZ
~~~

**Зачем.** `SceneLamp` переносит данные лампы из уровня в рендер. Теперь вместе с позицией едет и комната.

### 3.2. Массив для шейдера

**Было**

~~~csharp
    private readonly Vector4[] lampParams = new Vector4[MaxLamps];
~~~

**Стало**

~~~csharp
    private readonly Vector4[] lampParams = new Vector4[MaxLamps];
    // x = minX, y = minZ, z = maxX, w = maxZ комнаты, в которой висит лампа.
    private readonly Vector4[] lampRooms = new Vector4[MaxLamps];
~~~

**Зачем.** Шейдер принимает лампы отдельными массивами. Комнаты кладём в такой же. Он создаётся один раз и не выделяет память каждый кадр.

### 3.3. Заполнение, метод SetLamps

**Было**

~~~csharp
            lamps[i] = new Vector4(lamp.Position, brightness);
~~~

**Стало**

~~~csharp
            lamps[i] = new Vector4(lamp.Position, brightness);
            lampRooms[i] = lamp.Room; // Тот же номер i, что у самой лампы
~~~

**Зачем.** Номера ламп и комнат должны совпадать, поэтому пишем их в одном цикле. Обнулять хвост массива не нужно: у пустых ламп яркость и так равна 0.

### 3.4. Отправка, метод Apply

**Было**

~~~csharp
        parameters["LampParams"]?.SetValue(lampParams);
~~~

**Стало**

~~~csharp
        parameters["LampParams"]?.SetValue(lampParams);
        parameters["LampRooms"]?.SetValue(lampRooms); // Имя совпадает с именем в шейдере
~~~

**Зачем.** Без этой строки в шейдере остались бы нули и все лампы погасли бы.

После этого шага проект временно не собирается: `SceneLamp` требует комнату, а `LevelLamps` её ещё не передаёт. Это исправит шаг 4.

## Шаг 4. Найди стены

Открой [LevelLamps.cs](../Levels/Level/LevelLamps.cs). Сначала научим лампу хранить комнату, потом найдём её.

### 4.1. Поле в классе LampRuntime

**Было**

~~~csharp
        private readonly Vector3 position;
        private readonly Vector3 color;
~~~

**Стало**

~~~csharp
        private readonly Vector3 position;
        private readonly Vector4 room; // Найденные стены, хранятся всё время жизни лампы
        private readonly Vector3 color;
~~~

### 4.2. Конструктор LampRuntime

**Было**

~~~csharp
        public LampRuntime(LampDefinition definition, Vector3 position, Random random)
        {
            this.position = position;
~~~

**Стало**

~~~csharp
        public LampRuntime(LampDefinition definition, Vector3 position, Vector4 room, Random random)
        {
            this.position = position;
            this.room = room;
~~~

### 4.3. Метод ToSceneLamp

**Было**

~~~csharp
            position, color, intensity, range, innerAngle, outerAngle, brightness);
~~~

**Стало**

~~~csharp
            position, color, intensity, range, innerAngle, outerAngle, brightness, room);
~~~

**Зачем.** `ToSceneLamp` вызывается каждый кадр, потому что лампы мигают. Комната при этом только копируется из поля, а лучи заново не пускаются. В этом и состоит кеширование: дорогую работу делаем один раз, а результат храним.

### 4.4. Первый вызов Add, метод Rebuild

**Было**

~~~csharp
            Add(definition, (platform.Bounds.Min + platform.Bounds.Max) * 0.5f);
~~~

**Стало**

~~~csharp
            Add(geometry, definition, (platform.Bounds.Min + platform.Bounds.Max) * 0.5f);
~~~

### 4.5. Второй вызов Add, чуть ниже

**Было**

~~~csharp
                Add(definition, definition.ResolvePosition());
~~~

**Стало**

~~~csharp
                Add(geometry, definition, definition.ResolvePosition());
~~~

**Зачем.** Для поиска стен нужна геометрия уровня. `Rebuild` её уже получает, осталось передать дальше. Первый вызов добавляет лампы из модели, второй добавляет лампы, у которых в JSON указан `position`.

### 4.6. Заголовок метода Add

**Было**

~~~csharp
    private void Add(LampDefinition definition, Vector3 position)
    {
~~~

**Стало**

~~~csharp
    private void Add(LevelGeometry geometry, LampDefinition definition, Vector3 position)
    {
~~~

### 4.7. Конец метода Add и два новых метода

**Было**

~~~csharp
        lamps.Add(new LampRuntime(definition, position, random));
    }
~~~

**Стало**

~~~csharp
        Vector4 room = FindRoom(geometry, position); // Один раз при загрузке, а не каждый кадр
        lamps.Add(new LampRuntime(definition, position, room, random));
    }

    // Возвращает границы комнаты в плане: minX, minZ, maxX, maxZ.
    private static Vector4 FindRoom(LevelGeometry geometry, Vector3 lamp)
    {
        Vector3 start = lamp + Vector3.Down * 0.2f; // Чуть ниже панели, но выше полок и окон
        float left = DistanceToWall(geometry, start, Vector3.Left); // До стены в сторону -X
        float right = DistanceToWall(geometry, start, Vector3.Right); // В сторону +X
        float back = DistanceToWall(geometry, start, Vector3.Forward); // Forward в MonoGame смотрит в -Z
        float front = DistanceToWall(geometry, start, Vector3.Backward); // Backward смотрит в +Z

        // Хотя бы с одной стороны стены нет: лампа под навесом. Свет не ограничиваем.
        if (float.IsInfinity(left + right + back + front))
            return new Vector4(-100000f, -100000f, 100000f, 100000f);

        const float skin = 0.05f; // Запас, чтобы сама стена изнутри осталась освещённой
        return new Vector4(lamp.X - left - skin, lamp.Z - back - skin,
            lamp.X + right + skin, lamp.Z + front + skin);
    }

    // Пускает тонкий луч по коллизиям уровня. Бесконечность означает, что стены рядом нет.
    private static float DistanceToWall(LevelGeometry geometry, Vector3 start, Vector3 direction)
    {
        const float reach = 25f; // Больше самого длинного помещения заправки
        const float radius = 0.005f; // Почти точка
        var probe = new CapsuleShape(start - Vector3.Up * radius, radius, radius * 2f); // Запрос коллизий принимает капсулу
        return geometry.CastCapsule(probe, direction * reach, out var hit)
            ? reach * hit.Fraction // Fraction: доля пройденного пути от 0 до 1
            : float.PositiveInfinity;
    }
~~~

**Зачем так**

- **Луч начинается на 0.2 ниже лампы.** На этой высоте он проходит над полками и окнами и попадает именно в стену.
- **Навес.** Там хотя бы один луч не находит стену ближе 25 единиц. Такая лампа получает огромный прямоугольник, и её свет не меняется.
- **`skin = 0.05`.** Без запаса точки на самой стене оказались бы ровно на границе. Из-за погрешности часть пикселей потемнела бы пятнами.
- **Кеш не устаревает.** `Level.LoadModel` вызывает `Rebuild` после построения геометрии. При горячей перезагрузке уровня стены найдутся заново.

---

## Собери и проверь

Запускай из корня Ars3D.

~~~powershell
dotnet build 3DLight.csproj
~~~

~~~powershell
dotnet run --project 3DLight.csproj
~~~

1. Обойди магазин справа. Асфальт у глухой стены должен быть тёмным.
2. Обойди туалет. Полос света у стен быть не должно.
3. Зайди внутрь. Освещение должно остаться прежним, мигающая лампа должна мигать.
4. Встань под навес. Пятна от ламп должны остаться на месте.

**Попробуй сам.** Временно замени последнюю строку `MainPS` на `return float4(CeilingLight(input.WorldPosition, N), 1);`. Останется только свет ламп, и границы комнат будут хорошо видны.

## Если что-то не работает

- **Ошибка сборки: у SceneLamp не хватает аргумента Room.** Не выполнен шаг 4.3.
- **Все лампы перестали освещать пол.** В шейдер пришли нули. Проверь шаги 3.3 и 3.4 и имя `LampRooms` в кавычках.
- **Ничего не изменилось.** Проверь шаг 2 и пересобери проект, чтобы шейдер скомпилировался заново.
- **Пятно снаружи осталось.** Лампа считается уличной. Поставь точку останова в `FindRoom` и посмотри, какое из четырёх расстояний равно бесконечности.
- **В комнате появилась резкая тень.** Луч попал в высокий предмет, а не в стену. Увеличь или уменьши отступ 0.2 в `FindRoom`.

## Ограничения

- Комната считается прямоугольником со стенами вдоль осей X и Z. Повёрнутое или Г-образное помещение так не описать.
- Мебель теней не отбрасывает. Через открытую дверь и окна свет ламп наружу тоже не выходит.
- Меняются только потолочные лампы. Лунный свет, слабый свет вокруг игрока и фонарик по-прежнему не знают о стенах. Для них нужны карты теней.

## Как отключить

Удали в шейдере строку `strength *= inRoom.x * inRoom.y;`. Лампы снова будут светить сквозь стены.
