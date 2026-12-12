using System;
using System.Numerics;

namespace LabGame.Sim;

// Damage, healing, shields, statuses and death.
//
// Status stacking rules: one instance per status type per unit. Re-applying keeps the longer
// remaining duration and the stronger magnitude (so a weak long slow plus a strong short slow
// becomes a strong long slow; simple and predictable). Taunt keeps the most recent taunter.
// Burn is the exception: up to 4 independent stacks that each deal their own damage per
// second; a new burn replaces the weakest stack when all are in use. Shields add up (capped at
// max hp) and keep the longest duration. Slow and chill do not add: the stronger one applies.
public sealed partial class World
{
  public const float BurnTickSeconds = 0.5f;

  /// <summary>
  /// Applies a hit to one unit: crit, damage, then on-hit statuses, knockback and lifesteal.
  /// Ignores dead, spawning, invulnerable and friendly targets. Returns the damage dealt.
  /// </summary>
  public float ApplyHit(Unit target, in HitSpec hit, Unit? source)
  {
    if (!target.Targetable || target.Team == hit.SourceTeam) return 0f;
    if (target.Has(StatusType.Invulnerable)) return 0f;
    bool dot = (hit.Flags & HitFlags.DoT) != 0;
    float raw = hit.Damage + hit.AddedDamage;
    bool crit = false;
    if (!dot && (hit.Flags & HitFlags.NoCrit) == 0 && hit.CritChance > 0f && raw > 0f && Rng.Chance(hit.CritChance))
    {
      raw *= hit.CritMult;
      crit = true;
    }
    if (!dot && target.EnemyDef != null) raw *= EnemyTraits.DamageTakenMult(this, target, in hit);
    if (!dot && (hit.StatusBonus > 0f || hit.NoStatusPenalty > 0f)) raw *= StatusDamageMult(target, in hit);
    int abilityId = source != null && source.CreditAbilityId >= 0 ? source.CreditAbilityId : hit.AbilityId;
    float dealt = raw > 0f ? DealDamage(target, raw, hit.Type, source, hit.SourcePlayer, abilityId, crit, dot, in hit) : 0f;
    if (dot) return dealt;

    if (!target.Dead)
    {
      if (hit.StunDuration > 0f) ApplyStatus(target, StatusType.Stun, hit.StunDuration, 1f, hit.SourceId);
      if (hit.RootDuration > 0f) ApplyStatus(target, StatusType.Root, hit.RootDuration, 1f, hit.SourceId);
      if (hit.SlowAmount > 0f && hit.SlowDuration > 0f) ApplyStatus(target, StatusType.Slow, hit.SlowDuration, hit.SlowAmount, hit.SourceId);
      if (hit.BurnChance > 0f && raw > 0f && Rng.Chance(hit.BurnChance))
        AddBurn(target, raw * hit.BurnDpsFraction, hit.BurnDuration, hit.SourceId, hit.SourcePlayer, abilityId);
      if (hit.ChillChance > 0f && Rng.Chance(hit.ChillChance))
        ApplyStatus(target, StatusType.Chill, hit.ChillDuration, hit.ChillSlow, hit.SourceId);
      if (hit.ShockChance > 0f && Rng.Chance(hit.ShockChance))
        ApplyStatus(target, StatusType.Shock, hit.ShockDuration, hit.ShockAmp, hit.SourceId);
      if (hit.Knockback > 0f) Knock(target, in hit);
    }

    if (dealt > 0f && source != null && source.Active && !source.Dead)
    {
      float leech = (hit.Flags & HitFlags.NoLifesteal) != 0 ? 0f : hit.Lifesteal + source.Lifesteal;
      if (leech > 0f)
      {
        float amount = dealt * leech;
        // A hero's lifesteal heals at most LifestealCapPerSecond of max HP a second (a horde
        // under an area would otherwise make it endless).
        if (source.Hero != null)
          amount = source.Hero.Budgets[(int)HeroBudget.Lifesteal].Take(Time, amount, source.MaxHp * LifestealCapPerSecond, source.MaxHp * LifestealCapPerSecond * 2f);
        if (amount > 0f) Heal(source, amount, null, -1, quiet: true);
      }
      if (source.Hero != null)
      {
        var relics = source.Hero.Relics;
        for (int i = 0; i < relics.Count; i++) relics[i].Def.Hooks?.OnHit(this, source, relics[i], target, dealt, in hit);
      }
    }
    return dealt;
  }

