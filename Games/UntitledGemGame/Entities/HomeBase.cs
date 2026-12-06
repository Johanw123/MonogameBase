using MonoGame.Extended;
using System;
using System.Collections.Generic;
using System.Linq;
using MonoGame.Extended.Collisions;
using UntitledGemGame.Screens;
using MonoGame.Extended.ECS;
using JapeFramework.Helpers;
using Microsoft.Xna.Framework;
using Gum.Forms.Controls;
using Gum.Wireframe;
using MonoGameGum;
using AsyncContent;
using Microsoft.Xna.Framework.Graphics;
using RenderingLibrary.Graphics;
using MonoGameGum.ExtensionMethods;
using UntitledGemGame.Systems;
using Gum.Forms;
using MonoGame.Extended.Input;
using JapeFramework;
using Gum.Converters;
using System.Collections.Concurrent;
using System.Transactions;
using Serilog;
using Gum.GueDeriving;
using GUI.Shared.Helpers;
using JapeFramework.DataStructures;
using System.Runtime.InteropServices;

namespace UntitledGemGame.Entities
{
  public abstract class IHomeBaseAbility
  {
    public int CooldownTime = 5000;
    private double cooldownRemainder;
    public void AdvanceCooldown(double milliseconds)
    {
      double elapsed = Math.Max(0, milliseconds) + cooldownRemainder;
      int whole = (int)Math.Min(int.MaxValue, elapsed);
      cooldownRemainder = elapsed - whole;
      CooldownTime = (int)Math.Max(0, (long)CooldownTime - whole);
      if (CooldownTime == 0) cooldownRemainder = 0;
    }
    protected virtual int BaseCooldownMilliseconds => 5000;
    protected virtual float CooldownMultiplier => 1f;
    protected virtual SignalKind? CooldownSignal => null;
    public int MaxCooldownTime => Math.Max(1, (int)(BaseCooldownMilliseconds
      * UpgradeManager.Instance.Signals.CooldownMultiplier
      * (CooldownSignal is SignalKind kind ? UpgradeManager.Instance.Signals.ReductionMultiplier(kind) : 1)
      / (CooldownMultiplier * UpgradeManager.Instance.UGM.AllAbilityCooldown)));
    public int DurationTime = 0;
    public virtual int DurationTimeMax => 1000;

    public virtual int Level => 0;

    public bool IsActive => DurationTime > 0;
    public abstract void Activate();
    public abstract void Deactivate();

    public const double MulticastIntervalSeconds = 0.25;
    private static readonly long MulticastIntervalTicks = TimeSpan.FromSeconds(MulticastIntervalSeconds).Ticks;
    private readonly List<long> pendingMulticastCasts = new();
    private long multicastClockTicks;

    // Unequipping/resetting must also cancel work that outlives the active timer.
    public virtual void Cancel()
    {
      cooldownRemainder = 0;
      pendingMulticastCasts.Clear();
      Deactivate();
      DurationTime = 0;
      CooldownTime = MaxCooldownTime;
    }

    // Roll once, cast immediately, then queue the remaining casts at a fixed cadence.
    // Cooldown/duration belong to the original activation, not each queued echo.
    public int ActivateWithMulticast(bool unlocked, int level, double rollPercent)
      => ActivateWithCasts(MulticastTable.GetCastCount(unlocked, level, rollPercent));

    public int ActivateWithCasts(int castCount)
    {
      castCount = Math.Max(1, castCount);
      Activate();
      for (int cast = 1; cast < castCount; ++cast)
        pendingMulticastCasts.Add(multicastClockTicks + cast * MulticastIntervalTicks);
      DurationTime = DurationTimeMax;
      if (DurationTimeMax <= 0)
      {
        DurationTime = 0;
        CooldownTime = MaxCooldownTime;
      }
      return castCount;
    }

    public void Update(GameTime gameTime)
    {
      long targetTicks = multicastClockTicks + gameTime.ElapsedGameTime.Ticks;
      while (pendingMulticastCasts.Count > 0)
      {
        int nextIndex = 0;
        for (int i = 1; i < pendingMulticastCasts.Count; ++i)
          if (pendingMulticastCasts[i] < pendingMulticastCasts[nextIndex]) nextIndex = i;
        long nextTicks = pendingMulticastCasts[nextIndex];
        if (nextTicks > targetTicks) break;
        // Advance existing effects only as far as the next cast. A long frame
        // must not age a newly created net/Spiral by the whole frame duration.
        UpdateEffects(new GameTime(
          gameTime.TotalGameTime - TimeSpan.FromTicks(targetTicks - nextTicks),
          TimeSpan.FromTicks(nextTicks - multicastClockTicks)));
        multicastClockTicks = nextTicks;
        pendingMulticastCasts.RemoveAt(nextIndex);
        Activate();
      }
      long remainingTicks = targetTicks - multicastClockTicks;
      UpdateEffects(remainingTicks == gameTime.ElapsedGameTime.Ticks ? gameTime
        : new GameTime(gameTime.TotalGameTime, TimeSpan.FromTicks(remainingTicks)));
      multicastClockTicks = targetTicks;
    }

    protected virtual void UpdateEffects(GameTime gameTime)
    {
    }

    public virtual string IconPath => "Textures/GUI/icon.jpg";
  }

  public class EmptyAbility : IHomeBaseAbility
  {
    public override string IconPath => "Textures/GUI/icon.png";

    public EmptyAbility()
    {
      CooldownTime = 0;
      DurationTime = 0;
    }

    public override void Activate()
    {
    }

    public override void Deactivate()
    {
    }
  }

  public class SpeedboostAbility : IHomeBaseAbility
  {
    public override string IconPath => "Textures/scifi_icons/icon_accuracy/18_accuracy.png";
    public override int Level => UpgradeManager.Instance.UGA.Speedboost;

    public float BonusMoveSpeed => Level switch
    {
      1 => 1.5f,
      2 => 2.0f,
      3 => 3.0f,
      _ => 1.0f,
    };

    public override int DurationTimeMax => Level switch
    {
      1 => 5000,
      2 => 7000,
      3 => 10000,
      _ => 0,
    };

    public override void Activate()
    {
      AudioManager.Instance.PlaySound(SoundEvent.AbilitySpeedboostActivate);
      HomeBase.BonusMoveSpeed += BonusMoveSpeed;
    }

    public override void Deactivate()
    {
      HomeBase.BonusMoveSpeed = 1.0f;
    }
  }

  public class MagnetAbility : IHomeBaseAbility
  {
    public override string IconPath => "Textures/scifi_icons/icon_power/11_power.png";
    public override int Level => UpgradeManager.Instance.UGA.HomebaseMagnetizer;
    protected override int BaseCooldownMilliseconds => BaseStats.HomebaseMagnetizerCooldownMilliseconds;
    protected override float CooldownMultiplier => UpgradeManager.Instance.UGA.HomebaseMagnetizerCooldown;
    public override int DurationTimeMax => UpgradeManager.Instance.UGA.HomebaseMagnetizerDuration;
    public const float AddedMagnetPower = 50f;

    private Random random = new Random();

    public override void Activate()
    {
      AudioManager.Instance.PlaySound(SoundEvent.AbilityMagnetActivate);
      HomeBase.BonusMagnetPower += AddedMagnetPower;
      HomeBase.BonusHarvesterMagnetPower += AddedMagnetPower;

      if (UpgradeManager.Instance.UGA.MagnetizerBeacons)
      {
        var range = random.NextSingle(175.0f, 225.0f);
        var angleOffset = random.NextSingle(0, 360.0f);

        for (int j = 0; j < 6; j++)
        {
          float angle = MathHelper.ToRadians(((float)j / (float)6) * 360.0f) + MathHelper.ToRadians(angleOffset);
          Vector2 direction = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
          // EntityFactory.Instance.CreateGem(basePos + direction * range, upgradeGem ? GemTypes.LightGreen : GemTypes.Red, (uint)(upgradeGem ? 3 : 1));
          EntityFactory.Instance.CreateBeacon(UntitledGemGameGameScreen.HomeBasePos + direction * range);
        }
      }
    }

    public override void Deactivate()
    {
      HomeBase.BonusMagnetPower = 0.0f;
      HomeBase.BonusHarvesterMagnetPower = 0.0f;
      EntityFactory.Instance.DestroyBeacons();
    }
  }

  public partial class ChainLightningAbility : IHomeBaseAbility
  {
    public override string IconPath => "Textures/scifi_icons/icon_power/12_power.png";
    public override int Level => UpgradeManager.Instance.UGA.ChainMagnetizer;
    protected override int BaseCooldownMilliseconds => BaseStats.ChainMagnetizerCooldownMilliseconds;
    protected override float CooldownMultiplier => UpgradeManager.Instance.UGA.ChainMagnetizerCooldown;
    protected override SignalKind? CooldownSignal => SignalKind.ChainCooldown;
    // Pulls own their lifetime; recharge starts immediately and can overlap them.
    public override int DurationTimeMax => 0;

    private struct ActiveChain
    {
      public int EntityId;
      public Gem Gem;
      public ulong GemLifetime;
      public LineShape Line;
      public Vector2 StartPos;       // Target starting position when pull begins
      public Vector2 TargetPos;
      public float ElapsedTime;      // Time active in seconds
      public Vector2? ParentStart;
      public float Delay;
      public float Duration;         // Fixed time to reach target (e.g. 0.4 seconds)

      public ActiveChain(Gem gem, LineShape line, Vector2 startPos, Vector2 targetPos, float duration = 1.0f)
      {
        EntityId = gem.Id;
        Gem = gem;
        GemLifetime = gem.LifetimeVersion;
        Line = line;
        StartPos = startPos;
        TargetPos = targetPos;
        ElapsedTime = 0.0f;
        Duration = duration;
      }
    }

