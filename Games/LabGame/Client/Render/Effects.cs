using System;
using System.Collections.Generic;
using Apos.Shapes;
using Microsoft.Xna.Framework;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>
/// Short-lived feedback built from <see cref="SimEvent"/>s: floating damage and heal numbers
/// (aggregated per target so multishot spam stays readable), hit flashes, death puffs, cast
/// swipes and pulses, shockwave rings, the flash of a telegraph going off, gold pickups and
/// screen shake. Fixed-size pools bound the work even in a full horde.
/// </summary>
public sealed class Effects
{
  private struct FloatText
  {
    public NVector2 Pos;
    public float Height;
    public float Age;
    public float Life;
    public float Value;
    public int Target;
    public byte Group;
    public Color Color;
    public float Size;
    public string? Text;
    public float Drift;
  }

  private struct Ring
  {
    public NVector2 Pos;
    public float From, To, Age, Life, Thickness, FillAlpha;
    public SpellLight Light;
    public Color Color;
  }

  private struct Particle
  {
    public NVector2 Pos;
    public NVector2 Velocity;
    public float Height, Rise, Age, Life, Size;
    public Color Color;
  }

  private struct Swipe
  {
    public NVector2 Pos;
    public float Angle, HalfAngle, Radius, Age, Life;
    public Color Color;
  }

  private struct Streak
  {
    public NVector2 From, To;
    public int DashUnit;
    public float Age, Life, Width;
    public SpellLight Light;
    public Color Color;
  }

  private struct Spark
  {
    public NVector2 Pos;
    public float Height, Size, Angle, Age, Life;
    public Color Color;
  }

  private struct Flash
  {
    public ZoneState Zone;
    public float Age, Life;
  }

  /// <summary>A horde enemy's death: its white silhouette swells and fades where it stood.</summary>
  private struct Pop
  {
    public NVector2 Pos;
    public int DefId;
    public int Facing;
    public float Radius, Age;
    public Color Color;
  }

  // Groups of floating numbers that aggregate separately.
  private const byte GroupHit = 0, GroupCrit = 1, GroupDot = 2, GroupHeal = 3, GroupTaken = 4, GroupShield = 5, GroupText = 6;

  private readonly FloatText[] texts = new FloatText[192];
  private readonly Ring[] rings = new Ring[160];
  private readonly Particle[] particles = new Particle[768];
  private readonly Swipe[] swipes = new Swipe[96];
  private readonly Streak[] streaks = new Streak[48];
  private readonly Spark[] sparks = new Spark[96];
  private int sparkCount;
  // Arc Lash keeps its projectile id on every jump. Independent casts can interleave.
  private readonly (int Id, NVector2 Pos)[] arcHits = new (int, NVector2)[64];
  private readonly NVector2[] footsteps = new NVector2[SimConst.MaxPlayers];
  private readonly bool[] walking = new bool[SimConst.MaxPlayers];
  private readonly Flash[] flashes = new Flash[64];
  private readonly Pop[] pops = new Pop[384];
  private int textCount, ringCount, particleCount, swipeCount, streakCount, flashCount, popCount, popNext;
  private const float PopLife = 0.18f;
  /// <summary>Floating numbers started this frame (bounded so a wave of hits cannot flood the screen).</summary>
  private int numbersThisFrame, critsThisFrame, bigThisFrame;
  private const int MaxNewBigPerFrame = 2, MaxLiveBigNumbers = 40;
  private const int MaxNewCritsPerFrame = 2;
  /// <summary>Live numbers on screen past which the crowd's merged totals (then its crits) stop adding more.</summary>
  private const int MaxLiveCrowdNumbers = 20, MaxLiveCritNumbers = 30;
  private int particlesThisFrame;
  private const int MaxNewNumbersPerFrame = 4;
  private const int MaxNewParticlesPerFrame = 160;
  /// <summary>Running average of hits on horde enemies: a hit far above it gets its own number.</summary>
  private float crowdHitAverage = 20f;
  /// <summary>Damage numbers on horde enemies merge by patch of ground this big (world units).</summary>
  private const float CrowdNumberCell = 280f;
  /// <summary>Crits and big hits on horde enemies merge by this smaller patch, so neighbours' numbers never stack into a smear.</summary>
  private const float CrowdCritCell = 150f;
  private uint random = 0x9E3779B9;
  private float trauma, hitKick;
  private NVector2 kickDirection;

  /// <summary>0..1, set when the local hero takes a heavy hit (red vignette).</summary>
  public float Hurt { get; private set; }

  public bool ShowNumbers { get; set; } = true;
  public bool ShakeEnabled { get; set; } = true;

  public void Clear()
  {
    textCount = ringCount = particleCount = swipeCount = streakCount = flashCount = popCount = popNext = 0;
    trauma = hitKick = 0f;
    sparkCount = 0;
    Array.Clear(arcHits);
    Array.Clear(walking);
    Hurt = 0f;
  }

  /// <summary>Screen shake offset in world units for this frame.</summary>
  public NVector2 ShakeOffset(float time)
  {
    if (!ShakeEnabled || (trauma <= 0.001f && hitKick <= 0f)) return NVector2.Zero;
    float amount = trauma * trauma * 22f;
    return kickDirection * (hitKick * hitKick) + new NVector2(MathF.Sin(time * 61f) + MathF.Sin(time * 23f) * 0.5f, MathF.Cos(time * 53f) + MathF.Sin(time * 31f) * 0.5f) * amount;
  }

  public void AddShake(float amount) => trauma = MathF.Min(1f, trauma + amount);

  private float time;
  private float lastBlockedText = -10f;
  private int lastBlockedTarget = -1;