  /// <summary>Raw damage after crits: applies shock, damage reduction and shields, then kills if needed.</summary>
  internal float DealDamage(Unit target, float amount, DamageType type, Unit? source, int sourcePlayer, int abilityId, bool crit, bool dot, in HitSpec hit)
  {
    if (target.Has(StatusType.Shock)) amount *= 1f + target.StatusMag[(int)StatusType.Shock];
    float reduction = target.Has(StatusType.Fortify) ? target.StatusMag[(int)StatusType.Fortify] : 0f;
    if (target.Hero != null) reduction += target.Hero.Stats[StatId.DamageReduction];
    amount *= 1f - MathF.Min(reduction, StatBlock.MaxDamageReduction);
    if (amount <= 0f) return 0f;

    float absorbed = 0f;
    if (target.Shield > 0f)
    {
      absorbed = MathF.Min(target.Shield, amount);
      target.Shield -= absorbed;
      amount -= absorbed;
    }
    float toHp = MathF.Min(target.Hp, amount);
    target.Hp -= amount;
    float dealt = absorbed + toHp;

    var flags = SimEventFlags.None;
    if (crit) flags |= SimEventFlags.Crit;
    if (dot) flags |= SimEventFlags.DoT;
    if (amount <= 0f) flags |= SimEventFlags.Absorbed;
    EmitDamageEvent(new SimEvent
    {
      Type = SimEventType.Damage,
      Source = source?.Id ?? hit.SourceId,
      Target = target.Id,
      Def = abilityId,
      Amount = absorbed + amount,
      Sub = (byte)type,
      Flags = flags,
      Pos = target.Position,
    }, target.Team == Team.Players);
    Listener?.OnDamageDealt(sourcePlayer, abilityId, target, dealt);

    if (target.Hero != null)
    {
      var relics = target.Hero.Relics;
      for (int i = 0; i < relics.Count; i++) relics[i].Def.Hooks?.OnDamaged(this, target, relics[i], dealt);
    }
    if (target.Hp <= 0f) Kill(target, source, sourcePlayer, in hit);
    return dealt;
  }