    private readonly List<ActiveChain> _activeChains = new(MAX_CHAIN_GEMS);
    private readonly List<(Vector2 Target, float Remaining, int Wave)> pendingAftershocks = new();
    private const int MaxAftershockWaves = 4;
    private static float ReactionRadius => Math.Clamp(UpgradeManager.Instance.UGA.ChainReactionReach, 0, 300);
    private const float ReactionDelay = 0.25f;
    private readonly Random m_random = new Random();
    private const int MAX_CHAIN_GEMS = 100;
    public int GemCount => int.Clamp(UpgradeManager.Instance.UGA.ChainMagnetizerCount, 1, MAX_CHAIN_GEMS);
    private readonly int[] _gemGrabBuffer = new int[MAX_CHAIN_GEMS];

    // public static Dictionary<int, LineShape> TargetLines = new();
    // public static Dictionary<int, LineShape> TargetLines = new();
    public static ConcurrentDictionary<int, LineShape> TargetLines = new();
    protected override void UpdateEffects(GameTime gameTime)
    {
      float dt = (float)gameTime.GetElapsedSeconds();
      UpdateConstellations(dt);
      // Run delayed claims on the game thread so cancellation cannot race a timer callback.
      for (int i = pendingAftershocks.Count - 1; i >= 0; i--)
      {
        var pending = pendingAftershocks[i];
        pending.Remaining -= dt;
        if (pending.Remaining > 0)
        {
          pendingAftershocks[i] = pending;
          continue;
        }
        pendingAftershocks.RemoveAt(i);
        int gemIndex = HarvesterCollectionSystem.Instance.flatSpatialHash.GetRandomActiveGemIndex(m_random);
        if (gemIndex != -1)
          StartChain(gemIndex, pending.Target,
            Color.Lerp(Color.Red, Color.White, (pending.Wave - 1) / 3f), pending.Wave);
      }
      if (_activeChains.Count == 0) return;

      // Iterate backwards so we can safely remove finished gems
      for (int i = _activeChains.Count - 1; i >= 0; i--)
      {
        // NOTE: Use ref if Chain is a struct, otherwise changes to ElapsedTime won't persist!
        ref var chain = ref CollectionsMarshal.AsSpan(_activeChains)[i];
        int entityId = chain.EntityId;

        var gemComp = chain.Gem;

        if (!gemComp.MatchesLifetime(entityId, chain.GemLifetime) || gemComp.WasClicked
          || gemComp.PickedUp)
        {
          RemoveChainAt(i, entityId);
          continue;
        }

        // 1. Advance chain time (seconds)
        chain.ElapsedTime += dt;

        // 2. Calculate progress [0.0 to 1.0]
        float progress = Math.Clamp((chain.ElapsedTime - chain.Delay) / chain.Duration, 0f, 1f);

        // 3. Resolve target position
        Vector2 targetPos = chain.TargetPos;

        // 4. Quintic Ease-Out Yank
        // Covers ~80% of the distance almost instantly, then snaps taut.
        float inv = 1.0f - progress;
        float easedProgress = 1.0f - (inv * inv * inv * inv * inv);

        if (gemComp.PullingOnGpu)
          chain.Line.Start = Vector2.Lerp(chain.StartPos, targetPos, easedProgress);
        else
        {
          gemComp.MoveByChain(Vector2.Lerp(chain.StartPos, targetPos, easedProgress));
          chain.Line.Start = gemComp.BoundingCircle.Center;
        }

        // 5. Update visual debug lines
        chain.Line.End = chain.ParentStart.HasValue
          ? Vector2.Lerp(chain.ParentStart.Value, targetPos, easedProgress) : targetPos;

        // 6. Complete chain when duration is reached
        if (progress >= 1.0f)
        {
          gemComp.EndGpuPull();
          RemoveChainAt(i, entityId);
        }
      }
    }
    // public override void Update(GameTime gameTime)
    // {
    //   if (_activeChains.Count == 0) return;
    //
    //   float dt = (float)gameTime.GetElapsedSeconds();
    //   float speedDt = 6.0f * dt; // Pre-calculate multiplier for the frame
    //
    //   // Iterate backwards so we can safely remove finished gems without allocations
    //   for (int i = _activeChains.Count - 1; i >= 0; i--)
    //   {
    //     var chain = _activeChains[i];
    //     int entityId = chain.EntityId;
    //
    //     var gem = HarvesterCollectionSystem.Instance.GetEntityP(entityId);
    //     if (gem == null)
    //     {
    //       RemoveChainAt(i, entityId);
    //       continue;
    //     }
    //
    //     // Cache components locally (1 lookup instead of 3)
    //     var transform = gem.Get<Transform2>();
    //     var gemComp = gem.Get<Gem>();
    //
    //     if (transform == null || gemComp == null || (gemComp.PickedUp && chain.TargetTransform == null))
    //     {
    //       RemoveChainAt(i, entityId);
    //       continue;
    //     }
    //
    //     Vector2 gemPos = transform.Position;
    //     Vector2 targetPos = chain.TargetPos;
    //
    //     if (chain.TargetTransform != null)
    //       targetPos = chain.TargetTransform.Position;
    //
    //     Vector2 delta = targetPos - gemPos;
    //
    //     // OPTIMIZATION: Use LengthSquared() < 100f (10^2) instead of Distance() < 10f
    //     // Saves a Math.Sqrt calculation!
    //     if (delta.LengthSquared() < 100.0f)
    //     {
    //       RemoveChainAt(i, entityId);
    //     }
    //     else
    //     {
    //       // MATH TRICK: (delta / distance) * speed * distance == delta * speed
    //       // Zero Sqrt calls required!
    //       transform.Position += delta * speedDt;
    //
    //       if (TargetLines.TryGetValue(entityId, out var line))
    //       {
    //         line.Start = transform.Position;
    //         line.End = targetPos;
    //       }
    //     }
    //   }
    // }

    private void RemoveChainAt(int index, int entityId)
    {
      var chain = _activeChains[index];
      var gem = chain.Gem;
      var grid = HarvesterCollectionSystem.Instance.flatSpatialHash;
      // A chain cut short leaves the gem where it appears.
      if (gem.MatchesLifetime(entityId, chain.GemLifetime)) gem.TakeOverPull();
      if (gem.MatchesLifetime(entityId, chain.GemLifetime) && !gem.PickedUp && !gem.WasClicked
        && (uint)gem.GridIndex < (uint)grid.MaxCapacity)
      {
        ref var data = ref grid.Gems[gem.GridIndex];
        if (data.IsActive && data.EntityId == entityId && data.ClaimState == 1)
          HarvesterCollectionSystem.Instance.flatSpatialHash.ReleaseClaim(gem.GridIndex);
      }
      // Order does not matter. Avoid shifting every remaining pull on completion.
      int lastIndex = _activeChains.Count - 1;
      if (index != lastIndex)
        _activeChains[index] = _activeChains[lastIndex];
      _activeChains.RemoveAt(lastIndex);
      // An ID can already belong to a new chain; remove only this chain's line.
      TargetLines.TryRemove(new KeyValuePair<int, LineShape>(entityId, chain.Line));
    }

    private void AddChain(int gemGridIndex, Vector2 targetPos, bool isPrimaryChain, Color color)
      => StartChain(gemGridIndex, targetPos, color, isPrimaryChain ? 0 : -1);

    private bool StartChain(int gemGridIndex, Vector2 targetPos, Color color, int wave,
      int depth = 0, Vector2? parentStart = null, bool netCapture = false, bool deferReaction = false)
    {
      var grid = HarvesterCollectionSystem.Instance.flatSpatialHash;
      if ((uint)gemGridIndex >= (uint)grid.MaxCapacity) return false;
      ref GemData gem = ref grid.Gems[gemGridIndex];
      var id = gem.EntityId;
      var visualGem = HarvesterCollectionSystem.Instance.GetEntityP(id)?.Get<Gem>();
      if (visualGem == null || !visualGem.IsLive || visualGem.Id != id
        || visualGem.GridIndex != gemGridIndex || !gem.IsActive || gem.ClaimState != 0) return false;

      int charge = SignalStats.ChainValue;
      if (charge > 0 && !visualGem.HasResidualCharge)
      {
        visualGem.BaseValue = AbilityGemValue.AddBonus(visualGem.BaseValue,
          wave == 0 ? charge : charge / 2);
        grid.SetGemValue(gemGridIndex, visualGem.BaseValue);
        visualGem.HasResidualCharge = true;
      }
      if (RenderGemSystem.Instance?.DrawsGpuCollection == true) visualGem.SettleForPull();
      var start = new Vector2(gem.X, gem.Y);
      gem.ClaimState = 1;
      grid.RemoveFromQueries(gemGridIndex);
      bool reaction = UpgradeManager.Instance.UGA.ChainMagnetizerChainReaction;
      var line = new LineShape(start, parentStart ?? targetPos, 0.01f, color, color);
      if (!netCapture) TargetLines[id] = line;
      var chain = new ActiveChain(visualGem, line, start, targetPos,
        duration: MathF.Pow(0.8f, Math.Max(0, wave)) / Math.Max(1f, UpgradeManager.Instance.UGA.ChainPullSpeed))
      {
        ParentStart = parentStart,
        Delay = reaction ? ReactionDelay : 0f
      };
      // The shader draws the pull; UpdateEffects only follows it for the chain line.
      visualGem.BeginGpuPull(targetPos, chain.Delay, chain.Duration);
      _activeChains.Add(chain);

      if (reaction && depth < (UpgradeManager.Instance.UGA.ChainAvalanche ? 3 : 2) && !netCapture && !deferReaction)
        StartReaction(start, targetPos, wave, depth);

      var upgrades = UpgradeManager.Instance.UGA;
      if (!netCapture && depth == 0 && wave >= 0 && upgrades.ChainMagnetizerAftershock
        && (wave == 0 || upgrades.ChainMagnetizerSuperconductor && wave < MaxAftershockWaves)
        && RandomHelper.PercentChance((int)(upgrades.ChainMagnetizerAftershockChance * MathF.Pow(0.6f, wave))))
      {
        pendingAftershocks.Add((targetPos, 0.25f * MathF.Pow(0.8f, wave), wave + 1));
      }
      return true;
    }

