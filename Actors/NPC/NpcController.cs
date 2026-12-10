using Ars3D.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Collections;
using System.Collections.Frozen;

namespace _3DLight.Npcs;

internal sealed class NpcController : IDisposable
{
    private readonly CharacterPhysicsComponent physics;
    private readonly CharacterAnimationComponent animation = new(modelScale: 1f);
    private readonly NpcBrain brain;
    private readonly NpcSkin skin;
    private readonly float visualYaw;
    private const float DetectionRange = 12f;
    private const float RunDistance = 4f;
    private const float AttackCooldown = 0.85f;
    private readonly AttackComponent? attack;
    private float attackCooldownRemaining;
    private readonly StatsComponent? stats;
    public int? Health => stats?.Health;
    public bool IsDead => stats?.IsDead == true;

    public NpcDefinition Definition { get; }
    public CapsuleShape Capsule => new(physics.Position, physics.Radius, physics.Height);
    public bool ReachedDestination { get; private set; }

    public NpcController(NpcDefinition definition, NpcSkin skin)
    {
        Definition = definition;
        if (definition.MaxHealth is int maxHealth)
            stats = new StatsComponent(maxHealth);
        this.skin = skin;
        brain = new NpcBrain(definition.Speed);
        physics = new CharacterPhysicsComponent(Vector3.Zero, definition.Radius, definition.Height, gravity: -28f);
        visualYaw = MathHelper.ToRadians(skin.VisualYawDegrees);
        if (definition.ChasesPlayer)
            attack = new AttackComponent(damage: 10, range: 1.15f, hitTimeNormalized: 0.5f);
    }


    public void LoadContent(GraphicsDevice graphics, Texture2D fallbackTexture, Effect effect)
    {
        animation.LoadContent(
            graphics, skin.Model, skin.IdleClip, fallbackTexture, effect,
            targetHeight: Definition.Height);

        if (animation.GetClipDuration(skin.IdleClip) <= 0f ||
            animation.GetClipDuration(skin.WalkClip) <= 0f)
        {
            throw new InvalidDataException(
                $"Для NPC '{Definition.Id}' нужны клипы ожидания и ходьбы.");
        }

        if (attack is not null)
        {
            float attackDuration = animation.GetClipDuration(skin.AttackClip!);
            if (animation.GetClipDuration(skin.RunClip!) <= 0f || attackDuration <= 0f)
                throw new InvalidDataException($"У NPC '{Definition.Id}' нужны клипы бега и атаки.");

            attack.SetDuration(attackDuration);
        }

        if (skin.DeathClip is { } deathClip && animation.GetClipDuration(deathClip) <= 0f)
            throw new InvalidDataException($"У NPC '{Definition.Id}' deathClip должен иметь положительную длительность.");

        if (skin.TalkClip is { } talkClip &&
            animation.GetClipDuration(talkClip) <= 0f)
        {
            throw new InvalidDataException(
                $"У NPC '{Definition.Id}' talkClip должен иметь положительную длительность.");
        }
    }

    public void TakeDamage(int damage)
    {
        stats?.TakeDamage(damage);
        if (IsDead)
            attack?.Cancel();
    }

    public Vector3 DialogueAnchor => Capsule.Feet + Vector3.Up * (Capsule.Height + 0.18f);

    public void BeginDialogue() => animation.Restart(skin.TalkClip ?? skin.IdleClip, loop: true);
    public void UpdateDialogue(float seconds) => animation.Update(seconds);
    public void EndDialogue() => animation.Play(skin.IdleClip, loop: true);

    public void SpawnAt(Vector3 position)
    {
        physics.SpawnAt(position);
        ReachedDestination = false;
        attack?.Cancel();
        attackCooldownRemaining = 0f;
        animation.RotationY = visualYaw;
        animation.Restart(skin.IdleClip, loop: true);
    }

    public void Update(Level level, NpcOrder order, float seconds, ReadOnlySpan<CapsuleShape> obstacles)
    {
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
        Vector3 before = physics.Position;
        NpcIntent intent = brain.Tick(before, order, seconds);
        ReachedDestination = intent.ReachedDestination;

        physics.Move(level, intent.Movement, seconds, obstacles);
        Vector3 actual = physics.Position - before;
        actual.Y = 0f;
        bool walking = intent.Movement != Vector3.Zero && actual.LengthSquared() > 0.000001f;
        if (walking)
            animation.RotationY = MathF.Atan2(actual.X, actual.Z) + visualYaw;
        string clip = skin.IdleClip;
        if (walking)
            clip = order.Kind == NpcOrderKind.RunTo ? skin.RunClip! : skin.WalkClip;
        animation.Play(clip, loop: true);
        animation.Update(seconds);
    }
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


    public void Draw(Matrix view, Matrix projection, SceneLighting lighting, SceneRenderQueue queue) =>
        animation.Draw(physics.Position, view, projection, lighting, queue);

    public void Dispose() => animation.Dispose();
}