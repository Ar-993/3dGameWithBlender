using _3DLight;
using _3DLight.Collision;
using _3DLight.Gameplay;
using _3DLight.Gameplay.World;
using _3DLight.Interaction;
using _3DLight.Items;
using _3DLight.Npcs;
using Ars3D.Rendering;
using Camera;
using Gameplay;
using Items;
using Levels.Doors;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace Gameplay.World;

// Владеет объектами игрового мира и задаёт порядок симуляции.
// Получает готовые действия из GameplayInput; отрисовкой занимается GameplayRenderer.
internal sealed class GameplayWorld : IDisposable
{
    private readonly GraphicsDevice graphicsDevice;
    private readonly ContentManager content;
    private readonly LevelSession levelSession;
    private ItemCatalog? itemCatalog;
    private bool disposed;

    public Player Player { get; } = GameplayCharacters.CreatePlayer();
    public Skeleton Skeleton { get; } = GameplayCharacters.CreateSkeleton();
    public FirstPersonCamera Camera { get; } = new();
    public DialogueSession Dialogue => worldInteraction.Dialogue;

    public Level Level => levelSession.Level;
    public string LevelVersion => levelSession.Version;
    private readonly WorldInteraction worldInteraction;
    public ItemInteraction Items => worldInteraction.Items;
    public InteractionSystem Interactions => worldInteraction.Interactions;
    public ProjectileSystem Projectiles { get; }
    public bool ShowCollisionDebug { get; private set; }
    private readonly AudioSystem? audio;
    private readonly WorldLighting worldLighting = new(LevelSession.ModelName);
    public SceneLighting Lighting => worldLighting.Lighting;
    private CapsuleShape[] doorOccupants = [];
    public NpcSystem Npcs { get; private set; } = null!;
    
    public PlayerWeaponSystem Weapons { get; private set; } = null!;
    public RoundTimer RoundTimer { get; } = new(60f);
    public FootstepSystem Footsteps { get; } = new();

    public GameplayWorld(GraphicsDevice graphicsDevice, ContentManager content, AudioSystem? audio = null)
    {
        this.graphicsDevice = graphicsDevice;
        this.content = content;
        this.audio = audio;
        levelSession = new LevelSession(content, Player, Skeleton);
        worldInteraction = new WorldInteraction(Level, Player, Camera, audio);
        Projectiles = new ProjectileSystem(new ShootingCube(
            position: new Vector3(70f, 2f, 5f),
            size: Vector3.One,
            fireRateSeconds: 1.5f));
        RoundTimer.Elapsed += ResetCharacters;
    }

    public void LoadContent()
    {
        levelSession.LoadContent();
        Skeleton.LoadContent(graphicsDevice, content);

        Texture2D fallbackTexture = content.Load<Texture2D>("Assets/Gun/T_PRP_Pistol_Colt_A_BaseColor");
        Effect toonEffect = content.Load<Effect>("ToonShader");
        Npcs = NpcSystem.Load(Level, LevelSession.ModelName, graphicsDevice, fallbackTexture, toonEffect, Dialogue);
        doorOccupants = new CapsuleShape[2 + Npcs.Capsules.Length];
        itemCatalog = ItemCatalog.Load(graphicsDevice, fallbackTexture, toonEffect);
        foreach (string id in itemCatalog.StartingItems)
            Items.StoreStartingItem(itemCatalog.Create(id, Player.Position));
        Weapons = new PlayerWeaponSystem(graphicsDevice, audio);
        ItemSpawner.SpawnConfigured(Level, itemCatalog, Items, Player.Position);
        Camera.UpdateMatrices(Player.Position, graphicsDevice.Viewport.AspectRatio);
        Footsteps.Reset(Player.Position);
        RoundTimer.Start();
    }

    

    public void Update(float seconds, GameplayInputFrame input)
    {
        Level.UpdateLamps(seconds);
        audio?.UpdatePositionalSounds(Level.LampSounds, Camera.Position, Camera.Right);
        if (Dialogue.IsOpen)
        {
            worldInteraction.UpdateDialogue(seconds, input);
            return;
        }
        levelSession.Update();
        worldInteraction.SelectSlot(input);
        bool weaponEquipped = Items.HeldItem?.Weapon is not null;
        UpdatePlayer(seconds, input, allowMelee: !weaponEquipped);
        worldInteraction.UpdateWorldInteraction(input, Npcs.TalkTargets);
        if (Dialogue.IsOpen)
            return;

        UpdateSimulation(seconds, input, weaponEquipped);
    }

    private void UpdateSimulation(float seconds, GameplayInputFrame input, bool weaponEquipped)
    {
        worldInteraction.UpdateDoors(seconds, CharacterCapsule(Player.Position),
            CharacterCapsule(Skeleton.Position),
            Npcs.Capsules);
        Skeleton.Update(Player, Level, seconds, Npcs.Capsules);
        Npcs.Update(Level, seconds, Player, CharacterCapsule(Skeleton.Position));
        worldLighting.UpdatePointPosition(Player.Position);
        Projectiles.Update(seconds, Player);
        worldInteraction.UpdateItems(seconds, input);
        Weapons.Update(seconds, Items, Camera, Level, Player, Skeleton, Npcs.Actors,
    weaponEquipped && input.AttackPressed && !input.SuppressInteraction,
    input.ReloadPressed && !input.SuppressInteraction);
        worldLighting.UpdateFlashlight(input.ToggleFlashlight, Items, Camera, Player.IsDead);
        ApplyDebugCommands(input);
        RoundTimer.Update(seconds);
    }
    private void ResetCharacters()
    {
        audio?.Play("roundend");
        levelSession.RespawnCharacters();
        Footsteps.Reset(Player.Position);
        Npcs.ResetRoutes(Level);
        RoundTimer.Start();
    }


    private static CapsuleShape CharacterCapsule(Vector3 feet) => new(feet,
    GameplayCharacters.CharacterCollisionRadius, GameplayCharacters.CharacterCollisionHeight);

    private void UpdatePlayer(float seconds, GameplayInputFrame input, bool allowMelee)
    {
        Camera.ApplyMouseDelta(input.LookDelta.X, input.LookDelta.Y);
        Player.Update(
            seconds,
            movement: input.Move,
            jumpPressed: input.JumpPressed,
            attackPressed: allowMelee && input.AttackPressed,
            cameraYaw: Camera.Yaw,
            level: Level,
            obstacles: Npcs.Capsules);
        Footsteps.Update(Player);
        ApplyPlayerAttack();
        Camera.UpdateMatrices(Player.Position, graphicsDevice.Viewport.AspectRatio);
    }
    private void ApplyDebugCommands(GameplayInputFrame input)
    {
        if (input.ToggleLighting)
            Lighting.Enabled = !Lighting.Enabled;
        if (input.ToggleColliders)
            ShowCollisionDebug = !ShowCollisionDebug;
    }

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
    public void SynchronizeInteraction(bool interactDown) => Items.SuppressInput(interactDown);

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        audio?.StopPositionalSounds();
        Dialogue.Close();
        Weapons?.Dispose();
        Npcs?.Dispose();
        itemCatalog?.Dispose();
        Skeleton.Dispose();
        levelSession.Dispose();
    }
}