    private void StartReaction(Vector2 start, Vector2 targetPos, int wave, int depth)
    {
      var grid = HarvesterCollectionSystem.Instance.flatSpatialHash;
      Span<int> neighbors = stackalloc int[UpgradeManager.Instance.UGA.ChainAvalanche ? 3 : 2];
      int count = 0;
      foreach (int index in grid.Query(start.X, start.Y, ReactionRadius, ReactionRadius))
      {
        ref var candidate = ref grid.Gems[index];
        if (Vector2.DistanceSquared(start, new Vector2(candidate.X, candidate.Y)) > ReactionRadius * ReactionRadius)
          continue;
        neighbors[count++] = index;
        if (count == neighbors.Length) break;
      }
      for (int i = 0; i < count; i++)
        StartChain(neighbors[i], targetPos, Color.Lerp(Color.Cyan, Color.White, Math.Max(0, wave) / 4f), wave, depth + 1, start);
    }

    // private void AddChain(int gemGridIndex, Transform2 targetTransform, bool isPrimaryChain, Color color)
    // {
    //   if (gemGridIndex < 0) return;
    //
    //   ref GemData gem = ref HarvesterCollectionSystem.Instance.flatSpatialHash.Gems[gemGridIndex];
    //   var id = gem.EntityId;
    //
    //   gem.ClaimState = 1;
    //
    //   TargetLines[id] = new LineShape(new Vector2(gem.X, gem.Y), targetTransform.Position, 0.05f, color, color);
    //   _activeChains.Add(new ActiveChain { EntityId = id, TargetTransform = targetTransform });
    // }

    public override void Activate()
    {
      int amountWanted = GemCount;

      HarvesterCollectionSystem.Instance.flatSpatialHash.GetActiveGems(amountWanted, _gemGrabBuffer, out int actualGemsFound);
      if (actualGemsFound > 0)
        AudioManager.Instance.PlaySound(SoundEvent.AbilityChainLightningActivate);

      if (UpgradeManager.Instance.UGA.ChainMagnetizerConstellation && actualGemsFound >= 3)
      {
        ActivateConstellation(actualGemsFound);
        return;
      }
      for (int i = 0; i < actualGemsFound; i++)
        AddChain(_gemGrabBuffer[i], UntitledGemGameGameScreen.HomeBasePos, true, Color.Yellow);
    }

    public override void Deactivate()
    {
      activeConstellations.RemoveAll(net => net.Owner == this);
      pendingAftershocks.Clear();
      for (int i = _activeChains.Count - 1; i >= 0; --i)
        RemoveChainAt(i, _activeChains[i].EntityId);
    }
  }

  // public class ChainLightningAbility : IHomeBaseAbility
  // {
  //   public override string IconPath => "Textures/scifi_icons/icon_power/12_power.png";
  //   public override int Level => UpgradeManager.Instance.UG.ChainMagnetizer;
  //   public override int MaxCooldownTime => UpgradeManager.Instance.UG.ChainMagnetizerCooldown;
  //
  //   Dictionary<int, Transform2> gems2 = new();
  //
  //   private Random m_random = new Random();
  //   private const int MAX_CHAIN_GEMS = 100;
  //   private int[] _gemGrabBuffer = new int[MAX_CHAIN_GEMS];
  //
  //   public static Dictionary<int, LineShape> TargetLines = new();
  //   public static ConcurrentDictionary<int, LineShape> TargetLines2 = new();
  //
  //   public override void Update(GameTime gameTime)
  //   {
  //     if (gems2 == null)
  //       return;
  //
  //     foreach (var g in gems2.ToArray())
  //     {
  //       var gem = HarvesterCollectionSystem.Instance.GetEntityP(g.Key);
  //       if (gem != null)
  //       {
  //         var gemPos = gem?.Get<Transform2>()?.Position;
  //         var gemComp = gem?.Get<Gem>();
  //
  //         if (gemPos == null || gemComp == null)
  //         {
  //           gems2.Remove(g.Key);
  //           TargetLines.Remove(g.Key);
  //           continue;
  //         }
  //
  //         if (gemComp.PickedUp)
  //         {
  //           gems2.Remove(g.Key);
  //           TargetLines.Remove(g.Key);
  //           continue;
  //         }
  //
  //         var pos = g.Value?.Position ?? UntitledGemGameGameScreen.HomeBasePos;
  //
  //         if (Vector2.Distance(gemPos.Value, pos) < 10.0f)
  //         {
  //           gems2.Remove(g.Key);
  //           TargetLines.Remove(g.Key);
  //         }
  //         else
  //         {
  //           var dir = pos - gemPos.Value;
  //           dir.Normalize();
  //           var distance = Vector2.Distance(gemPos.Value, pos);
  //           gem.Get<Transform2>().Position += dir * 6.0f * (float)gameTime.GetElapsedSeconds() * distance;
  //           if (TargetLines.TryGetValue(g.Key, out var line))
  //           {
  //             line.Start = gemPos.Value;
  //             line.End = pos;
  //           }
  //         }
  //       }
  //     }
  //   }
  //
  //   private void AddChain(int gemGridIndex, Vector2 targetPos, bool isPrimaryChain, Color color)
  //   {
  //     ref GemData gem = ref HarvesterCollectionSystem.Instance.flatSpatialHash.Gems[gemGridIndex];
  //     var id = gem.EntityId;
  //
  //     gem.ClaimState = 1;
  //
  //     TargetLines.Add(id, new LineShape(new Vector2(gem.X, gem.Y), targetPos, 0.05f, color, color));
  //     gems2.Add(id, null);
  //
  //     if (isPrimaryChain && UpgradeManager.Instance.UG.ChainMagnetizerAftershock && RandomHelper.PercentChance(UpgradeManager.Instance.UG.ChainMagnetizerAftershockChance))
  //     {
  //       //Delay the afterchock for visual effect
  //       TimerHelper.DoAfter(() =>
  //           {
  //             var j = HarvesterCollectionSystem.Instance.flatSpatialHash.GetRandomActiveGemIndex(m_random);
  //             AddChain(j, targetPos, false, Color.Red);
  //           }, 250, true);
  //     }
  //   }
  //
  //   public override void Activate()
  //   {
  //     int amountWanted = int.Clamp(UpgradeManager.Instance.UG.ChainMagnetizerCount, 1, MAX_CHAIN_GEMS);
  //
  //     HarvesterCollectionSystem.Instance.flatSpatialHash.GetActiveGems(amountWanted, _gemGrabBuffer, out int actualGemsFound);
  //
  //     for (int i = 0; i < actualGemsFound; i++)
  //     {
  //       int gemIndex = _gemGrabBuffer[i];
  //       AddChain(gemIndex, UntitledGemGameGameScreen.HomeBasePos, true, Color.Yellow);
  //     }
  //
  //     if (UpgradeManager.Instance.UG.ChainMagnetizerHarvesters)
  //     {
  //       foreach (var harvesterId in HarvesterCollectionSystem.Instance._harvesters)
  //       {
  //         var harvester = HarvesterCollectionSystem.Instance.GetEntityP(harvesterId);
  //         var harvesterScript = harvester.Get<Harvester>();
  //
  //         if (harvesterScript.IsDrone && !UpgradeManager.Instance.UG.ChainMagnetizerDrones)
  //           continue;
  //
  //         var transform = harvester.Get<Transform2>();
  //
  //         amountWanted = int.Clamp(UpgradeManager.Instance.UG.ChainMagnetizerharvestersCount, 1, MAX_CHAIN_GEMS);
  //         HarvesterCollectionSystem.Instance.flatSpatialHash.GetActiveGems(amountWanted, _gemGrabBuffer, out actualGemsFound);
  //
  //         for (int i = 0; i < actualGemsFound; i++)
  //         {
  //           int gemIndex = _gemGrabBuffer[i];
  //           AddChain(gemIndex, transform.Position, false, Color.Yellow);
  //         }
  //
  //         // for (int i = 0; i < Math.Min(UpgradeManager.Instance.UG.ChainMagnetizerharvestersCount, HarvesterCollectionSystem.Instance.m_gems2.Count); i++)
  //         // {
  //         //   AddChain(transform.Position, false, Color.Yellow);
  //         // }
  //       }
  //     }
  //   }
  //
  //   public override void Deactivate()
  //   {
  //     gems2.Clear();
  //     TargetLines.Clear();
  //   }
  // }

  // public class HarvesterMagnetAbility : IHomeBaseAbility
  // {
  //   //Should this be reworked? perhaps a pulse that collects nearby gems periodically?
  //   public override string IconPath => "Textures/scifi_icons/icon_power/10_power.png";
  //   // public override int Level => UpgradeManager.Instance.UG.HarvesterMagnetizer;
  //
  //   public override void Activate()
  //   {
  //     HomeBase.BonusHarvesterMagnetPower = 5.0f;
  //   }
  //
  //   public override void Deactivate()
  //   {
  //     HomeBase.BonusHarvesterMagnetPower = 0.0f;
  //   }
  // }

  public class DroneAbility : IHomeBaseAbility
  {
    public override string IconPath => "Textures/scifi_icons/icon_snipe/20_snipe.png";
    public override int Level => UpgradeManager.Instance.UGA.Drones;

    private int cancellationVersion;

    public override int DurationTimeMax => 1;
    protected override int BaseCooldownMilliseconds => BaseStats.DroneAbilityCooldownMilliseconds;
    protected override float CooldownMultiplier => UpgradeManager.Instance.UGA.DronesCooldown;
    protected override SignalKind? CooldownSignal => SignalKind.DroneCooldown;