  public void Update(float dt)
  {
    time += dt;
    hitKick = MathF.Max(0, hitKick - dt * 8.5f);
    for (int i = sparkCount - 1; i >= 0; i--)
    {
      sparks[i].Age += dt;
      if (sparks[i].Age >= sparks[i].Life) sparks[i] = sparks[--sparkCount];
    }
    numbersThisFrame = critsThisFrame = bigThisFrame = 0;
    particlesThisFrame = 0;
    trauma = MathF.Max(0f, trauma - dt * 1.6f);
    for (int i = popCount - 1; i >= 0; i--)
    {
      pops[i].Age += dt;
      if (pops[i].Age >= PopLife)
      {
        pops[i] = pops[--popCount];
        if (popNext > popCount) popNext = popCount;
      }
    }
    Hurt = MathF.Max(0f, Hurt - dt * 2.2f);
    for (int i = textCount - 1; i >= 0; i--)
    {
      ref var t = ref texts[i];
      t.Age += dt;
      if (t.Age >= t.Life) texts[i] = texts[--textCount];
    }
    for (int i = ringCount - 1; i >= 0; i--)
    {
      rings[i].Age += dt;
      if (rings[i].Age >= rings[i].Life) rings[i] = rings[--ringCount];
    }
    for (int i = particleCount - 1; i >= 0; i--)
    {
      ref var p = ref particles[i];
      p.Age += dt;
      if (p.Age >= p.Life)
      {
        particles[i] = particles[--particleCount];
        continue;
      }
      p.Pos += p.Velocity * dt;
      p.Velocity *= MathF.Max(0f, 1f - 2.5f * dt);
      p.Height = MathF.Max(0f, p.Height + p.Rise * dt);
      p.Rise -= 500f * dt;
    }
    for (int i = swipeCount - 1; i >= 0; i--)
    {
      swipes[i].Age += dt;
      if (swipes[i].Age >= swipes[i].Life) swipes[i] = swipes[--swipeCount];
    }
    for (int i = streakCount - 1; i >= 0; i--)
    {
      streaks[i].Age += dt;
      if (streaks[i].Age >= streaks[i].Life) streaks[i] = streaks[--streakCount];
    }
    for (int i = flashCount - 1; i >= 0; i--)
    {
      flashes[i].Age += dt;
      if (flashes[i].Age >= flashes[i].Life) flashes[i] = flashes[--flashCount];
    }
  }

  // ---- Events ----

  public void Process(List<SimEvent> events, Scene scene, int localHeroUnitId, BuildCache build)
  {
    foreach (var z in scene.TriggeredZones) AddFlash(z);
    scene.TriggeredZones.Clear();

    for (int i = 0; i < events.Count; i++)
    {
      var e = events[i];
      switch (e.Type)
      {
        case SimEventType.Damage:
          OnDamage(e, scene, localHeroUnitId);
          break;
        case SimEventType.Heal:
          if (e.Amount >= 1f && scene.TryGetPosition(e.Target, out var healAt, out var healedRadius))
          {
            var green = new Color(79, 255, 171);
            AddNumber(e.Target, healAt, HeightOf(scene, e.Target), e.Amount, GroupHeal, green, 20f, 0.5f);
            if (e.Amount >= 5f && scene.TryGetState(e.Target, out var healed) && healed.Kind == UnitKind.Hero)
              SparkAt(healAt + Spread(healedRadius * 2f), healedRadius * 2, 55f, green, 0.32f);
          }
          break;
        case SimEventType.ShieldGained:
          if (e.Amount >= 5f && scene.TryGetPosition(e.Target, out var shieldAt, out var shieldRadius))
          {
            AddNumber(e.Target, shieldAt, HeightOf(scene, e.Target), e.Amount, GroupShield, Palette.Shield, 18f, 0.5f);
            AddRing(shieldAt, shieldRadius * 0.5f, shieldRadius * 2.8f, Palette.Shield, 0.38f, 3f, 0.08f, SpellLight.Seal);
          }
          break;
        case SimEventType.Death:
          OnDeath(e, scene);
          break;
        case SimEventType.Cast:
          OnCast(e, scene, localHeroUnitId, build);
          break;
        case SimEventType.ProjectileHit:
        {
          var ability = Content.Abilities.Get(e.Def);
          var color = ability != null ? ProjectileRenderer.Emission(ability) : Color.White;
          if (ability?.Key == "mage.arclash")
          {
            ref var last = ref arcHits[(uint)e.Source % arcHits.Length];
            var end = scene.TryGetPosition(e.Target, out var victim, out _) ? victim : e.Pos;
            if (last.Id == e.Source) AddStreak(last.Pos, end, color, 56, 0.23f);
            last = (e.Source, end);
          }
          if ((e.Flags & SimEventFlags.Absorbed) != 0)
          {
            // Stopped by a guard: sparks off the shield and a word, at most a few a second per target.
            Burst(e.Pos, 30f, new Color(220, 230, 245), 6, 220f, 0.2f, 3f);
            if (time - lastBlockedText > 0.25f || e.Target != lastBlockedTarget)
            {
              AddText(e.Target, e.Pos, 70f, "Blocked", new Color(200, 214, 232), 18f, 0.7f);
              lastBlockedText = time;
              lastBlockedTarget = e.Target;
            }
          }
          else if (particlesThisFrame < MaxNewParticlesPerFrame) Burst(e.Pos, 30f, color, 4, 160f, 0.25f, 4f);
          break;
        }
        case SimEventType.DamageSummary:
          // The hits of one source and ability this tick that were not sent one by one: a running total over that patch of ground.
          if (e.Amount >= 1f)
          {
            var color = Palette.Damage(e.DamageType);
            if (e.IsCrit) AddNumber(CellKey(e.Pos, CrowdCritCell), e.Pos, 90f, e.Amount, GroupCrit, Gfx.Lighten(color, 0.2f), 24f, 0.6f, NumberPriority.Crit);
            else AddNumber(CellKey(e.Pos, CrowdNumberCell), e.Pos, 70f, e.Amount, GroupHit, color, 18f, 0.6f, NumberPriority.Crowd);
          }
          break;
        case SimEventType.DeathSummary:
          // Horde deaths not sent one by one: each vanished body pops (see PopVanished); a few sparks where they fell.
          if (particlesThisFrame < MaxNewParticlesPerFrame)
          {
            var look = UnitLook.For(UnitKind.Enemy, e.Def);
            Burst(e.Pos, 40f, look.Color, Math.Min(8, 2 + (int)e.Amount), 220f, 0.35f, 4f);
          }
          break;
        case SimEventType.ZoneTriggered:
          OnZone(e, scene, localHeroUnitId);
          break;
        case SimEventType.Spawned:
          // Horde enemies arrive by the hundred: they fade in instead of each getting a ring.
          if (Content.Enemies.Get(e.Def) is not { Rank: UnitRank.Fodder }) AddRing(e.Pos, 20f, 90f, Palette.Portal, 0.5f, 4f, 0.15f);
          break;
        case SimEventType.Dash:
          if (scene.TryGetState(e.Source, out var dasher))
          {
            var look = UnitLook.For(dasher.Kind, dasher.DefId);
            if (IsBlink(events, i, e.Source))
            {
              AddStreak(dasher.Position, e.Pos, Palette.Portal, 67, 0.24f);
              SparkAt(e.Pos, 62, 126, Palette.Portal, 0.32f);
              // A blink: it vanishes where it stood and reappears at the landing point.
              AddRing(e.Pos, dasher.Radius * 2.2f, dasher.Radius * 0.6f, Gfx.Lerp(look.Color, Color.White, 0.4f), 0.3f, 5f, 0f);
              Burst(e.Pos, 40f, Gfx.Lerp(look.Color, Color.White, 0.3f), 10, 160f, 0.35f, 4f);
            }
            else
            {
              var tint = dasher.Team == Team.Enemies ? Palette.Hostile : look.Color;
              AddStreak(dasher.Position, dasher.Position, tint, dasher.Radius * 1.55f, 0.25f, SpellLight.Ribbon, e.Source);
            }
          }
          break;
        case SimEventType.GoldGained:
        {
          int heroUnit = HeroUnitOf(scene.Current, e.Target);
          if (heroUnit != 0 && scene.TryGetPosition(heroUnit, out var goldAt, out _))
            AddText(heroUnit, goldAt, HeightOf(scene, heroUnit) + 30f, "+" + Fmt.Int((int)e.Amount) + " gold", Palette.Gold, 22f, 1.6f);
          break;
        }
        case SimEventType.HeroRevived:
          AddRing(e.Pos, 30f, 160f, Palette.Heal, 0.6f, 5f, 0.2f);
          Burst(e.Pos, 60f, Palette.Heal, 12, 220f, 0.6f, 5f);
          break;
        case SimEventType.HeroDowned:
          Burst(e.Pos, 40f, new Color(160, 160, 170), 14, 200f, 0.7f, 5f);
          if (e.Target == localHeroUnitId) AddShake(0.5f);
          break;
        case SimEventType.StatusApplied when (StatusType)e.Sub == StatusType.Stun:
          Burst(e.Pos, 80f, new Color(255, 236, 90), 5, 140f, 0.35f, 4f);
          break;
        case SimEventType.StatusApplied when (StatusType)e.Sub == StatusType.Marked:
          AddRing(e.Pos, 125f, 56f, new Color(55, 255, 174), 0.34f, 3f, 0.08f, SpellLight.Mark);
          break;
        case SimEventType.BossEnraged:
          AddRing(e.Pos, 60f, 420f, Palette.Hostile, 0.7f, 8f, 0.2f);
          AddShake(0.4f);
          break;
      }
    }
  }

