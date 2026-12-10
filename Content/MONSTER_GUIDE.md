# MonsterPSX в Ars3D — модель, анимации, HP и бой

Монстр `MonsterPSX` из архива TheWrapper V2 появляется на `gas_station`. Он ждёт, если игрок дальше 12 единиц, бежит до дистанции 4, затем подходит шагом. На дистанции до 1,15 начинает выпад. В середине клипа удар наносит 10 HP, если игрок ещё в радиусе и между персонажами свободная линия. После клипа монстр ждёт 0,85 секунды до следующего удара. Погоня направлена прямо на игрока, движение ограничивает физика уровня. У MonsterPSX 100 HP. Он получает урон от ближнего удара и выстрела, при 0 HP проигрывает падение, а при спавне восстанавливает здоровье.

Все изменения ниже уже есть в Ars3D. Для ещё одного NPC с готовой моделью достаточно настроить запись уровня по шагу 3. Если нужно подключить новый FBX, начни с шагов 1–2.

## 1. Импортировать все клипы из FBX

**Было.** В [AssimpModelImporter.cs](../Tools/ModelCompiler/AssimpModelImporter.cs) каждый элемент `clips` выбирал `scene.Animations[0]` из указанного FBX.

**Стало.** Флаг `importEmbeddedClips` вызывает импорт всех анимаций из основного FBX с их исходными именами. Словарь `clips` продолжает подключать отдельные FBX.

**Добавить.** В [Program.cs](../Tools/ModelCompiler/Program.cs) внутри `ModelEntry` добавь свойство. В `CompileManifestEntry` передай его четвёртым аргументом в `AssimpModelImporter.Import`.

~~~csharp
public bool ImportEmbeddedClips { get; set; }

// В CompileManifestEntry
ModelData model = AssimpModelImporter.Import(
    sourcePath, modelEntry.Clips, manifestDirectory, modelEntry.ImportEmbeddedClips);
~~~

В `AssimpModelImporter.Import` добавь параметр `bool importEmbeddedClips = false` после `manifestDirectory`. Вставь перед `AddAnimationClips(...)`.

~~~csharp
if (importEmbeddedClips)
{
    foreach (Animation animation in sourceScene.Animations)
        model.Clips.Add(ConvertClip(animation.Name, animation, nodeIndices));
}
~~~

Замени метод `ConvertClip` двумя перегрузками. Обе используют один и тот же код копирования ключей.

~~~csharp
private static ClipData ConvertClip(
    string clipName,
    Scene scene,
    Dictionary<string, int> nodeIndices)
{
    if (scene.AnimationCount == 0)
    {
        throw new InvalidDataException(
            $"Файл клипа '{clipName}' не содержит анимацию.");
    }

    return ConvertClip(clipName, scene.Animations[0], nodeIndices);
}

private static ClipData ConvertClip(
    string clipName,
    Animation sourceAnimation,
    Dictionary<string, int> nodeIndices)
{
    var clip = new ClipData
    {
        Name = clipName,
        Duration = sourceAnimation.DurationInTicks,
        TicksPerSecond = sourceAnimation.TicksPerSecond > 0
            ? sourceAnimation.TicksPerSecond
            : 25
    };

    foreach (NodeAnimationChannel sourceChannel in sourceAnimation.NodeAnimationChannels)
    {
        if (!nodeIndices.TryGetValue(sourceChannel.NodeName, out int nodeIndex))
            continue;

        clip.Channels.Add(new ChannelData
        {
            Node = nodeIndex,
            Positions = sourceChannel.PositionKeys
                .Select(key => new AssetVectorKey(key.Time, key.Value))
                .ToArray(),
            Rotations = sourceChannel.RotationKeys
                .Select(key => new AssetQuaternionKey(key.Time, key.Value))
                .ToArray(),
            Scales = sourceChannel.ScalingKeys
                .Select(key => new AssetVectorKey(key.Time, key.Value))
                .ToArray()
        });
    }

    return clip;
}
~~~