    public override void Activate()
    {
      AudioManager.Instance.PlaySound(SoundEvent.AbilityDroneSwarmActivate);
      var random = new Random();

      int version = cancellationVersion;
      TimerHelper.DoEndOfFrame(() =>
          {
            if (version != cancellationVersion)
              return;
            for (int i = 0; i < SignalStats.DroneCount; i++)
            {
              SpawnDrone(UntitledGemGameGameScreen.HomeBasePos + new Vector2(random.NextSingle(-50, 50), random.NextSingle(-50, 50)));

            }
          });
    }

    protected virtual void SpawnDrone(Vector2 position)
    {
      EntityFactory.Instance.CreateDrone(position);
      UntitledGemGameGameScreen.Instance?.FireDroneShell(position);
    }

    public override void Cancel()
    {
      cancellationVersion++;
      base.Cancel();
    }

    public override void Deactivate()
    {
      // Deployed drones retain their own lifetime after the activation pulse.
    }

  }


  // When active gives other abilities a chance to be triggered again directly
  public class MulticastAbility : IHomeBaseAbility
  {
    public override void Activate()
    {
    }

    public override void Deactivate()
    {
    }
  }

  //Enhances the effects of other abilities while active
  public class AbilityEnhancer : IHomeBaseAbility
  {
    public override void Activate()
    {
    }

    public override void Deactivate()
    {
    }
  }

  public class EmpAbility : IHomeBaseAbility
  {
    //Explode and collect all gems on the screen currently, late game ability (long cooldown perhaps?)
    public override void Activate()
    {
    }

    public override void Deactivate()
    {
    }
  }

  public class HomeBase : ICollisionActorJ
  {
    public static float BonusMoveSpeed = 1.0f;
    public static float BonusMagnetPower = 0.0f;
    public static float BonusHarvesterMagnetPower = 0.0f;

    public Entity Entity { get; set; }

    public int Id { get; set; }
    // public CollisionShape2D Shape { get; set; }
    public BoundingCircle2D BoundingCircle => m_boundingCircle;
    private BoundingCircle2D m_boundingCircle;
    private float m_radius;

    public List<IHomeBaseAbility> Abilities = new List<IHomeBaseAbility>();
    public List<IHomeBaseAbility> ActiveAbilities = new List<IHomeBaseAbility>();

    // public List<AbilitySlot> AbilitySlots = new List<AbilitySlot>();

    public Dictionary<IHomeBaseAbility, Button> AbilityButtons = new Dictionary<IHomeBaseAbility, Button>();
    public Dictionary<IHomeBaseAbility, Button> AvailableAbilityButtons = new Dictionary<IHomeBaseAbility, Button>();

    public List<Button> EmptyButtons = new List<Button>();

    public static HomeBase Instance { get; private set; }

    public HomeBase()
    {
      Instance = this;

      // foreach (var ability in Abilities.Take(2))
      // {
      //   ActiveAbilities.Add(ability);
      //
      //   AbilityButtons.TryGetValue(ability, out var button);
      //   if (button != null)
      //   {
      //     var buttonVis = button.Visual as ButtonVisual;
      //     buttonVis.Visible = true;
      //   }
      //
      //   stackPanel.AddChild(button);
      // }


      // UpgradeManager.Instance.UGM.AbilitySlot = 0;
      ActivateAbilities();
    }

    public void ActivateAbility(string upgradeName)
    {
      Console.WriteLine(
        $"Activating ability from upgrade: {upgradeName}"
          );
      // A system the demo holds back never comes online, whatever asks for it.
      if (ShipSystems.IsDemoLockedNode(upgradeName)) return;

      IHomeBaseAbility ability = upgradeName switch
      {
        "Speed1" => new SpeedboostAbility(),
        "HBM1" => new MagnetAbility(),
        "Drones1" => new DroneAbility(),
        // "HM1" => new HarvesterMagnetAbility(),
        "CM1" => new ChainLightningAbility(),
        "GS1" => new GemSpawnerAbility(),
        "CoreDrill1" => new CoreDrillAbility(),
        "KW1" => new KamikazeWingAbility(),
        _ => null,
      };

      if (ability == null)
      {
        return;
      }

      ActivateAbility(ability);
    }

    public string GetAbilityDescription(IHomeBaseAbility ability)
    {
      var upgrades = UpgradeManager.Instance.UGA;
      int totalSpawnedGems = 0;
      for (int ring = 0, count = SignalStats.SpawnerCount; ring < upgrades.GemSpawnerNumberOfRings; ring++, count = GemSpawnerAbility.GetNextRingGemCount(count, upgrades.GemSpawnerRingReduction))
        totalSpawnedGems += count;

      var description = ability switch
      {
        SpeedboostAbility sa => Loc.F("Increases harvester move speed by [fill #91D2FF]{0:0.##}% [fill #E1DAE9]for [fill #91D2FF]{1:0.##} [fill #E1DAE9]seconds.", 100 * sa.BonusMoveSpeed, ability.DurationTimeMax / 1000.0f),
        MagnetAbility => Loc.F("Attracts gems within range with [fill #91D2FF]{0:0.##} [fill #E1DAE9]additional tractor pull strength for [fill #91D2FF]{1:0.##} [fill #E1DAE9]seconds.", MagnetAbility.AddedMagnetPower, ability.DurationTimeMax / 1000.0f),
        DroneAbility => Loc.F("[fill #91D2FF]{0} drones[fill #E1DAE9] · [fill #91D2FF]{1:0.##}s[fill #E1DAE9] lifetime\nReturn home and retire when full or when their time is up.", SignalStats.DroneCount, SignalStats.DroneLifetime)
          + Loc.F("\nCargo: {0} gems · Delivery value: {1:0.##}x", upgrades.DroneCapacity, upgrades.DroneDeliveryValue)
          + (upgrades.DroneAfterburners ? Loc.F("\nAfterburners: {0:0.##}x return speed", BaseStats.DroneAfterburnerSpeedMultiplier) : "")
          + (upgrades.DroneRelay ? Loc.T("\nRelay Protocol: one extra sortie after the first delivery") : "")
          + (upgrades.DroneOvercharge ? Loc.T("\nOvercharge: +4% speed and pickup radius per gem, up to +100%") : "")
          + (upgrades.DroneFinalSweep ? Loc.F("\nFinal Sweep: {0:0.##}-unit radius when time runs out; can exceed cargo capacity", BaseStats.DroneFinalSweepRadius) : "")
          + (upgrades.DroneLightning ? Loc.F("\nStorm Drones: zap up to {0} gems every {1:0.##}s · {2:0.##} range per jump", BaseStats.DroneLightningGemLimit, BaseStats.DroneLightningIntervalSeconds, BaseStats.DroneLightningJumpRadius) : "")
          + (SignalStats.SweepValue > 0 ? Loc.F("\nSweep Efficiency: +{0}% Final Sweep value", SignalStats.SweepValue) : "")
          + (upgrades.DroneRecharge ? Loc.F("\nRecharge: +0.02s per gem\nMax lifespan: [fill #91D2FF]{0:0.##}s[fill #E1DAE9]", SignalStats.DroneLifetime * BaseStats.DroneMaxLifetimeMultiplier) : ""),
        ChainLightningAbility cl => Loc.F("Pulls up to [fill #91D2FF]{0} [fill #E1DAE9]gems to the home base.", cl.GemCount)
          + (!upgrades.ChainMagnetizerChainReaction ? ""
            : upgrades.ChainAvalanche ? Loc.F("\nChain Reaction: {0} range per jump; Avalanche branches three ways through three generations", upgrades.ChainReactionReach)
            : Loc.F("\nChain Reaction: {0} range per jump", upgrades.ChainReactionReach))
          + (upgrades.ChainMagnetizerSuperconductor ? Loc.T("\nSuperconductor: aftershocks can repeat through four waves") : "")
          + (upgrades.ChainMagnetizerConstellation ? Loc.F("\nConstellation: primary targets form a collapsing net, capturing up to {0} extra gems.", ConstellationNet.CaptureLimit) : "")
          + (upgrades.ChainEventHorizon ? Loc.T("\nEvent Horizon: 50% larger outline and double capture capacity") : "")
          + (SignalStats.ChainValue > 0 ? Loc.F("\nResidual Charge: +{0}% gem value (half on aftershocks)", SignalStats.ChainValue) : ""),
        GemSpawnerAbility => (upgrades.GemSpawnerGenesisSpiral
            ? Loc.F("Spawns [fill #91D2FF]{0}[fill #E1DAE9] gems in [fill #91D2FF]{1}[fill #E1DAE9] rings around the home base in accelerating pulses.", totalSpawnedGems, upgrades.GemSpawnerNumberOfRings)
            : Loc.F("Spawns [fill #91D2FF]{0}[fill #E1DAE9] gems in [fill #91D2FF]{1}[fill #E1DAE9] rings around the home base instantly.", totalSpawnedGems, upgrades.GemSpawnerNumberOfRings))
          + (upgrades.GemSpawnerCrystalBloom ? Loc.F("\nCrystal Bloom: up to {0} seeds burst into 4 gems each when collected.", upgrades.GemSpawnerBloomSeeds) : "")
          + (upgrades.GemSpawnerWorldseed ? Loc.T("\nWorldseed: seeds in every ring, with double contents") : "")
          + (upgrades.GemSpawnerGenesisSpiral ? upgrades.GemSpawnerCosmicGenesis
            ? Loc.T("\nCosmic Genesis: finale has double gem count at four times value.")
            : Loc.T("\nGenesis Spiral: rotating pulses finish with an extra double-value ring.") : "")
          + (!upgrades.GemSpawnerMidasPulse ? ""
            : upgrades.GemSpawnerGoldenAge ? Loc.F("\nMidas Pulse: gild up to {0} existing gems within twice homebase collection range (minimum {1} units) for four times value, once per gem.", GemSpawnerAbility.CurrentMidasLimit, upgrades.GemSpawnerMidasReach)
            : Loc.F("\nMidas Pulse: gild up to {0} existing gems within twice homebase collection range (minimum {1} units) for double value, once per gem.", GemSpawnerAbility.CurrentMidasLimit, upgrades.GemSpawnerMidasReach))
          + (upgrades.GemSpawnerRichVeins > 0 ? Loc.F("\nRich Veins: {0}% chance for double value", upgrades.GemSpawnerRichVeins) : ""),
        CoreDrillAbility => CoreDrillDescription(upgrades),
        KamikazeWingAbility => KamikazeWingDescription(upgrades),
        _ => Loc.T("No description available.")
      };

      description += Loc.F("\n\nCooldown: [fill #91D2FF]{0:0.##} [fill #E1DAE9]seconds.", ability.MaxCooldownTime / 1000.0f);

      return description;
    }