  /// <summary>A dash that comes with a burst from the same unit somewhere else (where it stood) is a blink.</summary>
  private static bool IsBlink(List<SimEvent> events, int index, int unitId)
  {
    var e = events[index];
    for (int j = 0; j < events.Count; j++)
    {
      var o = events[j];
      if (o.Tick != e.Tick || o.Source != unitId || o.Type != SimEventType.ZoneTriggered) continue;
      if (NVector2.DistanceSquared(o.Pos, e.Pos) > 1f) return true;
    }
    return false;
  }

  private static int HeroUnitOf(Snapshot snapshot, int playerId) => snapshot.TryGetHero(playerId, out var hero) ? hero.UnitId : 0;

  private static float HeightOf(Scene scene, int unitId)
  {
    if (!scene.TryGetState(unitId, out var s)) return 80f;
    return s.Kind == UnitKind.Hero ? s.Radius * 3.6f + 20f : Pawns.BodyWidth(s) * 1.3f + 20f;
  }

  private void OnDamage(in SimEvent e, Scene scene, int localHero)
  {
    // Damage over time only glimmers; direct hits flash.
    scene.MarkHit(e.Target, (e.Flags & SimEventFlags.DoT) != 0 ? 0.4f : 1f);
    if (!scene.TryGetPosition(e.Target, out var at, out _)) return;
    bool absorbed = (e.Flags & SimEventFlags.Absorbed) != 0;
    if (e.Target == localHero)
    {
      if (scene.TryGetState(e.Target, out var me) && me.MaxHp > 0f)
      {
        float fraction = e.Amount / me.MaxHp;
        if (fraction > 0.04f) AddShake(MathF.Min(0.55f, fraction * 2.5f));
        Hurt = MathF.Min(1f, Hurt + fraction * 4f);
      }
      if (e.Amount >= 1f) AddNumber(e.Target, at, HeightOf(scene, e.Target), e.Amount, GroupTaken, new Color(255, 96, 86), 22f, 0.45f);
      return;
    }
    if (absorbed)
    {
      if (e.Amount >= 1f) AddNumber(e.Target, at, HeightOf(scene, e.Target), e.Amount, GroupShield, Palette.Shield, 17f, 0.4f);
      return;
    }
    if (e.Amount < 0.5f) return;
    bool crit = e.IsCrit;
    bool dot = (e.Flags & SimEventFlags.DoT) != 0;
    var color = Palette.Damage(e.DamageType);
    if (!dot && e.Source != 0 && e.Source == localHero && scene.TryGetPosition(e.Source, out var origin, out _))
    {
      var direction = MathX.SafeNormalize(at - origin, NVector2.UnitX);
      float force = crit || e.Amount >= 110f ? 12 : 5;
      // Only the strongest impulse wins. One area cast never stacks dozens of kicks.
      if (force > kickDirection.Length() * hitKick * hitKick)
      {
        kickDirection = direction * force;
        hitKick = 1f;
      }
    }
    bool known = scene.TryGetState(e.Target, out var target);
    bool towardsAlly = known && target.Team == Team.Players;
    if (towardsAlly) color = new Color(255, 140, 120);
    if (!dot && (crit || e.Source == localHero || target.Rank != UnitRank.Fodder) &&
        sparkCount < (target.Rank == UnitRank.Fodder ? 16 : 48))
    {
      var hitColor = !towardsAlly && Content.Abilities.Get(e.Def) is { } def ? ProjectileRenderer.Emission(def) : color;
      float radius = target.Rank == UnitRank.Fodder ? (crit ? 58 : 36) : (crit ? 101 : 69);
      SparkAt(at, target.Radius * 1.2f, radius, hitColor, crit ? 0.22f : 0.16f);
    }
    if (known && target.Rank == UnitRank.Fodder)
    {
      // Horde: numbers merge per patch of ground; a hit far above the usual one keeps its own.
      // Crits and big hits stay distinct from the totals but merge with their neighbours' (a small patch).
      bool big = e.Amount >= MathF.Max(60f, crowdHitAverage * 5f);
      crowdHitAverage += (MathF.Min(e.Amount, crowdHitAverage * 8f) - crowdHitAverage) * 0.02f;
      if (big) AddNumber(CellKey(at, CrowdCritCell), at, HeightOf(scene, e.Target), e.Amount, GroupCrit, Gfx.Lighten(color, 0.25f), 30f, 0.3f, NumberPriority.Big);
      else if (crit) AddNumber(CellKey(at, CrowdCritCell), at, HeightOf(scene, e.Target), e.Amount, GroupCrit, Gfx.Lighten(color, 0.2f), 25f, 0.3f, NumberPriority.Crit);
      else AddNumber(CellKey(at, CrowdNumberCell), at, 70f, e.Amount, dot ? GroupDot : GroupHit, dot ? Gfx.Darken(color, 0.1f) : color, dot ? 15f : 18f, 0.6f, NumberPriority.Crowd);
      return;
    }
    if (crit) AddNumber(e.Target, at, HeightOf(scene, e.Target), e.Amount, GroupCrit, Gfx.Lighten(color, 0.2f), 30f, 0.3f);
    else if (dot) AddNumber(e.Target, at, HeightOf(scene, e.Target), e.Amount, GroupDot, Gfx.Darken(color, 0.1f), 16f, 0.8f);
    else AddNumber(e.Target, at, HeightOf(scene, e.Target), e.Amount, GroupHit, color, 21f, 0.35f);
  }