## 2. Положить модель и текстуру

**Добавить файлы.**

- `MonsterPSX.fbx` → `Content/Assets/Monster/MonsterPSX.fbx`
- `MonsterPSX_Diffuse.png` → `Content/Assets/npc_monster_psx/MonsterPSX_Diffuse.png`

`MonsterPSX.blend` нужен для правок в Blender. При сборке [3DLight.csproj](../3DLight.csproj) компилирует FBX и копирует PNG из папок `Content/Assets/npc_*`.

**Добавить код.** В массив `models` файла [Assets/models.json](../Assets/models.json) вставь объект. Между объектами нужна запятая.

~~~json
{
  "name": "npc_monster_psx",
  "source": "../Content/Assets/Monster/MonsterPSX.fbx",
  "output": "../Content/Models/npc_monster_psx.3dmodel",
  "importEmbeddedClips": true
}
~~~

## 3. Настроить спавн, анимации и HP

**Было.** `NpcDefinition` принимал режим `patrol` с двумя или более точками маршрута. Скин задавал ожидание, ходьбу и опциональный разговор.

**Стало.** `chasePlayer` берёт одну точку `spawn` и требует клипы бега и атаки. Положительное целое `maxHealth` включает получение урона для любого NPC. Скин может задавать клип смерти и точку остановки внутри него.

**Добавить код.** В `NpcSkin` добавь свойства клипов. Значение `DeathEndNormalized = 1f` соответствует концу полного клипа. [NpcConfiguration.cs](../Actors/NPC/NpcConfiguration.cs)

~~~csharp
public string? RunClip { get; init; }
public string? AttackClip { get; init; }
public string? DeathClip { get; init; }
public float DeathEndNormalized { get; init; } = 1f;
~~~

В `NpcDefinition` добавь следующие члены.

~~~csharp
public bool ChasesPlayer => Behavior == "chasePlayer";
public NpcWaypoint? Spawn { get; init; }
public int? MaxHealth { get; init; }
~~~

В `NpcDefinition.Validate()` замени условие `Behavior != "patrol"` на `Behavior is not ("patrol" or "chasePlayer")` и укажи оба режима в сообщении исключения. Замени проверку `Route` в конце метода.

~~~csharp
if (ChasesPlayer && Spawn is null)
    throw new InvalidDataException($"У NPC '{Id}' укажи spawn.");
if (!ChasesPlayer &&
    (Route is not { Length: >= 2 } || Array.Exists(Route, point => point is null)))
    throw new InvalidDataException($"У NPC '{Id}' route должен содержать хотя бы две заполненные точки.");
if (MaxHealth is <= 0)
    throw new InvalidDataException($"У NPC '{Id}' maxHealth должен быть больше нуля.");
~~~

В `NpcConfiguration.Validate()` замени вызов `actor.Validate();` следующим блоком.

~~~csharp
actor.Validate();
if (actor.ChasesPlayer)
{
    NpcSkin skin = Skins[actor.Skin];
    if (string.IsNullOrWhiteSpace(skin.RunClip) || string.IsNullOrWhiteSpace(skin.AttackClip))
        throw new InvalidDataException($"У NPC '{actor.Id}' укажи runClip и attackClip в skin.");
}
~~~

В `NpcConfiguration.Validate()` внутри цикла по скинам добавь проверку диапазона.

~~~csharp
if (!float.IsFinite(skin.DeathEndNormalized) || skin.DeathEndNormalized is <= 0f or > 1f)
    throw new InvalidDataException($"У skin '{id}' deathEndNormalized должен быть больше 0 и не больше 1.");
~~~

Добавь запись в объект `skins`. Между записями нужна запятая. [gas_station.npcs.json](Levels/gas_station.npcs.json)