    private static string KamikazeWingDescription(UpgradesGeneratorUpgrades_abilities upgrades)
    {
      int strongest = UntitledGemGameGameScreen.Instance?.StrongestWeaponFirePower ?? SignalStats.FirePower(MainShipWeapon.Cannon);
      int depth = KamikazeWing.Depth(upgrades);
      return Loc.F("Launches [fill #91D2FF]{0}[fill #E1DAE9] bombers that dive into the planet, each blasting [fill #91D2FF]{1}[fill #E1DAE9] damage, {2} deeper than your strongest weapon (fire power {3} -> {4}).",
          KamikazeWing.Bombers(), KamikazeWing.Damage(upgrades, strongest),
          Loc.P(depth, "[fill #91D2FF]{0}[fill #E1DAE9] layer", "[fill #91D2FF]{0}[fill #E1DAE9] layers"),
          strongest, CoreDrill.Deeper(strongest, depth))
        + (upgrades.KamikazeWingBomblets ? Loc.F("\nCluster Bombs: {0} bomblets per blast, {1:0}% each", KamikazeWing.Bomblets(upgrades), KamikazeWing.BombletShare * 100) : "")
        + (upgrades.KamikazeWingVolatile ? Loc.F("\nVolatile Payload: {0:0}% chance of a {1:0.#}x critical blast", KamikazeWing.CriticalChance(upgrades) * 100, KamikazeWing.CriticalMultiplier(upgrades)) : "")
        + (upgrades.KamikazeWingSortie ? Loc.F("\nSecond Sortie: {0:0}% chance per blast to launch another bomber", KamikazeWing.SortieChance(upgrades) * 100) : "")
        + (upgrades.KamikazeWingSpeed > 1f ? Loc.F("\nAfterburner Dive: {0:0.##}s dive", KamikazeWing.DiveSeconds(upgrades)) : "")
        + (upgrades.KamikazeWingFirestorm ? Loc.T("\nFirestorm: every blast leaves a molten crater") : "")
        + (upgrades.KamikazeWingDoomsday ? Loc.F("\nDoomsday Drone: the last bomber hits for {0}x and quakes the planet", KamikazeWing.DoomsdayMultiplier) : "")
        + (upgrades.KamikazeWingHiveMind ? Loc.F("\nHive Mind: each blast takes {0:0.#}s off your other systems' cooldowns", KamikazeWing.HiveMindMilliseconds / 1000f) : "");
    }

    private static string CoreDrillDescription(UpgradesGeneratorUpgrades_abilities upgrades)
    {
      int cannon = SignalStats.FirePower(MainShipWeapon.Cannon);
      int faults = CoreDrill.Faults(upgrades);
      int resonanceLayers = CoreDrill.ResonanceLayers(upgrades);
      float resonanceLinger = CoreDrill.ResonanceLinger(upgrades);
      return Loc.F("Bores [fill #91D2FF]{0:0.#}[fill #E1DAE9] gems/s from the far side of the planet for [fill #91D2FF]{1:0.#}s[fill #E1DAE9], [fill #91D2FF]{2}[fill #E1DAE9] layers deeper than the cannon (fire power {3} -> {4}).",
          SignalStats.CoreDrillRate, CoreDrill.DrillSeconds(upgrades), upgrades.CoreDrillDepth,
          cannon, CoreDrill.Deeper(cannon, upgrades.CoreDrillDepth))
        + Loc.F("\nAbout {0:0} gems per drill.", CoreDrill.GemsPerDrill(upgrades))
        + Loc.F("\nExposed Core: weapon hits +{0:0}% damage while drill resonance lasts.", CoreDrill.WeaponYieldBonus(upgrades) * 100)
        + (faults > 0 ? Loc.F("\nFault Lines: {0} cracks, each leaking {1}% of the bore rate", faults, upgrades.CoreDrillFaultLeak) : "")
        + (upgrades.CoreDrillPressure ? Loc.F("\nPressure Build: +1 layer per second, up to {0} layers", CoreDrill.MaxLayers(upgrades)) : "")
        + (upgrades.CoreDrillValue > 0 ? Loc.F("\nRich Ore: +{0}% gem value", upgrades.CoreDrillValue) : "")
        + (!upgrades.CoreDrillResonance ? ""
          : resonanceLinger > 0 ? Loc.F("\nSeismic Resonance: weapon hits mine {0} deeper while resonance lasts, including {1:0.#}s after drilling",
            Loc.P(resonanceLayers, "{0} layer", "{0} layers"), resonanceLinger)
          : Loc.F("\nSeismic Resonance: weapon hits mine {0} deeper while resonance lasts", Loc.P(resonanceLayers, "{0} layer", "{0} layers")))
        + (upgrades.CoreDrillRupture ? Loc.F("\nTectonic Rupture: cracks burst {0:0}% of the drilled gems all around the planet", CoreDrill.RupturePerFault * faults * 100) : "")
        + (upgrades.CoreDrillCoreTap ? Loc.F("\nCore Tap: a final geyser {0} layers deeper, worth {1:0}x", CoreDrill.CoreTapLayers, CoreDrill.CoreTapValue) : "")
        + (upgrades.CoreDrillHollowWorld ? Loc.F("\nHollow World: planet hits +{0:0}% gems (max {1:0}%)",
          CoreDrill.HollowBonus(upgrades, UntitledGemGameGameScreen.Instance?.State.CoreDrillTunnels ?? 0) * 100, CoreDrill.HollowCap * 100) : "");
    }

    public string GetAbilityName(IHomeBaseAbility ability)
    {
      return ability switch
      {
        SpeedboostAbility => Loc.T("Ion Surge"),
        MagnetAbility => Loc.T("Tractor Field"),
        // HarvesterMagnetAbility => "Harvester Magnet",
        DroneAbility => Loc.T("Drone Swarm"),
        ChainLightningAbility => Loc.T("Graviton Cascade"),
        GemSpawnerAbility => Loc.T("Genesis Pulse"),
        CoreDrillAbility => Loc.T("Core Drill"),
        KamikazeWingAbility => Loc.T("Kamikaze Wing"),
        _ => Loc.T("Unknown Ability")
      };
    }

    public void ActivateAbility(IHomeBaseAbility ability)
    {
      Abilities.Add(ability);

      CreateButtonAvailable(ability);
      CreateButton(ability);
      // A system that comes online takes a free slot on the HUD straight away.
      if (ActiveAbilities.Count < ShipSystems.MaxEquipped)
        Equip(ability);

      Console.WriteLine(
        $"Activated ability: {ability.GetType().Name}"
          );
    }

    public void ActivateAbilities()
    {
      // Abilities.Add(new SpeedboostAbility());
      // Abilities.Add(new MagnetAbility());
      // Abilities.Add(new DroneAbility());
      // Abilities.Add(new HarvesterMagnetAbility());
      // Abilities.Add(new ChainLightningAbility());

      CreateButtonPanel();
      CreateAvailableButtonPanel();

      foreach (var ability in Abilities)
      {
        CreateButtonAvailable(ability);
        CreateButton(ability);
      }


      // var empty = new EmptyAbility();
      // Abilities.Add(empty);
      // CreateButton(empty, true);
      // CreateButtonAvailable(empty, true);
      //
      // ActiveAbilities.Add(empty);
      //
      // var b = EmptyButtons.FirstOrDefault();
      // if (b != null)
      // {
      //   var bVis = b.Visual as ButtonVisual;
      //   bVis.Visible = true;
      //   stackPanel.AddChild(b);
      // }
      //




      // AbilitySlots.Add(slot);

      // foreach (var ability in Abilities.Take(1))
      // {
      //   ActiveAbilities.Add(ability);
      //
      //   AbilityButtons.TryGetValue(ability, out var button);
      //   if (button != null)
      //   {
      //     var buttonVis = button.Visual as ButtonVisual;
      //     buttonVis.Visible = true;
      //   }
      //
      //   stackPanel.AddChild(button);
      // }
    }

    private StackPanel stackPanel;
    private Panel window;
    public float AbilityPickerTop => window?.IsVisible == true ? window.Visual.AbsoluteTop : HudLayout.ContentBottom;
    public StackPanel stackPanelAvailable;