  private void OnDeath(in SimEvent e, Scene scene)
  {
    scene.MarkDied(e.Target);
    var color = new Color(200, 200, 200);
    float radius = 30f;
    bool boss = false;
    if (scene.TryGetState(e.Target, out var s))
    {
      color = UnitLook.For(s.Kind, s.DefId).Color;
      radius = s.Radius;
      boss = s.Rank == UnitRank.Boss;
      if (s.Kind == UnitKind.Hero) return;
      if (s.Rank == UnitRank.Fodder)
      {
        // Horde: a quick pop of the sprite and a few sparks, nothing that scales badly.
        AddPop(scene.TryGetPosition(e.Target, out var where, out _) ? where : e.Pos, s.DefId, SpriteAtlas.FacingBucket(s.Facing), radius, color);
        if (particlesThisFrame < MaxNewParticlesPerFrame) Burst(e.Pos, radius, color, 3, 200f, 0.35f, 4f);
        return;
      }
    }
    int count = boss ? 60 : Math.Clamp((int)(radius / 3f), 8, 24);
    Burst(e.Pos, radius, color, count, boss ? 520f : 260f, boss ? 1.2f : 0.55f, boss ? 10f : 5f);
    AddRing(e.Pos, radius * 0.6f, radius * (boss ? 6f : 2.4f), Gfx.Lighten(color, 0.3f), boss ? 1f : 0.35f, boss ? 10f : 4f, 0.25f);
    if (boss) AddShake(0.7f);
  }