~~~json
"MonsterPSX": {
  "model": "npc_monster_psx",
  "idleClip": "MonsterPSX_Rig|Idle_Watchful",
  "walkClip": "MonsterPSX_Rig|Walk_Nervous",
  "runClip": "MonsterPSX_Rig|Run_Frantic",
  "attackClip": "MonsterPSX_Rig|Attack_Lunge",
  "deathClip": "MonsterPSX_Rig|WallSlam_Recover",
  "deathEndNormalized": 0.33333334
}
~~~

В конец массива `actors` добавь объект.

~~~json
{
  "id": "MonsterPSX",
  "skin": "MonsterPSX",
  "behavior": "chasePlayer",
  "maxHealth": 100,
  "speed": 1.9,
  "radius": 0.35,
  "height": 1.78,
  "spawn": { "marker": "MegaMosterSpawn" }
}
~~~

Для переноса спавна в Blender передвинь существующий Empty `MegaMosterSpawn` и переэкспортируй уровень. Имя в `spawn.marker` должно совпадать с именем Empty.

| Клип в FBX | Воспроизведение |
| --- | --- |
| `MonsterPSX_Rig\|Idle_Watchful` | Ожидание |
| `MonsterPSX_Rig\|Walk_Nervous` | Преследование шагом вблизи |
| `MonsterPSX_Rig\|Run_Frantic` | Преследование бегом с дистанции больше 4 и до 12 единиц |
| `MonsterPSX_Rig\|Attack_Lunge` | Выпад в радиусе 1,15 единицы |
| `MonsterPSX_Rig\|Scream.lol` | Импортирован и доступен для отдельного действия |
| `MonsterPSX_Rig\|WallSlam_Recover` | Первая треть проигрывается при 0 HP. Последняя поза падения сохраняется до спавна |

## 4. Подключить здоровье, бег и анимации в контроллере

**Было.** `NpcBrain` возвращал перемещение со скоростью ходьбы, а контроллер выбирал `Idle` или `Walk`.

**Стало.** `RunTo` удваивает скорость. Контроллер выбирает клип по фактическому движению, проигрывает выпад один раз за атаку и после смертельного урона переключается на анимацию смерти.

**Добавить HP.** В `StatsComponent` добавь `ResetHealth()`. В `NpcController` добавь поле, свойства и метод. [StatsComponent.cs](../Component/StatsComponent.cs) · [NpcController.cs](../Actors/NPC/NpcController.cs)

~~~csharp
// В StatsComponent
public void ResetHealth() => Health = MaxHealth;

// В NpcController
private readonly StatsComponent? stats;
public int? Health => stats?.Health;
public bool IsDead => stats?.IsDead == true;

public void TakeDamage(int damage)
{
    stats?.TakeDamage(damage);
    if (IsDead)
        attack?.Cancel();
}
~~~

В конструкторе `NpcController` после `Definition = definition;` создай компонент, если задано максимальное HP. В `SpawnAt()` после `physics.SpawnAt(position);` добавь `stats?.ResetHealth();`.

~~~csharp
if (definition.MaxHealth is int maxHealth)
    stats = new StatsComponent(maxHealth);
~~~

**Добавить код.** В [NpcContracts.cs](../Actors/NPC/NpcContracts.cs) добавь `RunTo` после `GoTo`. В [NpcBrain.cs](../Actors/NPC/NpcBrain.cs) рядом с остальными константами добавь `private const float RunSpeedMultiplier = 2f;`. В `Tick` допиши `case NpcOrderKind.RunTo:` сразу после `case NpcOrderKind.GoTo:`. Вместо `float step = MathF.Min(speed * seconds, distance);` вставь.

~~~csharp
float moveSpeed = order.Kind == NpcOrderKind.RunTo ? speed * RunSpeedMultiplier : speed;
float step = MathF.Min(moveSpeed * seconds, distance);
~~_

В [NpcController.cs](../Actors/NPC/NpcController.cs) добавь `using System.Collections.Frozen;` и поля рядом с полями класса.

