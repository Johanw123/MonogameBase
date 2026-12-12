using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

// Hero control and casting. A cast starts the cooldown, winds up (heroes keep moving; enemies
// stand still), then runs the behaviour with a fresh context, then schedules echo repeats.
public sealed partial class World
{
  public const float EchoDelay = 0.22f;
  public const float QueuedCastLifetime = 0.45f;
  private const float InputBuffer = 0.15f;

  private readonly List<CastContext> contextStack = new();
  private int contextDepth;

  private CastContext RentContext()
  {
    if (contextDepth == contextStack.Count) contextStack.Add(new CastContext());
    return contextStack[contextDepth++];
  }

  private void ReturnContext() => contextDepth--;

  /// <summary>
  /// A player's cast request (validated here; failures emit <see cref="SimEventType.CastFailed"/>).
  /// A ready ability interrupts a basic attack. Keep the latest request through another
  /// wind-up or the last few ticks of a dash or cooldown. Validate again on release.
  /// </summary>
  public void HeroCastCommand(Unit hero, int slot, Vector2 aim, int targetId)
  {
    var h = hero.Hero;
    if (h == null || hero.Dead || !hero.Active || (uint)slot >= SimConst.AbilitySlots || !MathX.IsFinite(aim)) return;
    if (h.Slots[slot] == null) return;
    if (h.Cooldowns[slot] > InputBuffer)
    {
      Fail(hero, h.Slots[slot].Def, CastFailReason.OnCooldown);
      return;
    }
    bool dashing = hero.ForcedIsDash && hero.ForcedTime > 0f;
    if (hero.IsStunned || (dashing && hero.ForcedTime > InputBuffer))
    {
      Fail(hero, h.Slots[slot].Def, CastFailReason.Disabled);
      return;
    }
    if (hero.CastSlot != null && hero.CastSlotIndex == 0 && slot != 0 && h.Cooldowns[slot] <= 0f)
      CancelCast(hero, refund: true);
    if (hero.CastSlot != null || h.Cooldowns[slot] > 0f || dashing)
    {
      h.HasQueued = true;
      h.QueuedSlot = slot;
      h.QueuedAim = aim;
      h.QueuedTarget = targetId;
      h.QueuedAge = 0f;
      return;
    }
    h.HasQueued = false;
    TryHeroCast(hero, slot, aim, targetId, report: true);
  }

  private void Fail(Unit u, AbilityDef def, CastFailReason reason) =>
    Emit(new SimEvent { Type = SimEventType.CastFailed, Source = u.Id, Def = def.Id, Sub = (byte)reason, Pos = u.Position });

  private bool TryHeroCast(Unit u, int slot, Vector2 aim, int targetId, bool report)
  {
    var h = u.Hero!;
    var s = h.Slots[slot];
    if (s == null) return false;
    var def = s.Def;
    if (h.Cooldowns[slot] > 0f)
    {
      if (report) Fail(u, def, CastFailReason.OnCooldown);
      return false;
    }
    if (u.IsStunned || (u.ForcedIsDash && u.ForcedTime > 0f))
    {
      if (report) Fail(u, def, CastFailReason.Disabled);
      return false;
    }
    if ((def.Tags & AbilityTags.Movement) != 0 && u.Has(StatusType.Root))
    {
      if (report) Fail(u, def, CastFailReason.Rooted);
      return false;
    }
    int resolvedTarget = 0;
    switch (def.Targeting)
    {
      case TargetingType.UnitEnemy:
      case TargetingType.UnitAlly:
      {
        bool hostile = def.Targeting == TargetingType.UnitEnemy;
        var target = ResolveUnitTarget(u, targetId, aim, hostile);
        // Ally-targeted casts fall back to the caster when no ally is near the aim point.
        if (target == null && !hostile) target = u;
        if (target == null)
        {
          if (report) Fail(u, def, CastFailReason.NoTarget);
          return false;
        }
        if (target != u && Vector2.Distance(u.Position, target.Position) - target.Radius > s.Range + 60f)
        {
          if (report) Fail(u, def, CastFailReason.OutOfRange);
          return false;
        }
        resolvedTarget = target.Id;
        aim = target.Position;
        break;
      }
      case TargetingType.Ground:
        aim = u.Position + MathX.ClampLength(aim - u.Position, s.Range);
        break;
      case TargetingType.Direction:
        if (Vector2.DistanceSquared(aim, u.Position) < 1f) aim = u.Position + u.Facing * 100f;
        break;
      case TargetingType.Self:
        aim = u.Position;
        break;
    }
    BeginCast(u, s, slot, aim, resolvedTarget);
    return true;
  }