  private void OnCast(in SimEvent e, Scene scene, int localHero, BuildCache build)
  {
    var ability = Content.Abilities.Get(e.Def);
    if (ability == null || !scene.TryGetState(e.Source, out var caster)) return;
    scene.TryGetPosition(e.Source, out var from, out _);
    var color = ProjectileRenderer.Emission(ability);
    bool hostile = caster.Team == Team.Enemies;
    if (hostile) color = Gfx.Lerp(color, Palette.Hostile, 0.5f);
    var toAim = e.Pos - from;
    float angle = toAim.LengthSquared() > 1f ? MathF.Atan2(toAim.Y, toAim.X) : caster.Facing;

    var dir = MathX.FromAngle(angle);
    bool melee = (ability.Tags & AbilityTags.Melee) != 0;
    if (caster.Kind == UnitKind.Hero)
    {
      scene.MarkCast(caster.Id, dir * (melee ? 16f : -10f));
      var muzzle = from + dir * (caster.Radius + 16f);
      SparkAt(muzzle, 68f, ability.IsBasicAttack ? 54f : 78f, color, 0.16f);
      if (e.Source == localHero && ability.IsUltimate) trauma = MathF.Max(trauma, 0.32f);
    }

    if (melee && (ability.Tags & AbilityTags.Movement) == 0)
    {
      var basic = ability.IsBasicAttack && caster.Id == localHero ? build.Slot(0) : null;
      float reach = Aiming.Value(ability, basic, ability.AimRadiusValue, basic?.Range ?? ability.Range);
      float half = ability.Aim == AimShape.Cone ? ability.AimHalfAngleDeg * MathX.Deg2Rad : 0.7f;
      AddSwipe(from, angle, half, basic != null ? reach : MathF.Max(caster.Radius + 40f, MathF.Min(reach, 400f)), color, 0.26f);
    }
    else if ((ability.Tags & AbilityTags.Summon) != 0)
    {
      AddRing(e.Pos, 26, ability.IsUltimate ? 183 : 107, color, 0.62f, 4f, 0.08f, SpellLight.Vortex);
      Burst(e.Pos, 100, color, 14, 185, 0.56f, 5);
    }
    else if (ability.Targeting == TargetingType.Self)
    {
      AddRing(from, caster.Radius, caster.Radius + 80f, color, 0.3f, 5f, 0.12f);
    }
    else if (ability.Targeting == TargetingType.UnitAlly)
    {
      AddStreak(from, e.Pos, color, 44f, 0.42f, SpellLight.Ribbon);
      SparkAt(e.Pos, 78, 115, color, 0.31f);
    }
    else if (ability.Key == "mage.arclash") AddStreak(from, e.Pos, color, 67f, 0.28f);
    else if ((ability.Tags & AbilityTags.Projectile) != 0)
    {
      var muzzle = from + dir * (caster.Radius + 10f);
      for (int i = 0; i < 6; i++)
        AddParticle(muzzle, 50f, dir * (170f + 150f * Rand()) + Spread(165f), 60f, color, 0.23f, 4f);
    }
    else if (ability.Targeting == TargetingType.Ground && !hostile)
    {
      AddRing(e.Pos, 85f, 15f, color, 0.32f, 3f, 0f, SpellLight.Mark);
    }
  }

  private void OnZone(in SimEvent e, Scene scene, int localHero)
  {
    var visual = (ZoneVisual)e.Sub;
    float radius = MathF.Max(40f, e.Amount);
    var ability = Content.Abilities.Get(e.Def);
    var color = ability != null ? ProjectileRenderer.Emission(ability) : Palette.Friendly;
    switch (visual)
    {
      case ZoneVisual.Shockwave:
        var kind = ability?.Key switch
        {
          "vanguard.stomp" => SpellLight.Fracture,
          "vanguard.bellow" => SpellLight.Seal,
          "mage.flicker" => SpellLight.Storm,
          _ => SpellLight.Shock
        };
        AddRing(e.Pos, radius * 0.23f, radius, color, 0.49f, 7f, 0.15f, kind);
        Burst(e.Pos, radius * 0.55f, color, 19, radius * 1.7f, 0.48f, 5f);
        if (e.Source == localHero) trauma = MathF.Max(trauma, 0.35f);
        break;
      case ZoneVisual.Meteor:
      case ZoneVisual.Eruption:
        bool big = visual == ZoneVisual.Meteor || ability?.Key == "vanguard.rift";
        var blast = visual == ZoneVisual.Meteor ? new Color(255, 73, 12) : Palette.Fire;
        AddRing(e.Pos, radius * 0.22f, radius, blast, big ? 0.63f : 0.32f, big ? 10f : 4f, 0.17f,
          ability?.Key == "vanguard.rift" ? SpellLight.Fracture : SpellLight.Embers);
        SparkAt(e.Pos, 35, big ? 232 : 76, blast, big ? 0.29f : 0.17f);
        Burst(e.Pos, radius * 0.7f, new Color(255, 164, 47), big ? 38 : 10, radius * 2.1f, big ? 0.74f : 0.36f, big ? 7f : 4f);
        if (big && scene.TryGetPosition(localHero, out var me, out _) && NVector2.Distance(me, e.Pos) < radius + 720f)
          trauma = MathF.Max(trauma, 0.52f);
        break;
      case ZoneVisual.FrostNova:
        AddRing(e.Pos, 28, radius, new Color(71, 193, 255), 0.61f, 6, 0.19f, SpellLight.Shards);
        Burst(e.Pos, radius, Palette.Frost, 28, radius * 1.7f, 0.52f, 6);
        break;
      case ZoneVisual.Thicket:
      case ZoneVisual.Trap:
        AddRing(e.Pos, 10f, radius, color, 0.49f, 4f, 0.13f, SpellLight.Briars);
        Burst(e.Pos, radius, color, 10, radius, 0.39f, 4f);
        break;
      case ZoneVisual.Telegraph:
        // Extent can mean a line length or an entire room. The tracked flash has the real shape.
        Burst(e.Pos, MathF.Min(radius, 255) * 0.5f, Palette.TelegraphCore, 12, MathF.Min(radius, 360) * 1.2f, 0.4f, 5f);
        break;
      case ZoneVisual.FireGround:
        Burst(e.Pos, MathF.Min(radius, 240) * 0.5f, Palette.Fire, 10, MathF.Min(radius, 340), 0.5f, 5f);
        break;
      case ZoneVisual.HealingGround:
        AddRing(e.Pos, 25f, radius, color, 0.44f, 4f, 0.1f, SpellLight.Seal);
        break;
      case ZoneVisual.Beam:
      case ZoneVisual.Aura:
      case ZoneVisual.ObjectiveArea:
      case ZoneVisual.SpawnPortal:
        break;
      default:
        if (radius < 1500f) AddRing(e.Pos, radius * 0.3f, radius, color, 0.3f, 5f, 0.1f);
        break;
    }
  }

  // ---- Adding ----

  /// <summary>A key for a patch of ground (negative, so it never collides with a unit id).</summary>
  private static int CellKey(NVector2 at, float cell)
  {
    int x = (int)MathF.Floor(at.X / cell) & 0x7FFF;
    int y = (int)MathF.Floor(at.Y / cell) & 0x7FFF;
    return -1 - ((x << 15) | y);
  }