~~~csharp
private const float DetectionRange = 12f;
private const float RunDistance = 4f;
private const float AttackCooldown = 0.85f;
private readonly AttackComponent? attack;
private float attackCooldownRemaining;
~~~

В конце конструктора создай компонент для режима погони.

~~~csharp
if (definition.ChasesPlayer)
    attack = new AttackComponent(damage: 10, range: 1.15f, hitTimeNormalized: 0.5f);
~~~

В конец `LoadContent` добавь проверку клипов бега, атаки и смерти. В `SpawnAt` после сброса `ReachedDestination` добавь `attack?.Cancel();` и `attackCooldownRemaining = 0f;`.

~~~csharp
if (attack is not null)
{
    float attackDuration = animation.GetClipDuration(skin.AttackClip!);
    if (animation.GetClipDuration(skin.RunClip!) <= 0f || attackDuration <= 0f)
        throw new InvalidDataException($"У NPC '{Definition.Id}' нужны клипы бега и атаки.");

    attack.SetDuration(attackDuration);
}

if (skin.DeathClip is { } deathClip && animation.GetClipDuration(deathClip) <= 0f)
    throw new InvalidDataException($"У NPC '{Definition.Id}' deathClip должен иметь положительную длительность.");
~~~

В начало `Update()` добавь ветку для 0 HP. `PlaySegment` продолжает клип при повторном вызове с теми же аргументами, а `loop: false` удерживает позу на конце отрезка. NPC без клипа смерти использует `Idle`. Модель и капсула остаются на месте до спавна.

~~~csharp
if (IsDead)
{
    ReachedDestination = false;
    physics.Move(level, Vector3.Zero, seconds, obstacles);
    if (skin.DeathClip is { } deathClip)
        animation.PlaySegment("Death", deathClip, 0f, skin.DeathEndNormalized, loop: false);
    else
        animation.Play(skin.IdleClip, loop: true);
    animation.Update(seconds);
    return;
}
~~~

В оставшейся части `Update()` замени строку выбора клипа.

~~~csharp
string clip = skin.IdleClip;
if (walking)
    clip = order.Kind == NpcOrderKind.RunTo ? skin.RunClip! : skin.WalkClip;
animation.Play(clip, loop: true);
~~~

Перед `Draw` вставь методы погони и проверки препятствия на линии удара.

~~~csharp
public int UpdateChase(Level level, CapsuleShape player, bool playerAlive,
    float seconds, ReadOnlySpan<CapsuleShape> obstacles)
{
    if (IsDead)
    {
        Update(level, new NpcOrder(NpcOrderKind.Wait, default), seconds, obstacles);
        return 0;
    }

    AttackComponent strike = attack!;
    attackCooldownRemaining = MathF.Max(0f, attackCooldownRemaining - seconds);

    Vector3 offset = player.Feet - physics.Position;
    float distanceSquared = offset.LengthSquared();
    bool inAttackRange = distanceSquared <= strike.Range * strike.Range;

    if (!strike.IsAttacking && playerAlive && inAttackRange &&
        physics.IsGrounded && attackCooldownRemaining == 0f &&
        HasClearStrike(level, player) && strike.TryStart())
    {
        if (offset.X != 0f || offset.Z != 0f)
            animation.RotationY = MathF.Atan2(offset.X, offset.Z) + visualYaw;
        animation.Restart(skin.AttackClip!, loop: false);
    }

    if (strike.IsAttacking)
    {
        physics.Move(level, Vector3.Zero, seconds, obstacles);
        animation.Update(seconds);
        strike.Update(seconds);
        if (!strike.IsAttacking)
            attackCooldownRemaining = AttackCooldown;

        return strike.ShouldDealDamage && playerAlive &&
            Vector3.DistanceSquared(physics.Position, player.Feet) <= strike.Range * strike.Range &&
            HasClearStrike(level, player)
            ? strike.Damage
            : 0;
    }

    NpcOrderKind kind = NpcOrderKind.Wait;
    if (playerAlive && !inAttackRange && distanceSquared <= DetectionRange * DetectionRange)
        kind = distanceSquared > RunDistance * RunDistance ? NpcOrderKind.RunTo : NpcOrderKind.GoTo;
    Update(level, new NpcOrder(kind, player.Feet), seconds, obstacles);
    return 0;
}