  /// <summary>Explicit id if valid, else the nearest fitting unit to the aim point within the tolerance.</summary>
  public Unit? ResolveUnitTarget(Unit caster, int targetId, Vector2 aim, bool hostile)
  {
    if (targetId != 0)
    {
      var t = GetUnit(targetId);
      if (t != null && t.Targetable && (t.Team != caster.Team) == hostile) return t;
    }
    if (!hostile && Vector2.Distance(caster.Position, aim) <= SimConst.UnitTargetTolerance + caster.Radius)
    {
      // Allies: prefer the caster when the aim point is on it; otherwise the nearest ally to the point.
      var other = NearestUnit(aim, SimConst.UnitTargetTolerance, caster.Team, hostile: false, caster.Id);
      if (other == null || Vector2.Distance(other.Position, aim) - other.Radius > Vector2.Distance(caster.Position, aim) - caster.Radius) return caster;
      return other;
    }
    return NearestUnit(aim, SimConst.UnitTargetTolerance, caster.Team, hostile, 0);
  }

  internal void BeginCast(Unit u, SlotStats s, int slotIndex, Vector2 aim, int targetId)
  {
    if (u.Hero != null && slotIndex >= 0)
    {
      u.Hero.Cooldowns[slotIndex] = s.Cooldown;
      u.Hero.CooldownTotals[slotIndex] = s.Cooldown;
    }
    u.CastSlot = s;
    u.CastSlotIndex = slotIndex;
    u.CastAim = aim;
    u.CastTargetId = targetId;
    float windUp = u.Hero == null ? s.WindUp * MathF.Max(0.5f, u.CooldownScale) : s.WindUp;
    u.CastTime = u.CastTotal = windUp;
    var dir = aim - u.Position;
    if (dir.LengthSquared() > 1f) u.Facing = Vector2.Normalize(dir);
    if (windUp <= 0f) ResolveCast(u);
  }

  internal void CancelCast(Unit u, bool refund)
  {
    if (u.CastSlot == null) return;
    if (refund && u.Hero != null && u.CastSlotIndex >= 0) u.Hero.Cooldowns[u.CastSlotIndex] = 0f;
    u.ClearCast();
  }

  private void UpdateCasting(Unit u, float dt)
  {
    if (u.CastSlot != null)
    {
      u.CastTime -= dt;
      if (u.Hero == null && u.CastSlot.Def.Targeting != TargetingType.Self)
      {
        var dir = u.CastAim - u.Position;
        if (dir.LengthSquared() > 1f) u.Facing = Vector2.Normalize(dir);
      }
      if (u.CastTime <= 0f) ResolveCast(u);
    }
    if (u.LockTime > 0f) u.LockTime -= dt;
  }

  private void ResolveCast(Unit u)
  {
    var s = u.CastSlot!;
    int slot = u.CastSlotIndex;
    var aim = u.CastAim;
    int targetId = u.CastTargetId;
    u.ClearCast();
    var def = s.Def;
    if (def.Targeting is TargetingType.UnitEnemy or TargetingType.UnitAlly)
    {
      var t = GetUnit(targetId);
      if (t == null || !t.Targetable) return;
      aim = t.Position;
    }
    var c = RentContext();
    try
    {
      Prepare(c, u, s, slot, aim, targetId);
      if (slot == 0 && u.Hero != null && u.Has(StatusType.Empower))
      {
        c.Empowered = true;
        c.DamageScale *= 1f + u.StatusMag[(int)StatusType.Empower];
        RemoveStatus(u, StatusType.Empower);
      }
      Emit(new SimEvent { Type = SimEventType.Cast, Source = u.Id, Target = targetId, Def = def.Id, Pos = aim });
      if (u.Hero != null)
      {
        var relics = u.Hero.Relics;
        for (int i = 0; i < relics.Count; i++) relics[i].Def.Hooks?.OnCast(this, u, relics[i], def);
      }
      def.OnCast?.Invoke(c);
      if (c.Stats.HasteOnCast > 0f && !u.Dead) HasteAround(u, c.Stats.HasteOnCast, c.Stats.HasteOnCastDuration);
      if (def.CastLock > 0f && !u.Dead)
      {
        u.LockTime = u.LockTotal = def.CastLock;
        u.LockAbilityId = def.Id;
      }
      for (int k = 1; k <= c.Stats.Repeats; k++)
      {
        var e = StartEffect(c, EchoDelay * k, 0f, null, RepeatCast);
        e.RepeatIndex = k;
        e.DamageScale = c.DamageScale * c.Stats.RepeatDamageMult;
        e.Empowered = false;
      }
    }
    finally
    {
      ReturnContext();
    }
  }