  /// <summary>Horde enemies that left the snapshot without a death event of their own (deaths folded into a summary): each pops where it stood.</summary>
  public void PopVanished(Scene scene)
  {
    foreach (var v in scene.VanishedFodder)
    {
      var look = UnitLook.For(UnitKind.Enemy, v.DefId);
      AddPop(v.Pos, v.DefId, SpriteAtlas.FacingBucket(v.Facing), v.Radius, look.Color);
    }
    scene.VanishedFodder.Clear();
  }

  private void AddPop(NVector2 at, int defId, int facing, float radius, Color color)
  {
    // A ring of slots: when every slot is busy the oldest pop makes room.
    int i;
    if (popCount < pops.Length) i = popCount++;
    else
    {
      i = popNext;
      popNext = (popNext + 1) % pops.Length;
    }
    pops[i] = new Pop { Pos = at, DefId = defId, Facing = facing, Radius = radius, Color = Gfx.Lerp(color, Color.White, 0.55f) };
  }

  /// <summary>How a number competes for room: the crowd's merged totals give way first, big hits never.</summary>
  private enum NumberPriority : byte { Crowd, Crit, Big, Normal }

  private void AddNumber(int target, NVector2 at, float height, float amount, byte group, Color color, float size, float window, NumberPriority priority = NumberPriority.Normal)
  {
    if (!ShowNumbers) return;
    // Merge into a fresh number on the same target and group: one growing number instead of a cloud.
    for (int i = textCount - 1; i >= 0; i--)
    {
      ref var t = ref texts[i];
      if (t.Target != target || t.Group != group || t.Text != null || t.Age > window) continue;
      t.Value += amount;
      // A number on one target restarts its float; a patch-of-ground total (negative key) keeps
      // floating away and a fresh one starts after the window: rolling totals, not a counter.
      if (target >= 0)
      {
        t.Age = MathF.Min(t.Age, 0.08f);
        t.Pos = at;
      }
      t.Color = color;
      return;
    }
    // Bounded: only so many new crowd numbers a frame, and they give way when the screen is busy.
    switch (priority)
    {
      case NumberPriority.Crowd:
        if (numbersThisFrame >= MaxNewNumbersPerFrame || textCount >= MaxLiveCrowdNumbers) return;
        numbersThisFrame++;
        break;
      case NumberPriority.Crit:
        if (critsThisFrame >= MaxNewCritsPerFrame || textCount >= MaxLiveCritNumbers) return;
        critsThisFrame++;
        break;
      case NumberPriority.Big:
        // The biggest hits on the crowd stay distinct, but even they are only so many a frame.
        if (bigThisFrame >= MaxNewBigPerFrame || textCount >= MaxLiveBigNumbers) return;
        bigThisFrame++;
        break;
    }
    ref var n = ref NewText();
    n = new FloatText
    {
      Pos = at,
      Height = height,
      Life = group == GroupCrit ? 1.1f : group == GroupDot ? 0.8f : 0.9f,
      Value = amount,
      Target = target,
      Group = group,
      Color = color,
      Size = size,
      Drift = (Rand() - 0.5f) * 60f,
    };
  }

  private void AddText(int target, NVector2 at, float height, string text, Color color, float size, float life)
  {
    ref var n = ref NewText();
    n = new FloatText { Pos = at, Height = height, Life = life, Target = target, Group = GroupText, Color = color, Size = size, Text = text };
  }

  private ref FloatText NewText()
  {
    if (textCount == texts.Length)
    {
      // Drop the oldest.
      int oldest = 0;
      for (int i = 1; i < textCount; i++)
        if (texts[i].Age / texts[i].Life > texts[oldest].Age / texts[oldest].Life) oldest = i;
      return ref texts[oldest];
    }
    return ref texts[textCount++];
  }

  private void AddRing(NVector2 at, float from, float to, Color color, float life, float thickness, float fillAlpha, SpellLight light = SpellLight.Shock)
  {
    int i = ringCount < rings.Length ? ringCount++ : (int)(Rand() * rings.Length) % rings.Length;
    rings[i] = new Ring { Pos = at, From = from, To = to, Life = life, Thickness = thickness, FillAlpha = fillAlpha, Color = color, Light = light };
  }

  private void AddSwipe(NVector2 at, float angle, float half, float radius, Color color, float life)
  {
    int i = swipeCount < swipes.Length ? swipeCount++ : 0;
    swipes[i] = new Swipe { Pos = at, Angle = angle, HalfAngle = half, Radius = radius, Color = color, Life = life };
  }

  private void SparkAt(NVector2 at, float height, float size, Color color, float life)
  {
    int i = sparkCount < sparks.Length ? sparkCount++ : 0;
    sparks[i] = new Spark { Pos = at, Height = height, Size = size, Color = color, Life = life, Angle = Rand() * 1.5f };
  }

  private void AddStreak(NVector2 from, NVector2 to, Color color, float width, float life, SpellLight light = SpellLight.Arc, int dashUnit = 0)
  {
    int i = streakCount < streaks.Length ? streakCount++ : 0;
    streaks[i] = new Streak { From = from, To = to, DashUnit = dashUnit, Color = color, Width = width, Life = life, Light = light };
  }

  /// <summary>The burst of delayed zones that just went off: the hostile ones, or ours.</summary>
  public void DrawZoneFlashes(ShapeBatch g, float px, bool friendly)
  {
    for (int i = 0; i < flashCount; i++)
    {
      ref var f = ref flashes[i];
      var z = f.Zone;
      bool hostile = z.Team == Team.Enemies;
      if (hostile == friendly) continue;
      float t = f.Age / f.Life;
      var color = hostile ? new Color(255, 236, 220) : Gfx.Lighten(ZoneRenderer.FriendlyColor(z.Visual), 0.5f);
      var pos = new Vector2(z.Position.X, z.Position.Y);
      ZoneRenderer.Fill(g, z.Shape, pos, z.Angle, z.Radius, z.InnerRadius, z.Length, z.Width, z.HalfAngle, Gfx.A(color, (hostile ? 0.5f : 0.23f) * (1f - t)), 1f);
      ZoneRenderer.Outline(g, z.Shape, pos, z.Angle, z.Radius * (1f + 0.08f * t), z.InnerRadius, z.Length, z.Width, z.HalfAngle,
        Gfx.A(hostile ? Palette.Telegraph : color, 1f - t), (6f - 3f * t) * px);
    }
  }

