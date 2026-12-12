using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Bosses: one per act. Each uses a prioritised list of telegraphed patterns gated by phase
/// (<see cref="EnemyAbilityUse.Phases"/>); a phase-shift ability moves it to the next phase and
/// the boss room's hook (<see cref="BossEncounters"/>) runs the arena side of each phase and the
/// timed enrage. Act 1: the Ash Regent. Act 2: <see cref="RootmawBoss"/>. Act 3: <see cref="SovereignBoss"/>.
/// </summary>
public static class BossEnemies
{
  public static EnemyDef AshRegent = null!;

  /// <summary>Phase bits for <see cref="EnemyAbilityUse.Phases"/>.</summary>
  public const byte Phase1 = 1 << 1, Phase2 = 1 << 2, Phase3 = 1 << 3;

  internal static void Register()
  {
    RegisterRegent();
    RootmawBoss.Register();
    SovereignBoss.Register();
  }

  // ---- Act 1: the Ash Regent (sized for players still learning) ----

  private static void RegisterRegent()
  {
    var moltenRush = Content.AddAbility(EnemyAbilities.Rush("regent.rush", "Molten Rush", 80f, 1500f, 320f));
    AshRegent = new EnemyDef("regent", "The Ash Regent")
    {
      Description = "Boss. Fire spokes, falling embers, a searing nova and a molten charge. At half health it is crowned in cinders: the hall's edges burn and waves of fire roll out from it. Calls the Ashborn as it weakens.",
      Rank = UnitRank.Boss,
      MaxHp = 9000f,
      MoveSpeed = 175f,
      Radius = 100f,
      Mass = 100f,
      CcResist = 0.85f,
      Color = 0xE0442CFF,
      Shape = ShapeHint.Star,
      SpawnSeconds = 1.5f,
      EnrageBelowHp = 0.25f,
      Brain = new StandardBrain { Style = MoveStyle.Chase, StopDistance = 60f },
    };

    var crown = AshRegent.Use(PhaseShift("regent.crown", "Crown of Cinders", 2, 1.6f,
      "The Regent is crowned in cinders: the edges of the hall ignite and waves of fire roll out from it."), 1f, 5000f, EnemyAim.Self);
    crown.HpBelow = 0.5f;
    crown.Once = true;
    crown.RequiresLineOfSight = false;
    var firstCall = AshRegent.Use(CallAdds("regent.call1", "Call the Ashborn", (TrashEnemies.StonehideBrute, 1), (TrashEnemies.CinderTick, 2)), 1f, 5000f, EnemyAim.Self);
    firstCall.HpBelow = 0.75f;
    firstCall.Once = true;
    firstCall.RequiresLineOfSight = false;
    var secondCall = AshRegent.Use(CallAdds("regent.call2", "Call the Swarm", (TrashEnemies.CinderTick, 3), (TrashEnemies.StonehideBrute, 1)), 1f, 5000f, EnemyAim.Self);
    secondCall.HpBelow = 0.35f;
    secondCall.Once = true;
    secondCall.RequiresLineOfSight = false;

    var wave = AshRegent.Use(EmberWave(), 10f, 2500f, EnemyAim.Self);
    wave.Phases = Phase2;
    wave.InitialDelayMin = 3f;
    wave.InitialDelayMax = 5f;
    wave.RequiresLineOfSight = false;
    var spokes = AshRegent.Use(Spokes(), 9f, 2500f, EnemyAim.Self);
    spokes.InitialDelayMin = 2f;
    spokes.InitialDelayMax = 4f;
    spokes.RequiresLineOfSight = false;
    var nova = AshRegent.Use(SearingNova(), 8f, 380f, EnemyAim.Self);
    nova.InitialDelayMin = 1f;
    var embers = AshRegent.Use(EnemyAbilities.FireCircles("regent.embers", "Falling Embers", 60f, 180f, 1.4f, 2, 3f, 22f), 7f, 2500f);
    embers.InitialDelayMin = 4f;
    embers.InitialDelayMax = 6f;
    embers.RequiresLineOfSight = false;
    var charge = AshRegent.Use(EnemyAbilities.Charge("regent.charge", "Molten Charge", 950f, 210f, 1.0f, moltenRush), 11f, 1100f);
    charge.MinRange = 300f;
    charge.InitialDelayMin = 6f;
    charge.InitialDelayMax = 9f;
    AshRegent.Use(EnemyAbilities.Swipe("regent.smash", "Smash", 35f, 150f, 60f, 0.6f), 2f, 90f);
    Content.AddEnemy(AshRegent);
  }

  // ---- Shared boss pieces ----