    public void CreateAvailableButtonPanel()
    {

      // var w = GameMain.Instance.Window.ClientBounds.Width;
      // var h = GameMain.Instance.Window.ClientBounds.Height;

      // var w = GameMain.Instance.GraphicsDevice.Viewport.Width;
      // var h = GameMain.Instance.GraphicsDevice.Viewport.Height;


      var w = GumService.Default.Root.Width;
      var h = GumService.Default.Root.Height;

      Console.WriteLine($"Screen size: {w}x{h}");

      window = new Panel()
      {
        Name = "AvailableAbilitiesPanel",
        Width = 400,
        Height = 132,
        // X = w / 2,
        // Y = h - 100,
        Y = -HudLayout.Height - 12,
      };

      // var windowVis = window.Visual as WindowVisual;
      var windowVis = window.Visual;
      // windowVis.XOrigin = HorizontalAlignment.Center;
      // windowVis.YOrigin = VerticalAlignment.Bottom;

      if (windowVis == null)
      {
        Log.Error("Couldnt get window visual");
        return;
      }

      windowVis.XOrigin = HorizontalAlignment.Center;
      // Size the picker to its single row, including when only one choice remains.
      windowVis.WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute;
      windowVis.HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute;
      windowVis.MinWidth = 0;
      windowVis.MinHeight = 0;
      windowVis.YOrigin = VerticalAlignment.Bottom;
      windowVis.XUnits = GeneralUnitType.PixelsFromMiddle;
      windowVis.X = HudLayout.AbilityPointSpace;
      windowVis.YUnits = GeneralUnitType.PixelsFromLarge;

      windowVis.IsEnabled = true;
      windowVis.Visible = false;


      var pickerFrame = GuiSkin.GumSurface("modal_info_complete", 0, 0);
      pickerFrame.WidthUnits = Gum.DataTypes.DimensionUnitType.RelativeToParent;
      pickerFrame.HeightUnits = Gum.DataTypes.DimensionUnitType.RelativeToParent;
      pickerFrame.CustomFrameTextureCoordinateWidth = 24;
      windowVis.Children.Add(pickerFrame);

      stackPanelAvailable = new StackPanel();
      stackPanelAvailable.Orientation = Orientation.Horizontal;

      // stackPanelAvailable.X = w / 2;
      stackPanelAvailable.X = 16;
      stackPanelAvailable.Y = 16;
      stackPanelAvailable.Spacing = 16;
      // stackPanelAvailable.Visual.XOrigin = HorizontalAlignment.Center;
      // stackPanelAvailable.Visual.YOrigin = VerticalAlignment.Center;


      window.AddChild(stackPanelAvailable);

      // var abo = new ColoredRectangleRuntime()
      // {
      //   Name = "BackgroundRect",
      //   Color = new Color(150, 150, 150, 200),
      //   Width = w / 2,
      //   Height = h - 200,
      //   // HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute,
      //   // WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute,
      //   XOrigin = HorizontalAlignment.Center,
      //   YOrigin = VerticalAlignment.Bottom
      //   // XOrigin = HorizontalAlignment.Center,
      //   // YOrigin = VerticalAlignment.Center,
      // };

      // stackPanelAvailable.Add(new ColoredRectangleRuntime()
      // {
      //   Name = "BackgroundRect",
      //   Color = new Color(150, 150, 150, 0),
      //   Width = w,
      //   Height = h,
      //   HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute,
      //   WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute,
      //   // XOrigin = HorizontalAlignment.Center,
      //   // YOrigin = VerticalAlignment.Center,
      // });

      // stackPanelAvailable.IsVisible = false;

      // stackPanelAvailable.Visual.AddToManagers(GumService.Default.SystemManagers, GumService.Default.Renderer.MainLayer);
      // RenderGuiSystem.Instance.hudItems.Add(stackPanelAvailable.Visual);


      window.Visual.AddToManagers(GumService.Default.SystemManagers, GumService.Default.Renderer.MainLayer);
      RenderGuiSystem.Instance.hudItems.Add(window.Visual);
      // abo.AddToManagers(GumService.Default.SystemManagers, GumService.Default.Renderer.MainLayer);
      // RenderGuiSystem.Instance.hudItems.Add(abo);
    }

    public void CreateButtonPanel()
    {
      // var w = GameMain.Instance.GraphicsDevice.Viewport.Width;
      // var h = GameMain.Instance.GraphicsDevice.Viewport.Height;

      var w = GumService.Default.Root.Width;
      var h = GumService.Default.Root.Height;


      // var camera = SystemManagers.Default.Renderer.Camera;
      // camera.ScreenToWorld(0, 0, out var worldX, out var worldY);
      stackPanel = new StackPanel();
      stackPanel.Orientation = Orientation.Horizontal;
      // stackPanel.X = w / 2;
      // stackPanel.Y = h - 100;
      stackPanel.Spacing = 30;

      // var vis = stackPanel.Visual as PanelVisual;
      // stackPanel.Visual.XOrigin = HorizontalAlignment.Center;
      stackPanel.Visual.XOrigin = HorizontalAlignment.Center;
      stackPanel.Visual.YOrigin = VerticalAlignment.Bottom;
      stackPanel.Visual.XUnits = GeneralUnitType.PixelsFromMiddle;
      stackPanel.Visual.X = HudLayout.AbilityPointSpace;
      stackPanel.Visual.YUnits = GeneralUnitType.PixelsFromLarge;
      stackPanel.Visual.Y = -(HudLayout.Bottom - (HudLayout.TopRowY + HudLayout.RowHeight));
      // stackPanel.Visual.WidthUnits = DimensionUnitType.PercentageOfParent;
      // stackPanel.Visual.HeightUnits = DimensionUnitType.PercentageOfParent;

      stackPanel.Visual.Visible = HudLayout.BottomBarVisible;
      stackPanel.Visual.AddToManagers(GumService.Default.SystemManagers, GumService.Default.Renderer.MainLayer);
      // stackPanel.Visual.AddToManagers(GumService.Default.SystemManagers, RenderGuiSystem.Instance.m_combinedLayer);

      RenderGuiSystem.Instance.hudItems.Add(stackPanel.Visual);

      // var vp = BaseGame.BoxingViewportAdapterGui.Viewport;
      // w = vp.Width;
      // h = vp.Height;
      // Console.WriteLine($"ABOOOOOOOOOOOOOOOOOOOOOOO Screen size: {w}x{h}");
      // var windowTest = new Window()
      // {
      //   Name = "TestWindow",
      //   Width = GumService.Default.Root.Width,
      //   Height = GumService.Default.Root.Height,
      //   X = 0,
      //   Y = 0,
      //   ResizeMode = ResizeMode.NoResize,
      // };
      //
      // windowTest.Visual.WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute;
      // windowTest.Visual.HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute;

      // GumService.Default.Root.Children.Add(windowTest.Visual);
      // windowTest.Visual.AddToManagers(GumService.Default.SystemManagers, GumService.Default.Renderer.MainLayer);
      // RenderGuiSystem.Instance.hudItems.Add(windowTest.Visual);
    }