  private void AddFlash(in ZoneState z)
  {
    int i = flashCount < flashes.Length ? flashCount++ : 0;
    flashes[i] = new Flash { Zone = z, Life = 0.3f };
  }

  private void AddParticle(NVector2 at, float height, NVector2 velocity, float rise, Color color, float life, float size)
  {
    // Bounded: whatever happens in one frame, only so many new particles.
    if (++particlesThisFrame > MaxNewParticlesPerFrame * 2) return;
    int i = particleCount < particles.Length ? particleCount++ : (int)(Rand() * particles.Length) % particles.Length;
    particles[i] = new Particle { Pos = at, Height = height, Velocity = velocity, Rise = rise, Color = color, Life = life * (0.7f + 0.6f * Rand()), Size = size };
  }

  private void Burst(NVector2 at, float radius, Color color, int count, float speed, float life, float size)
  {
    for (int i = 0; i < count; i++)
    {
      float a = Rand() * MathF.Tau;
      var dir = new NVector2(MathF.Cos(a), MathF.Sin(a));
      AddParticle(at + dir * radius * 0.4f * Rand(), 20f + 40f * Rand(), dir * speed * (0.4f + 0.6f * Rand()), 180f + 220f * Rand(), color, life, size * (0.7f + 0.6f * Rand()));
    }
  }

  private NVector2 Spread(float amount) => new((Rand() - 0.5f) * amount, (Rand() - 0.5f) * amount);

  private float Rand()
  {
    random ^= random << 13;
    random ^= random >> 17;
    random ^= random << 5;
    return (random & 0xFFFFFF) / 16777216f;
  }

  // ---- Drawing ----

  internal void DrawLights(QuadBatch q)
  {
    for (int i = 0; i < ringCount; i++)
    {
      ref var r = ref rings[i];
      float t = r.Age / r.Life;
      float extent = MathHelper.Lerp(r.To, r.From, (1 - t) * (1 - t)) / 0.83f;
      if (extent < 4f) continue;
      q.Light(Pawns.ToXna(r.Pos), extent, r.Light, r.Color * (0.78f * (1 - t)));
    }
  }

  /// <summary>Swings and tethers have to carry across a dense crowd. Warning edges draw last.</summary>
  internal void DrawAttacks(QuadBatch q, Camera camera)
  {
    for (int i = 0; i < swipeCount; i++)
    {
      ref var s = ref swipes[i];
      float t = s.Age / s.Life;
      float travel = 1f - MathF.Pow(MathF.Max(0, 0.9f - t * 1.65f), 3);
      float half = s.HalfAngle * travel;
      float angle = s.Angle - s.HalfAngle + half;
      float r = s.Radius * (1f + 0.24f * travel);
      var at = Pawns.ToXna(s.Pos);
      q.AddRotated(at, -r, -r, r, r, MathF.Cos(angle), MathF.Sin(angle),
        UvRect.Light(SpellLight.Slash), s.Color * (1f - t*t), half);
      var tip = at + Pawns.ToXna(MathX.FromAngle(angle + half)) * (r * 0.8f);
      q.Light(tip, r * 0.28f, SpellLight.Glint, s.Color * (1f - t));
    }
    for (int i = 0; i < streakCount; i++)
    {
      ref var streak = ref streaks[i];
      var d = streak.To - streak.From;
      float length = d.Length();
      if (length < 1f) continue;
      float t = streak.Age / streak.Life;
      float w = MathF.Min(streak.Width, length * 0.55f);
      var at = Pawns.ToXna(streak.From);
      at.Y -= 45f * camera.HeightScale / camera.GroundSquash;
      q.AddRotated(at, 0, -w, length, w, d.X / length, d.Y / length,
        UvRect.Light(streak.Light), streak.Color * (1f - t), streak.From.X % 47f);
    }
  }

  public void TrackMotion(Scene scene, Soundscape sounds)
  {
    // The dash event gives the requested endpoint. A wall or a stun may stop it early.
    for (int i = 0; i < streakCount; i++)
    {
      ref var streak = ref streaks[i];
      if (streak.DashUnit == 0) continue;
      int index = scene.IndexOf(streak.DashUnit);
      if (index < 0) continue;
      ref var movingUnit = ref scene.Units[index];
      streak.To = movingUnit.Pos;
      if (movingUnit.S.Action == UnitAction.Dashing) streak.Age = 0;
      else streak.DashUnit = 0;
    }

    var heroes = scene.Current;
    for (int i = 0; i < heroes.HeroCount; i++)
    {
      ref var h = ref heroes.Heroes[i];
      int slot = h.PlayerId;
      int unit = scene.IndexOf(h.UnitId);
      if ((uint)slot >= walking.Length || unit < 0) continue;
      ref var u = ref scene.Units[unit];
      var step = u.Pos - footsteps[slot];
      bool dash = u.S.Action == UnitAction.Dashing;
      bool moving = dash || u.S.Action == UnitAction.Moving;
      float spacing = dash ? 38f : 71f;
      if (moving && walking[slot] && step.LengthSquared() < spacing * spacing) continue;
      if (moving && walking[slot] && step.LengthSquared() < 200f * 200f)
      {
        if (!dash && unit == scene.LocalHeroIndex) sounds.Footstep();
        var trail = Palette.Player(slot);
        int n = dash ? 5 : 2;
        for (int j = 0; j < n; j++)
          AddParticle(u.Pos - step * Rand() + Spread(27), 8, Spread(85) - step, dash ? 150 : 66,
            trail, dash ? 0.29f : 0.22f, dash ? 5 : 3.2f);
      }
      footsteps[slot] = u.Pos;
      walking[slot] = moving;
    }
  }