  /// <summary>Moves the caster to <paramref name="phase"/> after a dramatic hold. The room hook reacts to the new phase.</summary>
  public static AbilityDef PhaseShift(string key, string name, int phase, float hold, string description)
  {
    var a = new AbilityDef(key, name)
    {
      Description = description,
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Spell | AbilityTags.Buff,
      CastLock = hold,
      Aim = AimShape.None,
    };
    a.OnCast = c =>
    {
      if (c.CasterAlive) c.Caster.Phase = phase;
    };
    return a;
  }

  /// <summary>Calls reinforcements through portals around the caster.</summary>
  public static AbilityDef CallAdds(string key, string name, params (EnemyDef Enemy, int Count)[] packs)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Calls reinforcements through portals around the boss.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Summon | AbilityTags.Spell,
      WindUp = 0.8f,
      Aim = AimShape.None,
    };
    a.OnCast = c =>
    {
      var room = c.World.Director.Context;
      foreach (var (enemy, count) in packs)
      {
        int n = c.World.Director.ScaledCount(enemy, count);
        for (int i = 0; i < n; i++)
          room.SpawnAt(enemy, c.Origin + c.Rng.UnitVector() * c.Rng.Range(250f, 500f));
      }
    };
    return a;
  }

  /// <summary>Phase 2: rings of fire roll outwards one after another. Step in behind a ring once it has burst.</summary>
  private static AbilityDef EmberWave()
  {
    const int rings = 3;
    const float width = 300f, first = 1.1f, step = 0.7f;
    var a = new AbilityDef("regent.wave", "Ember Wave")
    {
      Description = "Three rings of fire burst outwards one after another for {damage} each. Step in behind a ring once it has burst.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Fire,
      DamageType = DamageType.Fire,
      CastLock = first + 0.2f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", 55f, ValueKind.Damage);
    a.OnCast = c =>
    {
      for (int i = 0; i < rings; i++)
      {
        var z = c.MakeZone(i == 0 ? ZoneShape.Circle : ZoneShape.Ring, c.Origin, width * (i + 1), first + step * i, 0f, ZoneVisual.Telegraph);
        z.InnerRadius = width * i;
        z.HasTriggerHit = true;
        z.TriggerHit = c.MakeHit(c.Damage(dmg));
        c.SpawnZone(in z);
      }
    };
    return a;
  }

  private static AbilityDef Spokes()
  {
    const int spokes = 8;
    const float length = 1300f, width = 110f, delay = 1.2f;
    var a = new AbilityDef("regent.spokes", "Cinder Spokes")
    {
      Description = "Lines of fire radiate from the boss: {damage} damage each after {delay}. Crowned or enraged: a second, offset set follows.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Fire,
      DamageType = DamageType.Fire,
      CastLock = delay + 0.3f,
      Aim = AimShape.None,
    };
    int dmg = a.Value("damage", "Damage", 70f, ValueKind.Damage);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.OnCast = c =>
    {
      float offset = c.Rng.NextFloat() * MathF.Tau;
      Ring(c, offset, delay);
      if (c.CasterAlive && (c.Caster.Enraged || c.Caster.Phase >= 2)) Ring(c, offset + MathF.PI / spokes, delay + 1.0f);
    };
    return a;

    void Ring(CastContext c, float offset, float wait)
    {
      for (int i = 0; i < spokes; i++)
      {
        var dir = MathX.FromAngle(offset + MathF.Tau * i / spokes);
        var z = c.MakeZone(ZoneShape.Line, c.Origin + dir * (c.Caster.Radius * 0.5f), 0f, wait, 0f, ZoneVisual.Telegraph);
        z.Direction = dir;
        z.Length = length;
        z.Width = width;
        z.HasTriggerHit = true;
        z.TriggerHit = c.MakeHit(c.Damage(dmg));
        c.SpawnZone(in z);
      }
    }
  }

  private static AbilityDef SearingNova()
  {
    const float inner = 460f, outer = 1050f, delay = 1.2f;
    var a = new AbilityDef("regent.nova", "Searing Nova")
    {
      Description = "Erupts around the boss for {damage} damage and knocks back. Enraged: the outer ring erupts next, so step back in.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Fire,
      DamageType = DamageType.Fire,
      CastLock = delay + 0.2f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", 85f, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", inner, ValueKind.Area);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      var z = c.MakeZone(ZoneShape.Circle, c.Origin, c.V(rad), delay, 0f, ZoneVisual.Telegraph);
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg)).WithKnockback(300f, c.Origin);
      c.SpawnZone(in z);
      if (!c.CasterAlive || !c.Caster.Enraged) return;
      var ring = c.MakeZone(ZoneShape.Ring, c.Origin, outer, delay + 1.3f, 0f, ZoneVisual.Telegraph);
      ring.InnerRadius = c.V(rad);
      ring.HasTriggerHit = true;
      ring.TriggerHit = c.MakeHit(c.Damage(dmg) * 0.8f);
      c.SpawnZone(in ring);
    };
    return a;
  }
}