  /// <summary>Kills a unit. <paramref name="quiet"/> skips on-kill effects (expiring summons).</summary>
  public void Kill(Unit u, Unit? killer, int killerPlayer, in HitSpec hit, bool quiet = false)
  {
    if (u.Dead || !u.Active) return;
    u.Dead = true;
    u.Hp = 0f;
    u.Shield = 0f;
    u.ClearCast();
    u.LockTime = 0f;
    u.ForcedTime = 0f;
    u.ForcedIsDash = false;
    u.Moving = false;
    if (u.Team == Team.Enemies)
    {
      aliveEnemies--;
      if (u.EnemyDef == null || u.EnemyDef.CountsForClear) aliveEnemiesForClear--;
    }
    Emit(new SimEvent { Type = SimEventType.Death, Target = u.Id, Source = killer?.Id ?? 0, Def = u.DefId, Pos = u.Position });

    if (u.Hero != null)
    {
      u.ClearStatuses();
      if (u.Hero.HasQueued) u.Hero.HasQueued = false;
      Listener?.OnUnitKilled(u, killer, killerPlayer);
      return;
    }

    if (!quiet)
    {
      if (hit.ExplodeOnKill > 0f && (hit.Flags & HitFlags.NoOnKill) == 0 && KillBlastAllowed(killer))
      {
        var boom = new HitSpec
        {
          Damage = u.MaxHp * hit.ExplodeOnKill,
          Type = DamageType.Fire,
          Flags = HitFlags.NoOnKill | HitFlags.NoCrit | HitFlags.NoLifesteal,
          AbilityId = hit.AbilityId,
          SourceId = hit.SourceId,
          SourcePlayer = hit.SourcePlayer,
          SourceTeam = hit.SourceTeam,
          KnockOrigin = u.Position,
        };
        float radius = MathF.Max(80f, hit.ExplodeRadius);
        Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Def = hit.AbilityId, Pos = u.Position, Sub = (byte)ZoneVisual.Eruption, Amount = radius });
        HitShape(ZoneShape.Circle, u.Position, Vector2.UnitX, radius, 0f, 0f, 0f, 0f, in boom, killer, null);
      }
      if ((u.Affixes & EliteAffix.Volatile) != 0) SpawnVolatileBlast(u);
      if (hit.RecastOnKill > 0f && killer?.Hero != null && (hit.Flags & HitFlags.NoOnKill) == 0 && Rng.Chance(hit.RecastOnKill))
        QueueRecast(killer, hit.AbilityId, u.Position, hit.RecastDamageMult);
      if (killer != null && killer.Hero != null)
      {
        var relics = killer.Hero.Relics;
        for (int i = 0; i < relics.Count; i++) relics[i].Def.Hooks?.OnKill(this, killer, relics[i], u);
      }
      u.EnemyDef?.OnDeath?.Invoke(this, u);
    }

    KillSummonsOf(u);
    Listener?.OnUnitKilled(u, killer, killerPlayer);
    Director.OnUnitDied(u);
  }

  /// <summary>Share of max HP a second a hero can heal through lifesteal.</summary>
  public const float LifestealCapPerSecond = 0.05f;
  /// <summary>Explode-on-kill blasts a hero can set off per second (and at once).</summary>
  public const float KillBlastsPerSecond = 6f;
  /// <summary>Furthest a single hit knocks a horde enemy (light fodder would fly across the room).</summary>
  public const float FodderKnockCap = 240f;
  /// <summary>Share of the way to a pull's centre that fodder are dragged (the crowd keeps its shape).</summary>
  public const float FodderPullShare = 0.6f;

  /// <summary>Explode-on-kill blasts are rate limited per hero (summons use their summoner's budget).</summary>
  private bool KillBlastAllowed(Unit? killer)
  {
    var hero = killer?.Hero ?? (killer != null && killer.SummonerId != 0 ? GetUnit(killer.SummonerId)?.Hero : null);
    return hero == null || hero.Budgets[(int)HeroBudget.KillBlast].TryTakeOne(Time, KillBlastsPerSecond, KillBlastsPerSecond);
  }

  private void KillSummonsOf(Unit summoner)
  {
    // Only units that ever summoned scan the list (a horde death costs nothing here).
    if (!summoner.HasSummons) return;
    for (int i = 0; i < units.Count; i++)
    {
      var s = units[i];
      if (s.SummonerId != summoner.Id || s.Dead || !s.Active) continue;
      if (s.EnemyDef != null && !s.EnemyDef.DieWithSummoner) continue;
      Kill(s, null, -1, default, quiet: true);
    }
  }

  private void SpawnVolatileBlast(Unit u)
  {
    var spec = new ZoneSpec
    {
      Shape = ZoneShape.Circle,
      Visual = ZoneVisual.Telegraph,
      Position = u.Position,
      Direction = Vector2.UnitX,
      Radius = 170f + u.Radius,
      Delay = 1.1f,
      Telegraph = true,
      Team = Team.Enemies,
      HasTriggerHit = true,
      TriggerHit = new HitSpec
      {
        Damage = 45f * EnemyDamageMult * (u.Rank == UnitRank.Trash ? 1f : 2f),
        Type = DamageType.Fire,
        SourceTeam = Team.Enemies,
        SourcePlayer = -1,
        AbilityId = -1,
      },
      AbilityId = -1,
      OwnerPlayer = -1,
    };
    SpawnZone(in spec);
  }

  /// <summary>Heals; returns the amount restored. Heroes scale by healing received.</summary>
  public float Heal(Unit target, float amount, Unit? source, int abilityId, bool quiet = false)
  {
    if (!target.Active || target.Dead || !(amount > 0f)) return 0f;
    if (target.Hero != null) amount *= target.Hero.Stats[StatId.HealingReceived];
    float healed = MathF.Max(0f, MathF.Min(amount, target.MaxHp - target.Hp));
    if (source?.Hero != null && source.Hero.Relics.Count > 0)
    {
      var relics = source.Hero.Relics;
      for (int i = 0; i < relics.Count; i++) relics[i].Def.Hooks?.OnSupport(this, source, relics[i], target, healed, amount - healed, false);
    }
    if (healed <= 0f) return 0f;
    target.Hp += healed;
    if (!quiet && healed >= 1f)
      Emit(new SimEvent { Type = SimEventType.Heal, Source = source?.Id ?? 0, Target = target.Id, Def = abilityId, Amount = healed, Pos = target.Position });
    return healed;
  }

  public void GiveShield(Unit target, float amount, float duration, int sourceId)
  {
    if (!target.Active || target.Dead || !(amount > 0f) || !(duration > 0f)) return;
    float before = target.Shield;
    target.Shield = MathF.Min(target.Shield + amount, target.MaxHp);
    target.ShieldTime = MathF.Max(target.ShieldTime, duration);
    Emit(new SimEvent { Type = SimEventType.ShieldGained, Source = sourceId, Target = target.Id, Amount = amount, Pos = target.Position });
    if (GetUnit(sourceId) is { Hero: { Relics.Count: > 0 } } giver)
    {
      var relics = giver.Hero.Relics;
      for (int i = 0; i < relics.Count; i++) relics[i].Def.Hooks?.OnSupport(this, giver, relics[i], target, target.Shield - before, 0f, true);
    }
  }

  /// <summary>Damage multiplier of a hit with <see cref="HitSpec.StatusBonus"/> / <see cref="HitSpec.NoStatusPenalty"/> against a target.</summary>
  public static float StatusDamageMult(Unit target, in HitSpec hit)
  {
    int statuses = (target.Has(StatusType.Burn) ? 1 : 0) + (target.Has(StatusType.Chill) ? 1 : 0) + (target.Has(StatusType.Shock) ? 1 : 0);
    return statuses > 0 ? 1f + hit.StatusBonus * statuses : MathF.Max(0f, 1f - hit.NoStatusPenalty);
  }

  private static bool IsHarmful(StatusType t) =>
    t is StatusType.Stun or StatusType.Root or StatusType.Slow or StatusType.Chill or StatusType.Shock or StatusType.Taunt or StatusType.Burn;

  private static bool IsCrowdControl(StatusType t) =>
    t is StatusType.Stun or StatusType.Root or StatusType.Slow or StatusType.Chill or StatusType.Taunt;

  public void ApplyStatus(Unit target, StatusType type, float duration, float magnitude, int sourceId)
  {
    if (!target.Active || target.Dead || !(duration > 0f) || type >= StatusType.Count) return;
    if (IsHarmful(type) && target.Has(StatusType.Invulnerable)) return;
    if (IsCrowdControl(type)) duration *= 1f - target.CcResist;
    if (duration < 0.02f) return;
    int i = (int)type;
    bool wasActive = target.Has(type);
    if (type == StatusType.Taunt || !wasActive || magnitude >= target.StatusMag[i]) target.StatusSource[i] = sourceId;
    target.StatusTime[i] = MathF.Max(wasActive ? target.StatusTime[i] : 0f, duration);
    target.StatusMag[i] = MathF.Max(wasActive ? target.StatusMag[i] : 0f, magnitude);
    target.StatusMask |= 1u << i;
    if (type == StatusType.Stun)
    {
      if (target.CastSlot != null) CancelCast(target, refund: false);
      if (target.ForcedIsDash) target.ForcedTime = 0f;
      target.Moving = false;
    }
    if (!wasActive && type != StatusType.Displaced)
      Emit(new SimEvent { Type = SimEventType.StatusApplied, Source = sourceId, Target = target.Id, Sub = (byte)type, Amount = duration, Pos = target.Position });
  }

  public void RemoveStatus(Unit target, StatusType type)
  {
    int i = (int)type;
    target.StatusTime[i] = 0f;
    target.StatusMag[i] = 0f;
    target.StatusMask &= ~(1u << i);
  }

  public void AddBurn(Unit target, float dps, float duration, int sourceId, int sourcePlayer, int abilityId)
  {
    if (!target.Active || target.Dead || !(dps > 0f) || !(duration > 0f) || target.Has(StatusType.Invulnerable)) return;
    int slot = -1;
    float weakest = float.MaxValue;
    for (int s = 0; s < Unit.MaxBurnStacks; s++)
    {
      ref var b = ref target.Burns[s];
      if (b.Time <= 0f)
      {
        slot = s;
        break;
      }
      float total = b.Dps * b.Time;
      if (total < weakest)
      {
        weakest = total;
        slot = s;
      }
    }
    if (target.Burns[slot].Time > 0f && dps * duration <= weakest) return;
    bool was = target.Has(StatusType.Burn);
    target.Burns[slot] = new BurnStack { Dps = dps, Time = duration, SourceId = sourceId, SourcePlayer = sourcePlayer, AbilityId = abilityId };
    int bi = (int)StatusType.Burn;
    target.StatusMask |= 1u << bi;
    target.StatusTime[bi] = MathF.Max(target.StatusTime[bi], duration);
    target.StatusMag[bi] = TotalBurnDps(target);
    if (!was)
    {
      target.BurnTickTimer = BurnTickSeconds;
      Emit(new SimEvent { Type = SimEventType.StatusApplied, Source = sourceId, Target = target.Id, Sub = (byte)StatusType.Burn, Amount = duration, Pos = target.Position });
    }
  }

  private static float TotalBurnDps(Unit u)
  {
    float total = 0f;
    for (int s = 0; s < Unit.MaxBurnStacks; s++)
      if (u.Burns[s].Time > 0f) total += u.Burns[s].Dps;
    return total;
  }

  private void UpdateStatuses(Unit u, float dt)
  {
    if (u.StatusMask != 0)
    {
      bool burning = u.Has(StatusType.Burn);
      for (int i = 0; i < (int)StatusType.Count; i++)
      {
        if ((u.StatusMask & (1u << i)) == 0) continue;
        u.StatusTime[i] -= dt;
        if (u.StatusTime[i] > 0f) continue;
        u.StatusTime[i] = 0f;
        u.StatusMag[i] = 0f;
        u.StatusMask &= ~(1u << i);
      }
      if (burning) TickBurn(u, dt);
    }
    if (u.Shield > 0f && u.ShieldTime != float.MaxValue)
    {
      u.ShieldTime -= dt;
      if (u.ShieldTime <= 0f) u.Shield = 0f;
    }
    if (u.Regen > 0f && u.Hp < u.MaxHp) u.Hp = MathF.Min(u.MaxHp, u.Hp + u.Regen * dt);
  }

  private void TickBurn(Unit u, float dt)
  {
    int strongest = -1;
    float best = 0f;
    float total = 0f;
    for (int s = 0; s < Unit.MaxBurnStacks; s++)
    {
      ref var b = ref u.Burns[s];
      if (b.Time <= 0f) continue;
      total += b.Dps;
      if (b.Dps > best)
      {
        best = b.Dps;
        strongest = s;
      }
      b.Time -= dt;
    }
    u.BurnTickTimer -= dt;
    if (u.BurnTickTimer <= TimeEpsilon && strongest >= 0)
    {
      u.BurnTickTimer += BurnTickSeconds;
      var src = u.Burns[strongest];
      var hit = new HitSpec { Type = DamageType.Fire, Flags = HitFlags.DoT, AbilityId = src.AbilityId, SourceId = src.SourceId, SourcePlayer = src.SourcePlayer };
      DealDamage(u, total * BurnTickSeconds, DamageType.Fire, GetUnit(src.SourceId), src.SourcePlayer, src.AbilityId, false, true, in hit);
    }
    float remaining = TotalBurnDps(u);
    int bi = (int)StatusType.Burn;
    if (remaining <= 0f)
    {
      u.StatusMask &= ~(1u << bi);
      u.StatusTime[bi] = 0f;
      u.StatusMag[bi] = 0f;
    }
    else
    {
      u.StatusMask |= 1u << bi;
      u.StatusMag[bi] = remaining;
      if (u.StatusTime[bi] <= 0f) u.StatusTime[bi] = dt;
    }
  }

  private void Knock(Unit target, in HitSpec hit)
  {
    if (target.ForcedIsDash && target.ForcedTime > 0f) return;
    float distance = hit.Knockback / MathF.Max(0.25f, target.Mass);
    if (target.FodderSlot >= 0 && (hit.Flags & HitFlags.Pull) == 0) distance = MathF.Min(distance, FodderKnockCap);
    if (distance < 8f) return;
    Vector2 dir;
    if ((hit.Flags & HitFlags.Pull) != 0)
    {
      var to = hit.KnockOrigin - target.Position;
      float len = to.Length();
      distance = MathF.Min(distance, MathF.Max(0f, len - target.Radius - 30f));
      // A crowd is drawn together, not piled onto one point: fodder come at most part of the way.
      if (target.FodderSlot >= 0) distance = MathF.Min(distance, len * FodderPullShare);
      if (distance < 8f) return;
      dir = to / len;
    }
    else if ((hit.Flags & HitFlags.KnockAlongDir) != 0) dir = MathX.SafeNormalize(hit.KnockDir, target.Facing);
    else dir = MathX.SafeNormalize(target.Position - hit.KnockOrigin, MathX.SafeNormalize(hit.KnockDir, Vector2.UnitX));
    const float duration = 0.2f;
    target.ForcedVel = dir * (distance / duration);
    target.ForcedTime = duration;
    target.ForcedIsDash = false;
    ApplyStatus(target, StatusType.Displaced, duration, 1f, hit.SourceId);
  }

  /// <summary>Move speed after hastes and slows (the stronger of slow and chill applies).</summary>
  public float EffectiveMoveSpeed(Unit u)
  {
    float haste = u.Has(StatusType.Haste) ? u.StatusMag[(int)StatusType.Haste] : 0f;
    float slow = MathF.Max(u.Has(StatusType.Slow) ? u.StatusMag[(int)StatusType.Slow] : 0f,
                           u.Has(StatusType.Chill) ? u.StatusMag[(int)StatusType.Chill] : 0f);
    float mult = MathF.Max(0.25f, (1f + haste) * (1f - MathF.Min(slow, 0.75f)));
    return u.BaseMoveSpeed * mult;
  }
}