  /// <summary>
  /// Ground effects over the units. With a crowd on screen (<paramref name="crowd"/>), the bursts of
  /// our own zones are left out: <see cref="DrawZoneFlashes"/> draws them under the crowd instead.
  /// </summary>
  public void DrawGround(ShapeBatch g, float px, bool crowd = false)
  {
    DrawZoneFlashes(g, px, friendly: false);
    if (!crowd) DrawZoneFlashes(g, px, friendly: true);
    for (int i = 0; i < ringCount; i++)
    {
      ref var r = ref rings[i];
      float t = r.Age / r.Life;
      float ease = 1f - (1f - t) * (1f - t);
      float radius = r.From + (r.To - r.From) * ease;
      var pos = new Vector2(r.Pos.X, r.Pos.Y);
      if (r.FillAlpha > 0f) g.FillCircle(pos, radius, Gfx.A(r.Color, r.FillAlpha * 0.4f * (1f - t)));
      g.BorderCircle(pos, radius, Gfx.A(r.Color, (1f - t) * 0.65f), r.Thickness * 0.35f * (1f - 0.5f * t) * px);
    }
  }

  /// <summary>Death pops and particles, as sprites (after the units).</summary>
  public void DrawSprites(QuadBatch q, SpriteAtlas atlas, Camera camera)
  {
    var map = camera.Map;
    float ppu = map.Scale;
    for (int i = 0; i < popCount; i++)
    {
      ref var pop = ref pops[i];
      int index = atlas.Figure(pop.DefId, pop.Facing, true);
      if (index < 0) continue;
      ref readonly var cell = ref atlas[index];
      float t = pop.Age / PopLife;
      float k = ppu / cell.Scale;
      float grow = 1f + 0.5f * t;
      var ground = new Vector2(pop.Pos.X * map.Scale + map.OffsetX, pop.Pos.Y * map.ScaleY + map.OffsetY);
      // Swell around the middle of the body, not the feet.
      float middle = -Pawns.BodyWidth(pop.Radius, UnitKind.Enemy) * 0.5f * ppu;
      float cy = ground.Y + middle;
      float x0 = ground.X + cell.Left * k * grow, x1 = ground.X + cell.Right * k * grow;
      float y0 = cy + (cell.Top * k - middle) * grow, y1 = cy + (cell.Bottom * k - middle) * grow;
      float alpha = (1f - t) * (1f - t);
      q.Add(x0, y0, x1, y1, cell.Uv, WorldRenderer.Premultiply(pop.Color, alpha));
    }
    for (int i = 0; i < sparkCount; i++)
    {
      ref var spark = ref sparks[i];
      float t = spark.Age / spark.Life;
      float radius = spark.Size * ppu * (1.14f - 0.67f*t);
      float angle = spark.Angle + t*0.42f;
      var at = camera.WorldToScreen(spark.Pos, spark.Height);
      q.AddRotated(at, -radius, -radius, radius, radius, MathF.Cos(angle), MathF.Sin(angle),
        UvRect.Light(SpellLight.Glint), spark.Color * ((1f - t) * 0.84f));
    }
    ref readonly var dot = ref atlas[atlas.Dot];
    const float unit = 32f / 24f;
    for (int i = 0; i < particleCount; i++)
    {
      ref var p = ref particles[i];
      float t = p.Age / p.Life;
      var at = new Vector2(p.Pos.X * map.Scale + map.OffsetX, p.Pos.Y * map.ScaleY + map.OffsetY - p.Height * map.Rise);
      float r = MathF.Max(1.2f, p.Size * ppu * (1f - 0.6f * t)) * unit;
      float angle = MathF.Atan2(p.Velocity.Y * camera.GroundSquash - p.Rise * camera.HeightScale, p.Velocity.X);
      if (p.Size >= 4.5f && i < 180)
        q.Light(at, 5f * r, SpellLight.Glow, p.Color * (0.49f * (1f - t)));
      q.AddRotated(at, -r * (4.8f - 2f*t), -r * 0.73f, r, r * 0.73f, MathF.Cos(angle), MathF.Sin(angle),
        dot.Uv, WorldRenderer.Premultiply(Gfx.Lighten(p.Color, 0.32f), 1f - t * t));
    }
  }

  /// <summary>Floating numbers and texts (UI pass, so they sit above everything in the world).</summary>
  public void DrawTexts(Ui ui, Camera camera)
  {
    float scale = ui.Scale;
    for (int i = 0; i < textCount; i++)
    {
      ref var t = ref texts[i];
      float k = t.Age / t.Life;
      float rise = (t.Group == GroupText ? 70f : 55f) * (1f - (1f - k) * (1f - k));
      var screen = camera.WorldToScreen(t.Pos, t.Height + rise) / scale;
      screen.X += t.Drift * k * 0.3f;
      float alpha = k < 0.7f ? 1f : 1f - (k - 0.7f) / 0.3f;
      string text = t.Text ?? (t.Group == GroupHeal || t.Group == GroupShield ? Fmt.Plus((int)MathF.Ceiling(t.Value)) : Fmt.Int((int)MathF.Ceiling(t.Value)));
      float punch = MathF.Max(0, 1f - t.Age * 5.5f);
      float size = t.Size + MathF.Round(punch * punch * (t.Group == GroupCrit ? 12f : 4f));
      screen.Y -= MathF.Sin(MathF.Min(t.Age * 6f, 1f) * MathF.PI) * (t.Group == GroupCrit ? 13f : 5f);
      ui.TextCenteredShadow(text, screen.X, screen.Y, size, t.Color, alpha);
    }
  }
}