  private static readonly Action<Effect> RepeatCast = e =>
  {
    if (!e.CasterAlive) return;
    e.Origin = e.Caster.Position;
    if (e.Ability.Targeting == TargetingType.Self) e.Aim = e.Origin;
    if (e.Ability.Targeting is TargetingType.UnitEnemy or TargetingType.UnitAlly)
    {
      var t = e.Target;
      if (t == null || !t.Targetable) return;
      e.Aim = t.Position;
    }
    e.Dir = MathX.SafeNormalize(e.Aim - e.Origin, e.Caster.Facing);
    e.World.Emit(new SimEvent { Type = SimEventType.Cast, Source = e.CasterId, Target = e.TargetId, Def = e.Ability.Id, Pos = e.Aim });
    e.Ability.OnCast?.Invoke(e);
  };

  public const float HasteOnCastRadius = 450f;
  public const float RecastDelay = 0.3f;
  private const int RecastMarker = 0x52454341;

  private void HasteAround(Unit caster, float haste, float duration)
  {
    for (int i = 0; i < playerSide.Count; i++)
    {
      var ally = playerSide[i];
      if (ally.Team != caster.Team || !ally.Targetable) continue;
      if (ally != caster && Vector2.Distance(ally.Position, caster.Position) > HasteOnCastRadius + ally.Radius) continue;
      ApplyStatus(ally, StatusType.Haste, duration, haste, caster.Id);
    }
  }

  /// <summary>
  /// A kill with <see cref="HitSpec.RecastOnKill"/>: recasts the hero's ability aimed at the fallen
  /// enemy after <see cref="RecastDelay"/> (ground and direction abilities aim at the spot, unit
  /// abilities pick the nearest enemy to it, self abilities go off around the hero). At most one
  /// recast per ability is pending; recasts never recast.
  /// </summary>
  private void QueueRecast(Unit hero, int abilityId, Vector2 at, float damageMult)
  {
    var h = hero.Hero!;
    int slot = -1;
    for (int s = 0; s < SimConst.AbilitySlots; s++)
      if (h.Slots[s] != null && h.Slots[s].Def.Id == abilityId) slot = s;
    if (slot < 0) return;
    for (int i = 0; i < effects.Count; i++)
    {
      var e = effects[i];
      if (e.Alive && e.IntA == RecastMarker && e.CasterId == hero.Id && e.SlotIndex == slot) return;
    }
    // One recast per cast: lingering zones and burns of the same cast killing a horde one by one
    // would otherwise recast it again and again.
    float spacing = MathF.Max(1f, h.Slots[slot].Cooldown * 0.75f);
    if (Time - h.RecastQueuedAt[slot] < spacing) return;
    h.RecastQueuedAt[slot] = Time;
    var c = RentContext();
    try
    {
      Prepare(c, hero, h.Slots[slot], slot, at, 0);
      c.Stats.RecastOnKill = 0f;
      c.Stats.Repeats = 0;
      var e = StartEffect(c, RecastDelay, 0f, null, RecastOnKillCast);
      e.IntA = RecastMarker;
      e.VecA = at;
      e.DamageScale *= damageMult;
    }
    finally
    {
      ReturnContext();
    }
  }

  private static readonly Action<Effect> RecastOnKillCast = e =>
  {
    if (!e.CasterAlive) return;
    var w = e.World;
    e.Origin = e.Caster.Position;
    e.Aim = e.VecA;
    switch (e.Ability.Targeting)
    {
      case TargetingType.Self:
        e.Aim = e.Origin;
        break;
      case TargetingType.UnitEnemy:
      {
        var t = w.NearestUnit(e.VecA, 600f, e.Team, hostile: true, 0);
        if (t == null) return;
        e.TargetId = t.Id;
        e.Aim = t.Position;
        break;
      }
      case TargetingType.UnitAlly:
        e.TargetId = e.CasterId;
        e.Aim = e.Origin;
        break;
    }
    e.Dir = MathX.SafeNormalize(e.Aim - e.Origin, e.Caster.Facing);
    w.Emit(new SimEvent { Type = SimEventType.Cast, Source = e.CasterId, Target = e.TargetId, Def = e.Ability.Id, Pos = e.Aim });
    e.Ability.OnCast?.Invoke(e);
  };