private bool HasClearStrike(Level level, CapsuleShape player)
{
    Vector3 origin = physics.Position + Vector3.Up * (physics.Height * 0.5f);
    Vector3 offset = player.Feet + Vector3.Up * (player.Height * 0.5f) - origin;
    float distance = offset.Length();
    return distance <= 0.001f ||
        level.IsInteractionVisible(new Ray(origin, offset / distance), distance, FrozenSet<int>.Empty);
}
~~~

## 5. Вызвать поведение в игровом мире

**Было.** `NpcSystem` назначал всем NPC маршрут. `GameplayWorld` передавал в систему капсулу игрока.

**Стало.** Система выбирает команду по режиму NPC и применяет урон к игроку через `Player.TakeDamage`. Монстр пользуется общей физикой NPC и возвращается на свой спавн при сбросе маршрутов.

**Добавить код.** В [NpcSystem.cs](../Actors/NPC/NpcSystem.cs) добавь `using _3DLight.Gameplay;`. В первом цикле `ResetRoutes` после получения `NpcDefinition definition` вставь.

~~~csharp
if (definition.ChasesPlayer)
{
    spawns[i] = definition.Spawn!.Resolve(level, definition.Id);
    continue;
}
~~~

В `NpcSystem.Update` замени параметр `CapsuleShape player` на `Player player`. Замени `obstacles[0] = player;` двумя строками.

~~~csharp
CapsuleShape playerCapsule = new(player.Position, player.CollisionRadius, GameplayCharacters.CharacterCollisionHeight);
obstacles[0] = playerCapsule;
~~~

Внутри цикла `Update` замени две строки получения команды и вызова `actor.Update` следующим блоком.

~~~csharp
if (actor.Definition.ChasesPlayer)
{
    int damage = actor.UpdateChase(level, playerCapsule, !player.IsDead, seconds, obstacles);
    if (damage > 0)
        player.TakeDamage(damage);
}
else
{
    NpcOrder order = director.Update(actor.Definition.Id, seconds, actor.ReachedDestination);
    actor.Update(level, order, seconds, obstacles);
}
~~~

В [GameplayWorld.cs](../Gameplay/World/GameplayWorld.cs) замени вызов.

| Было | Стало |
| --- | --- |
| `Npcs.Update(Level, seconds, CharacterCapsule(Player.Position), CharacterCapsule(Skeleton.Position));` | `Npcs.Update(Level, seconds, Player, CharacterCapsule(Skeleton.Position));` |

## 6. Подключить получение урона от игрока

**Было.** Оружие и ближний бой игрока проверяли попадание по скелету.

**Стало.** В выбор цели также входят живые NPC с заданным `maxHealth`. Ближний удар выбирает одну ближайшую цель в радиусе и учитывает препятствия. Выстрел сравнивает дистанции до целей и до геометрии уровня.

**Добавить код для ближнего боя.** Открой список актёров в `NpcSystem` и замени `ApplyPlayerAttack()` в `GameplayWorld`. В `NpcTalkTarget` замени `GetHitDistance()`, чтобы NPC при 0 HP перестал быть целью для разговора. [NpcSystem.cs](../Actors/NPC/NpcSystem.cs) · [GameplayWorld.cs](../Gameplay/World/GameplayWorld.cs) · [NpcDialogue.cs](../Actors/NPC/NpcDialogue.cs)

~~~csharp
// В NpcSystem
public IReadOnlyList<NpcController> Actors => actors;