    public void CreateButtonAvailable(IHomeBaseAbility ability, bool isEmptyButton = false)
    {
      var w = 100;
      var h = 100;

      var button = new Button()
      {
        Text = "",
        Name = ability.GetType().GetHashCode().ToString(),
        Width = w,
        Height = h,
      };

      var buttonVis = button.Visual;
      buttonVis.WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute;
      buttonVis.HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute;
      buttonVis.Width = w;
      buttonVis.Height = h;
      // buttonVis.XOrigin = HorizontalAlignment.Left;
      // buttonVis.YOrigin = VerticalAlignment.Top;

      var labelFont = (buttonVis.GetGraphicalUiElementByName("TextInstance")?.RenderableComponent as Text)?.BitmapFont;
      buttonVis.Children.Clear();

      var icon = AssetManager.Load<Texture2D>(ability.IconPath);

      var slotSurfaceAvailable = GuiSkin.GumSurface("radio_unchecked", w, h);
      slotSurfaceAvailable.CustomFrameTextureCoordinateWidth = 24;
      buttonVis.Children.Add(slotSurfaceAvailable);

      buttonVis.Children.Add(new SpriteRuntime()
      {
        Name = "IconSprite",
        Texture = icon,
        Color = isEmptyButton ? GuiSkin.MutedTextColor : GuiSkin.ButtonTextColor,
        X = 16,
        Y = 16,
        Width = w - 32,
        Height = h - 32,
        TextureAddress = Gum.Managers.TextureAddress.EntireTexture,
        HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute,
        WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute,
        // XOrigin = HorizontalAlignment.Center,
        // YOrigin = VerticalAlignment.Center,
      });


      if (isEmptyButton && labelFont != null)
      {
        buttonVis.GetGraphicalUiElementByName("IconSprite").Visible = false;
        buttonVis.Children.Add(new TextRuntime
        {
          Text = Loc.N("Empty"), Width = w, Height = h, BitmapFont = labelFont, FontScale = 0.4f,
          WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute,
          HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute,
          Color = GuiSkin.MutedTextColor,
          HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
      }

      var border = new RectangleRuntime()
      {
        Color = GuiSkin.ButtonBorderColor,
        WidthUnits = Gum.DataTypes.DimensionUnitType.RelativeToParent,
        HeightUnits = Gum.DataTypes.DimensionUnitType.RelativeToParent,
        X = HudLayout.ButtonBorderThickness / 2f,
        Y = HudLayout.ButtonBorderThickness / 2f,
        LineWidth = HudLayout.ButtonBorderThickness,
        Visible = false,
        Width = -HudLayout.ButtonBorderThickness,
        Height = -HudLayout.ButtonBorderThickness,
      };

      buttonVis.Children.Add(border);
      //


      foreach (var a in buttonVis.Categories)
      {
        foreach (var b in a.Value.States)
        {
          switch (b.Name)
          {
            case "Enabled":
              b.Apply = () =>
              {
                border.Color = GuiSkin.ButtonBorderColor;
                slotSurfaceAvailable.Name = "GumSurface:radio_unchecked";
                slotSurfaceAvailable.SetProperty("SourceFile", "../Menu/radio_unchecked.png");
              };
              break;
            case "Highlighted":
              b.Apply = () =>
              {
                border.Color = GuiSkin.Accent;
                slotSurfaceAvailable.Name = "GumSurface:radio_checked_background";
                slotSurfaceAvailable.SetProperty("SourceFile", "../Menu/radio_checked_background.png");
              };
              break;

            case "Focused":
            case "Pushed":
            case "HighlightedFocused":
              b.Apply = () =>
              {
                border.Color = GuiSkin.Accent;
                slotSurfaceAvailable.Name = "GumSurface:radio_checked_background";
                slotSurfaceAvailable.SetProperty("SourceFile", "../Menu/radio_checked_background.png");
              };
              break;
            case "DisabledFocused":
            case "Disabled":
              b.Apply = () =>
              {
                border.Color = GuiSkin.ButtonBorderColor;
                slotSurfaceAvailable.Name = "GumSurface:radio_unchecked";
                slotSurfaceAvailable.SetProperty("SourceFile", "../Menu/radio_unchecked.png");
              };
              break;
          }
        }
      }

      // buttonVis.States.Disabled.Apply = () => { };
      // buttonVis.States.Focused.Apply = () => { };
      // buttonVis.States.HighlightedFocused.Apply = () => { };
      // buttonVis.States.Pushed.Apply = () => { };
      // buttonVis.States.Enabled.Apply = () => { };
      // buttonVis.States.DisabledFocused.Apply = () => { };
      //
      // buttonVis.States.Enabled.Apply = () =>
      // {
      //   border.Color = GuiSkin.ButtonBorderColor;
      // };
      //
      //
      // buttonVis.States.Highlighted.Apply = () =>
      // {
      //   border.Color = GuiSkin.Accent;
      // };

      // AbilityButtons.Add(ability, button);

      AvailableAbilityButtons.Add(ability, button);

      stackPanelAvailable.AddChild(button);

      button.Click += (s, e) =>
      {
        Console.WriteLine($"Clicked available ability button: {ability.GetType().Name}");

        if (ability is EmptyAbility && clickedAbility is EmptyAbility)
        {
          window.IsVisible = false;
          return;
        }

        {
          window.IsVisible = false;

          clickedAbility.Cancel();
          ActiveAbilities.Remove(clickedAbility);

          Console.WriteLine("Activated ability: " + ability.GetType().Name);
          // Console.WriteLine("index: " + index);
          Console.WriteLine("count: " + ActiveAbilities.Count);
          foreach (var ab in ActiveAbilities)
          {
            Console.WriteLine(" - " + ab.GetType().Name);
          }

          ActiveAbilities.Add(ability);

          AbilityButtons.TryGetValue(ability, out var aButton);
          if (aButton != null)
          {
            var buttonVis = aButton.Visual;
            buttonVis.Visible = true;

            ability.CooldownTime = ability.MaxCooldownTime;
          }

          if (clickedButton != null)
          {
            int idx = stackPanel.Children.IndexOf(clickedButton);
            stackPanel.Visual.Children[idx] = aButton.Visual;

            Console.WriteLine("Replaced button at index: " + idx);

            var clickedButtonVis = clickedButton.Visual;
            clickedButtonVis.Visible = false;

          }
          UntitledGemGameGameScreen.Instance.SaveProgress();
        }
      };
    }

    public void CreateButton(IHomeBaseAbility ability, bool isEmptyButton = false)
    {
      var w = HudLayout.RowHeight;
      var h = HudLayout.RowHeight;

      var button = new Button()
      {
        Text = "",
        Name = ability.GetType().ToString(),
        Width = w,
        Height = h,
      };

      var buttonVis = button.Visual;
      buttonVis.WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute;
      buttonVis.HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute;
      buttonVis.Width = w;
      buttonVis.Height = h;
      buttonVis.Visible = false;
      // buttonVis.XOrigin = HorizontalAlignment.Left;
      // buttonVis.YOrigin = VerticalAlignment.Top;

      buttonVis.Children.Clear();

      var icon = AssetManager.Load<Texture2D>(ability.IconPath);

      var slotSurface = GuiSkin.GumSurface("radio_unchecked", w, h);
      slotSurface.CustomFrameTextureCoordinateWidth = 24;
      buttonVis.Children.Add(slotSurface);

      buttonVis.Children.Add(new SpriteRuntime()
      {
        Name = "IconSprite",
        Texture = icon,
        Color = isEmptyButton ? GuiSkin.MutedTextColor : GuiSkin.ButtonTextColor,
        X = 16,
        Y = 16,
        Width = w - 32,
        Height = h - 32,
        TextureAddress = Gum.Managers.TextureAddress.EntireTexture,
        HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute,
        WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute,
        // XOrigin = HorizontalAlignment.Center,
        // YOrigin = VerticalAlignment.Center,
      });
      var border = new RectangleRuntime()
      {
        Color = GuiSkin.ButtonBorderColor,
        WidthUnits = Gum.DataTypes.DimensionUnitType.RelativeToParent,
        HeightUnits = Gum.DataTypes.DimensionUnitType.RelativeToParent,
        X = HudLayout.ButtonBorderThickness / 2f,
        Y = HudLayout.ButtonBorderThickness / 2f,
        LineWidth = HudLayout.ButtonBorderThickness,
        Visible = false,
        Width = -HudLayout.ButtonBorderThickness,
        Height = -HudLayout.ButtonBorderThickness,
      };

      buttonVis.Children.Add(new SpriteRuntime
      {
        Name = "ProgressIcon",
        Texture = icon,
        Color = GuiSkin.Accent,
        X = 16, Y = h - 16,
        Width = w - 32, Height = 0,
        TextureAddress = Gum.Managers.TextureAddress.Custom,
        TextureLeft = 0, TextureTop = icon.Height,
        TextureWidth = icon.Width, TextureHeight = 0,
        WidthUnits = Gum.DataTypes.DimensionUnitType.Absolute,
        HeightUnits = Gum.DataTypes.DimensionUnitType.Absolute,
        Visible = false
      });
      buttonVis.Children.Add(border);


      // var border = AssetManager.Load<Texture2D>("Textures/GUI/border.png");
      // buttonVis.Children.Add(new SpriteRuntime()
      // {
      //   Name = "BorderSprite",
      //   Texture = border,
      //   Color = new Color(255, 255, 255, 255),
      //   TextureAddress = Gum.Managers.TextureAddress.EntireTexture
      // });



      foreach (var a in buttonVis.Categories)
      {
        foreach (var b in a.Value.States)
        {
          switch (b.Name)
          {
            case "Enabled":
              b.Apply = () =>
              {
                border.Color = GuiSkin.ButtonBorderColor;
                slotSurface.Name = "GumSurface:radio_unchecked";
                slotSurface.SetProperty("SourceFile", "../Menu/radio_unchecked.png");
              };
              break;
            case "Highlighted":
              b.Apply = () =>
              {
                border.Color = GuiSkin.Accent;
                slotSurface.Name = "GumSurface:radio_checked_background";
                slotSurface.SetProperty("SourceFile", "../Menu/radio_checked_background.png");
              };
              break;

            case "Focused":
            case "Pushed":
            case "HighlightedFocused":
              b.Apply = () =>
              {
                border.Color = GuiSkin.Accent;
                slotSurface.Name = "GumSurface:radio_checked_background";
                slotSurface.SetProperty("SourceFile", "../Menu/radio_checked_background.png");
              };
              break;
            case "DisabledFocused":
            case "Disabled":
              b.Apply = () =>
              {
                border.Color = GuiSkin.ButtonBorderColor;
                slotSurface.Name = "GumSurface:radio_unchecked";
                slotSurface.SetProperty("SourceFile", "../Menu/radio_unchecked.png");
              };
              break;
          }
        }
      }

      // buttonVis.States.Disabled.Apply = () => { };
      // buttonVis.States.Focused.Apply = () => { };
      // buttonVis.States.HighlightedFocused.Apply = () => { };
      // buttonVis.States.Pushed.Apply = () => { };
      // buttonVis.States.Enabled.Apply = () => { };
      // buttonVis.States.DisabledFocused.Apply = () => { };
      //
      // buttonVis.States.Enabled.Apply = () =>
      // {
      //   border.Color = GuiSkin.ButtonBorderColor;
      // };
      //
      //
      // buttonVis.States.Highlighted.Apply = () =>
      // {
      //   border.Color = GuiSkin.Accent;
      // };

      AbilityButtons.Add(ability, button);
      if (isEmptyButton)
        EmptyButtons.Add(button);

      // stackPanel.AddChild(button);

      button.Click += (s, e) =>
      {
        Console.WriteLine($"Clicked ability button: {ability.GetType().Name}");

        // With no other online system to swap in, a slot opens its own talent tab.
        if (!CanSwapSystems)
        {
          window.IsVisible = false;
          RenderGuiSystem.Instance.OpenShipSystems(ShipSystems.TabOf(GetAbilityUpgradeId(ability)));
          return;
        }

        window.IsVisible = !window.IsVisible;


        clickedButton = button;
        clickedAbility = ability;
        CalcWindowWidth();

      };
    }

    public bool CanSwapSystems => Abilities.Except(ActiveAbilities).Any();

    private void CalcWindowWidth()
    {
      int numVis = 0;
      var w = 100;

      var availableAbilities = Abilities.Except(ActiveAbilities).ToList();
      // Empty placeholders live in the UI rather than the unlocked ability list.
      var empty = AvailableAbilityButtons.Keys.OfType<EmptyAbility>().FirstOrDefault(a =>
        AbilityButtons[a] == clickedButton || !AbilityButtons[a].IsVisible);
      foreach (var kvp in AvailableAbilityButtons)
      {
        if (availableAbilities.Contains(kvp.Key) || kvp.Key == empty)
        {
          kvp.Value.IsVisible = true;
          numVis++;
        }
        else
        {
          kvp.Value.IsVisible = false;
        }
      }

      //Calc window size based on number of available abilities
      window.Width = 32 + numVis * w + Math.Max(0, numVis - 1) * stackPanelAvailable.Spacing;
    }

    private Button clickedButton;
    private IHomeBaseAbility clickedAbility;

    public float ShakeMagnitude { get; private set; }
    public float ShakeDuration { get; private set; }
    // NEW: Store the original values
    private float initialShakeMagnitude;
    private float initialShakeDuration;

    private Random random = new Random();

    private Vector2 GetShakeOffset()
    {
      if (ShakeDuration <= 0 || initialShakeDuration <= 0)
      {
        return Vector2.Zero;
      }

      // 1. Calculate the fade ratio (where 1.0 is full shake, 0.0 is no shake)
      // As ShakeDuration decreases, this ratio approaches zero.
      float fadeRatio = ShakeDuration / initialShakeDuration;

      // 2. Calculate the current effective magnitude
      // This scales the initial shake magnitude by the fade ratio.
      float currentMagnitude = initialShakeMagnitude * fadeRatio;

      // You could also use MathHelper.Lerp:
      // float currentMagnitude = MathHelper.Lerp(0, initialShakeMagnitude, fadeRatio);

      // 3. Generate random offset based on the CURRENT (diminishing) magnitude
      float offsetX = (float)(random.NextDouble() * 2 - 1) * currentMagnitude;
      float offsetY = (float)(random.NextDouble() * 2 - 1) * currentMagnitude;

      return new Vector2(offsetX, offsetY);
    }

    public void StartShake(float magnitude, float duration)
    {
      // Only start a new, stronger shake
      if (magnitude > ShakeMagnitude)
      {
        ShakeMagnitude = magnitude; // This holds the current *maximum* magnitude
        initialShakeMagnitude = magnitude; // This holds the *starting* magnitude

        ShakeDuration = duration;
        initialShakeDuration = duration;
      }
    }

    internal static string GetAbilityUpgradeId(IHomeBaseAbility ability) => ability switch
    {
      SpeedboostAbility => "Speed1",
      MagnetAbility => "HBM1",
      DroneAbility => "Drones1",
      ChainLightningAbility => "CM1",
      GemSpawnerAbility => "GS1",
      CoreDrillAbility => "CoreDrill1",
      KamikazeWingAbility => "KW1",
      _ => ""
    };

    public List<string> GetEquippedAbilities()
    {
      var result = new List<string>();
      foreach (var child in stackPanel.Children)
      {
        var ability = AbilityButtons.FirstOrDefault(pair => pair.Value.Visual == child.Visual).Key;
        result.Add(GetAbilityUpgradeId(ability));
      }
      return result;
    }

    // Every online system is equipped, up to the slot limit: the saved order first, then
    // the rest in the order they came online.
    public void RestoreEquippedAbilities(List<string> equipped)
    {
      foreach (var ability in ActiveAbilities)
        ability.Cancel();
      ActiveAbilities.Clear();
      foreach (var child in stackPanel.Children.ToArray())
      {
        child.Visual.Visible = false;
        stackPanel.RemoveChild(child);
      }
      var order = equipped.Select(id => Abilities.FirstOrDefault(a => GetAbilityUpgradeId(a) == id))
        .Where(ability => ability != null).Concat(Abilities).Distinct().Take(ShipSystems.MaxEquipped);
      foreach (var ability in order.ToList())
        Equip(ability);
    }

    private void Equip(IHomeBaseAbility ability)
    {
      if (!AbilityButtons.TryGetValue(ability, out var button)) return;
      ActiveAbilities.Add(ability);
      ability.CooldownTime = ability.MaxCooldownTime;
      button.Visual.Visible = true;
      stackPanel.AddChild(button);
    }

    public void CancelAbilityEffects()
    {
      foreach (var ability in Abilities.Concat(ActiveAbilities).Distinct())
        ability.Cancel();
      SpawnerEffects.Clear();
      BonusMoveSpeed = 1f;
      BonusMagnetPower = 0f;
      BonusHarvesterMagnetPower = 0f;
    }

    public void ResetAbilities()
    {
      CancelAbilityEffects();
      if (window != null)
        window.IsVisible = false;
      clickedAbility = null;
      clickedButton = null;
      Abilities.Clear();
      ActiveAbilities.Clear();
      AbilityButtons.Clear();
      EmptyButtons.Clear();

      AvailableAbilityButtons.Clear();
      foreach (var c in stackPanelAvailable.Children.ToArray())
      {
        stackPanelAvailable.RemoveChild(c);
      }

      foreach (var c in stackPanel.Children.ToArray())
      {
        stackPanel.RemoveChild(c);
      }

      // int slots = UpgradeManager.Instance.UG.AbilitySlot;
      // UpgradeManager.Instance.UG.AbilitySlot = 0;
    }

    private static void UpdateAbilityHudProgress(GraphicalUiElement visual, float progress, bool active)
    {
      progress = Math.Clamp(progress, 0f, 1f);
      var icon = visual.Children.FirstOrDefault(x => x.Name == "IconSprite") as SpriteRuntime;
      var fill = visual.Children.FirstOrDefault(x => x.Name == "ProgressIcon") as SpriteRuntime;
      if (icon == null || fill == null) return;
      icon.Color = GuiPalette.Base(new Color(55, 91, 99));
      int sourceHeight = (int)Math.Round(fill.Texture.Height * progress);
      float fraction = sourceHeight / (float)fill.Texture.Height;
      fill.Visible = sourceHeight > 0;
      fill.TextureTop = fill.Texture.Height - sourceHeight;
      fill.TextureHeight = sourceHeight;
      fill.Height = icon.Height * fraction;
      fill.Y = icon.Y + icon.Height - fill.Height;
      fill.Color = active ? GuiSkin.ConfirmAccent : GuiSkin.ProgressAccent;
    }

    private string prevOverButtonName = "";

    public void Update(GameTime gameTime)
    {
      if (stackPanel != null)
      {
        stackPanel.Visual.X = HudLayout.AbilityPointSpace;
        stackPanel.Visual.Visible = HudLayout.BottomBarVisible;
      }
      if (!HudLayout.BottomBarVisible && window != null) window.IsVisible = false;
      if (window != null) window.Visual.X = HudLayout.AbilityPointSpace;
      float deltaTime = (float)gameTime.ElapsedGameTime.TotalSeconds;

      var ms = MouseExtended.GetState();
      var kb = KeyboardExtended.GetState();



      var vp = BaseGame.BoxingViewportAdapterGui.Viewport;
      var w = vp.Width;
      var h = vp.Height;
      // stackPanel.X = w / 2;
      // stackPanel.Y = h - 100;

      // window.X = w / 2;
      // window.Y = h - 100;

      // if (AbilitySlots.Count < slots)
      {
        // var slot = new AbilitySlot();
        // AbilitySlots.Add(slot);

        // foreach (var ability in Abilities.Take(2))
        // {
        //   ActiveAbilities.Add(ability);
        //
        //   AbilityButtons.TryGetValue(ability, out var button);
        //   if (button != null)
        //   {
        //     var buttonVis = button.Visual as ButtonVisual;
        //     buttonVis.Visible = true;
        //   }
        //
        //   stackPanel.AddChild(button);
        // }
      }


      // var curOverButtonName = GumService.Default.Cursor.WindowOver?.Name ?? "null";
      //
      // foreach (var a in AvailableAbilityButtons)
      // {
      //   var btn = a.Value;
      //
      //   if (curOverButtonName != prevOverButtonName)
      //   {
      //
      //     // openTooltipButtonName = curOverButtonName;
      //     // ShowTooltip(buttonVis, curOverButtonName);
      //     AudioManager.Instance.PlaySound(AudioManager.Instance.MenuHoverButtonSoundEffect);
      //   }
      //
      // }
      //
      // prevOverButtonName = curOverButtonName;


      var curOverButtonName = GumService.Default.Cursor.WindowOver?.Name ?? "null";

      if (ms.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed)
      {
        //Hide tooltip on click outside tooltip
        if (curOverButtonName == "null")
        {
          window.IsVisible = false;
        }
      }


      if (ShakeDuration > 0)
      {
        ShakeDuration -= deltaTime;
      }
      else
      {
        ShakeMagnitude = 0;
      }

      var transform = Entity.Get<Transform2>();
      var x = MathHelper.Lerp(transform.Scale.X, 1.0f, gameTime.GetElapsedSeconds() * 5.0f);
      var y = MathHelper.Lerp(transform.Scale.Y, 1.0f, gameTime.GetElapsedSeconds() * 5.0f);
      transform.Scale = new Vector2(x, y);
      transform.Position += GetShakeOffset();


      foreach (var ability in Abilities)
      {
        ability.Update(gameTime);
      }

      foreach (var ability in ActiveAbilities)
      {
        if (ability is EmptyAbility)
          continue;

        if (ability.IsActive)
        {
          ability.DurationTime -= (int)gameTime.ElapsedGameTime.TotalMilliseconds;

          if (ability.DurationTime <= 0)
          {
            ability.DurationTime = 0;
          }

          var percent = 1.0f - (float)ability.DurationTime / ability.DurationTimeMax;
          AbilityButtons.TryGetValue(ability, out var button);
          if (button != null)
          {
            var buttonVis = button.Visual;

            UpdateAbilityHudProgress(buttonVis, 1f - percent, true);
          }

          if (ability.DurationTime <= 0)
          {
            ability.Deactivate();
            ability.CooldownTime = ability.MaxCooldownTime;
          }
        }
        else
        {
          ability.AdvanceCooldown(UntitledGemGameGameScreen.Instance?.ManualAbilities.AutomaticCooldownAdvanceMilliseconds
            ?? gameTime.ElapsedGameTime.TotalMilliseconds);

          var percent = 1.0f - (float)ability.CooldownTime / ability.MaxCooldownTime;
          AbilityButtons.TryGetValue(ability, out var button);
          if (button != null)
          {
            var buttonVis = button.Visual;

            UpdateAbilityHudProgress(buttonVis, percent, false);
          }

          if (ability.CooldownTime <= 0)
          {
            // Echo Protocol: a chance to fire twice, and every activation fires a cannon volley.
            int castCount = ability.ActivateWithCasts(PrestigeTalentEffects.EchoCastCount(Random.Shared.NextDouble() * 100.0));
            if (castCount > 1)
              UntitledGemGameGameScreen.Instance.ShowMulticast(ability, castCount);
            UntitledGemGameGameScreen.Instance?.FireEchoVolley(castCount);
            UntitledGemGameGameScreen.Instance?.OnShipSystemActivated(ability, castCount);
          }
        }
      }
    }
  }
}