  private void Prepare(CastContext c, Unit u, SlotStats s, int slot, Vector2 aim, int targetId)
  {
    c.World = this;
    c.Caster = u;
    c.CasterId = u.Id;
    c.Team = u.Team;
    c.CasterPlayer = u.OwnerPlayer;
    c.Slot = s;
    c.SlotIndex = slot;
    c.Stats = s.Cast;
    c.Origin = u.Position;
    c.Aim = aim;
    c.Dir = MathX.SafeNormalize(aim - u.Position, u.Facing);
    c.TargetId = targetId;
    c.RepeatIndex = 0;
    c.DamageScale = u.DamageScale;
    c.Empowered = false;
  }

  /// <summary>
  /// Runs an ability immediately for any unit, bypassing cooldowns and wind-up (tests, relic
  /// triggers, scripted hazards). Uses the ability's default stats unless <paramref name="slot"/> is given.
  /// </summary>
  public void CastNow(Unit caster, AbilityDef ability, Vector2 aim, int targetId = 0, SlotStats? slot = null)
  {
    var c = RentContext();
    try
    {
      Prepare(c, caster, slot ?? SlotStats.Default(ability), -1, aim, targetId);
      Emit(new SimEvent { Type = SimEventType.Cast, Source = caster.Id, Target = targetId, Def = ability.Id, Pos = aim });
      ability.OnCast?.Invoke(c);
    }
    finally
    {
      ReturnContext();
    }
  }

  internal void EnemyCast(Unit u, int useIndex, Vector2 aim, int targetId)
  {
    var use = u.EnemyDef!.Abilities[useIndex];
    u.AbilityCooldowns[useIndex] = use.Cooldown * u.CooldownScale;
    if (use.Once) u.AbilityUsed[useIndex] = true;
    BeginCast(u, SlotStats.Default(use.Ability), -1, aim, targetId);
  }

  private void UpdateHero(Unit u, float dt)
  {
    var h = u.Hero!;
    for (int s = 0; s < SimConst.AbilitySlots; s++)
      if (h.Cooldowns[s] > 0f) h.Cooldowns[s] = MathF.Max(0f, h.Cooldowns[s] - dt);
    var relics = h.Relics;
    for (int i = 0; i < relics.Count; i++) relics[i].Def.Hooks?.OnTick(this, u, relics[i], dt);

    var input = h.Input;
    bool stunned = u.IsStunned;
    bool canMove = !stunned && !u.Has(StatusType.Root) && u.ForcedTime <= 0f && u.LockTime <= 0f;
    // Wading through a horde: CrowdSlow comes from the fodder touching the hero last tick.
    float speed = canMove ? EffectiveMoveSpeed(u) * (1f - h.CrowdSlow) : 0f;
    h.CurrentMoveSpeed = speed;
    u.Moving = false;
    if (canMove && input.Move != Vector2.Zero)
    {
      var before = u.Position;
      u.Position = HeroMotion.Step(u.Position, input.Move, speed, u.Radius, dt, Room);
      u.Moving = Vector2.DistanceSquared(before, u.Position) > 0.01f;
    }
    if (u.ForcedTime <= 0f && u.CastSlot == null)
    {
      var look = input.Aim - u.Position;
      if (look.LengthSquared() > 1f) u.Facing = Vector2.Normalize(look);
    }
    if (h.HasQueued)
    {
      h.QueuedAge += dt;
      if (stunned || h.QueuedAge > QueuedCastLifetime) h.HasQueued = false;
      else if (u.CastSlot == null && h.Cooldowns[h.QueuedSlot] <= 0f && !(u.ForcedIsDash && u.ForcedTime > 0f))
      {
        h.HasQueued = false;
        TryHeroCast(u, h.QueuedSlot, h.QueuedAim, h.QueuedTarget, report: true);
      }
    }
    if (!stunned && input.IsHeld(0) && !h.HasQueued && u.CastSlot == null && h.Cooldowns[0] <= 0f && h.Slots[0] != null)
      TryHeroCast(u, 0, input.Aim, 0, report: false);
  }
}