// В NpcTalkTarget
public float? GetHitDistance(Ray ray) => actor.IsDead ? null : ray.Intersects(actor.Capsule.Bounds);
~~~

~~~csharp
private void ApplyPlayerAttack()
{
    if (!Player.AttackShouldDealDamage)
        return;

    Vector3 feet = Player.Position;
    Vector3 origin = feet + Vector3.Up * (GameplayCharacters.CharacterCollisionHeight * 0.5f);
    float nearestDistanceSquared = Player.AttackRange * Player.AttackRange;
    bool hitSkeleton = !Skeleton.IsDead && IsReachable(CharacterCapsule(Skeleton.Position));
    NpcController? target = null;

    foreach (NpcController npc in Npcs.Actors)
    {
        if (npc.Health is > 0 && IsReachable(npc.Capsule))
            target = npc;
    }

    if (target is not null)
        target.TakeDamage(Player.AttackDamage);
    else if (hitSkeleton)
        Skeleton.TakeDamage(Player.AttackDamage);

    bool IsReachable(CapsuleShape capsule)
    {
        float distanceSquared = Vector3.DistanceSquared(feet, capsule.Feet);
        if (distanceSquared > nearestDistanceSquared ||
            !Level.ItemCollision.HasLineOfSight(origin, capsule.Feet + Vector3.Up * (capsule.Height * 0.5f)))
            return false;

        nearestDistanceSquared = distanceSquared;
        return true;
    }
}
~~~

**Добавить код для выстрела.** В `WeaponRaycast.cs` добавь `using _3DLight.Npcs;`, обнови запись `WeaponHit` и замени `Cast()`. [WeaponRaycast.cs](../Gameplay/WeaponRaycast.cs)

~~~csharp
internal readonly record struct WeaponHit(Vector3 Position, bool HitTarget, NpcController? Npc = null);

// Внутри WeaponRaycast
public static WeaponHit Cast(Level level, Vector3 origin, Vector3 direction,
    float range, BoundingBox? skeletonBounds, IReadOnlyList<NpcController>? npcs = null)
{
    if (direction.LengthSquared() <= 0.00000001f || range <= 0f)
        return new(origin, false);
    direction.Normalize();
    float distance = range;
    bool targetHit = false;
    if (level.ItemWorld.SweepSphere(ItemMath.ToLibrary(origin),
            ItemMath.ToLibrary(direction * range), 0.005f, ItemMath.ToLibrary(direction), out var wall))
        distance = range * wall.Fraction;
    Ray ray = new(origin, direction);
    if (skeletonBounds is { } bounds && ray.Intersects(bounds) is { } targetDistance &&
        targetDistance < distance)
    {
        distance = targetDistance;
        targetHit = true;
    }
    NpcController? hitNpc = null;
    if (npcs is not null)
    {
        foreach (NpcController npc in npcs)
        {
            if (npc.Health is not > 0 || ray.Intersects(npc.Capsule.Bounds) is not { } npcDistance ||
                npcDistance >= distance)
                continue;

            distance = npcDistance;
            hitNpc = npc;
        }
    }

    return new(origin + direction * distance, targetHit || hitNpc is not null, hitNpc);
}
~~~

В `PlayerWeaponSystem.cs` добавь `using _3DLight.Npcs;` и замени методы от `Update()` до `TraceShot()` включительно. Урон наносится цели, в которую попал луч из дула. [PlayerWeaponSystem.cs](../Gameplay/PlayerWeaponSystem.cs)

~~~csharp
public void Update(float seconds, ItemInteraction inventory, FirstPersonCamera camera,
    Level level, Player player, Skeleton skeleton, IReadOnlyList<NpcController> npcs,
    bool firePressed, bool reloadPressed)
{
    traceRemaining = Math.Max(0f, traceRemaining - seconds);
    WorldItem? held = player.IsDead ? null : inventory.HeldItem;
    foreach (WorldItem item in inventory.Items)
        item.Weapon?.Update(seconds, item == held);

    if (held?.Weapon is not { } weapon)
        return;
    if (reloadPressed && weapon.TryReload())
        audio?.Play("reload");
    if (firePressed && weapon.TryFire())
        Fire(weapon, inventory, camera, level, skeleton, npcs);
}

private void Fire(WeaponState weapon, ItemInteraction inventory, FirstPersonCamera camera,
    Level level, Skeleton skeleton, IReadOnlyList<NpcController> npcs)
{
    audio?.Play("shot");

    var pose = inventory.GetHeldPose(camera.Position, camera.Forward);
    Vector3 muzzle = GetMuzzlePosition(weapon, pose);
    (shotOrigin, WeaponHit shot) = TraceShot(level, camera, muzzle, weapon.Definition.Range, skeleton, npcs);
    shotEnd = shot.Position;
    hitTarget = shot.HitTarget;
    traceRemaining = TraceDuration;
    if (shot.Npc is { } npc)
        npc.TakeDamage(weapon.Definition.Damage);
    else if (hitTarget)
        skeleton.TakeDamage(weapon.Definition.Damage);
}

private static (Vector3 Origin, WeaponHit Hit) TraceShot(
    Level level, FirstPersonCamera camera, Vector3 muzzle, float range, Skeleton skeleton,
    IReadOnlyList<NpcController> npcs)
{
    if (!level.ItemCollision.HasLineOfSight(camera.Position, muzzle))
    {
        Vector3 toMuzzle = muzzle - camera.Position;
        WeaponHit obstruction = WeaponRaycast.Cast(level, camera.Position, toMuzzle, toMuzzle.Length(), null);
        return (obstruction.Position, obstruction);
    }

    BoundingBox? target = skeleton.IsDead ? null : GetTargetBounds(skeleton.Position);
    // Луч камеры выбирает цель, а выстрел идёт к ней от дула.
    WeaponHit aim = WeaponRaycast.Cast(level, camera.Position, camera.Forward, range, target, npcs);
    Vector3 direction = aim.Position - muzzle;
    float shotRange = Math.Min(direction.Length() + 0.02f, range);
    return (muzzle, WeaponRaycast.Cast(level, muzzle, direction, shotRange, target, npcs));
}
~~~

В `GameplayWorld.UpdateSimulation()` передай список NPC в существующий вызов. [GameplayWorld.cs](../Gameplay/World/GameplayWorld.cs)

~~~csharp
Weapons.Update(seconds, Items, Camera, Level, Player, Skeleton, Npcs.Actors,
    weaponEquipped && input.AttackPressed && !input.SuppressInteraction,
    input.ReloadPressed && !input.SuppressInteraction);
~~~

Для любого NPC в `Content/Levels/<имя_уровня>.npcs.json` добавь `"maxHealth": 100` в его запись в `actors`. Это включает ближний и огнестрельный урон и для патрульного NPC. Для другого источника урона используй `npc.TakeDamage(damage)`.

## 7. Проверить в игре

~~~powershell
dotnet run --project .\3DLight.csproj
~~~

1. В логе сборки найди `6 clips` рядом с `npc_monster_psx`. На заправке монстр появляется в позиции маркера `MegaMosterSpawn`.
2. Проверь ожидание, бег до дистанции 4 и переход на шаг. При выпаде `PLAYER HP` уменьшается на 10, если игрок остаётся в радиусе и между персонажами свободная линия.
3. Нанеси MonsterPSX четыре ближних удара по 25. В новом раунде проверь попадание из оружия на открытой линии и блокировку выстрела стеной. Урон выстрела берётся из настроек оружия.
4. При 0 HP монстр один раз проигрывает первую треть `WallSlam_Recover` до начала подъёма и сохраняет позу падения. При сбросе раунда он возвращается на спавн со 100 HP.
