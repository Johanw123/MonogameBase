using Microsoft.Xna.Framework;
using MonoGame.Extended;
using MonoGame.Extended.ECS;
using MonoGame.Extended.ECS.Systems;
using MonoGame.Extended.Graphics;
using MonoGame.Extended.Input;
using System;
using System.Collections.Generic;
using UntitledGemGame.Entities;
using UntitledGemGame.Screens;

namespace UntitledGemGame.Systems
{
  public partial class UpdateSystem2 : EntityUpdateSystem
  {
    private ComponentMapper<Gem> _gemMapper;
    private readonly OrthographicCamera m_camera;
    private readonly List<Gem> _awake = new();
    // Every gem on the field. Collected gems stay attached to their parked entities
    // (EntityFactory.ParkGem), so ActiveEntities also holds gems that are not in play.
    private readonly List<Gem> _live = new();
    // Gems collecting on the GPU (Gem.BeginGpuCollect): clicked ones are delivered on
    // arrival, and each is retired once it has vanished into its collector.
    private struct GpuCollection
    {
      public Gem Gem;
      public int Id;
      public ulong Lifetime;
      public double DeliverAt, RetireAt;
      public bool DeliverHome;
    }
    private readonly List<GpuCollection> _gpuCollections = new();
    public int GpuCollectingCount => _gpuCollections.Count;
    private List<Gem> _hovered = new();
    private List<Gem> _nextHovered = new();
    private uint _hoverFrame;
    private readonly List<int> _directClicks = new();
    private readonly System.Func<int, double, bool> _collectManualGem;
    private readonly System.Func<int, Vector2, float, bool> _clickOverlaps;
    private PlayAreaBounds _previousBounds;
    public static UpdateSystem2 Instance;
    public int UpdatingGemCount => _awake.Count;
    public int LiveGemCount => _live.Count;

    public UpdateSystem2(OrthographicCamera camera) : base(Aspect.All(typeof(Gem)))
    {
      m_camera = camera;
      _clickOverlaps = ClickOverlaps;
      _collectManualGem = CollectManualGem;
      Instance = this;
    }

    protected override void OnEntityAdded(int entityId)
    {
      // EntityManager broadcasts creation to all systems, regardless of Aspect.
      var gem = _gemMapper.Get(entityId);
      if (gem == null || gem.Id != entityId) return;
      RegisterGem(gem);
    }

    // A gem entering play: a new entity (on its ECS event) or a reused one (EntityFactory).
    internal void RegisterGem(Gem gem)
    {
      if (gem.UpdateRegistered) return;
      gem.UpdateRegistered = true;
      gem.LiveListIndex = _live.Count;
      _live.Add(gem);
      Wake(gem);
    }

    protected override void OnEntityRemoved(int entityId)
    {
      var gem = _gemMapper.Get(entityId);
      if (gem == null || gem.Id != entityId) return;
      Sleep(gem);
      RemoveLive(gem);
      gem.UpdateRegistered = false;
    }

    private void RemoveLive(Gem gem)
    {
      int index = gem.LiveListIndex;
      if (index < 0) return;
      var last = _live[^1];
      _live[index] = last;
      last.LiveListIndex = index;
      _live.RemoveAt(_live.Count - 1);
      gem.LiveListIndex = -1;
    }

    internal void Wake(Gem gem)
    {
      if (gem.UpdateListIndex >= 0) return;
      gem.UpdateListIndex = _awake.Count;
      _awake.Add(gem);
    }

    private void Sleep(Gem gem)
    {
      int index = gem.UpdateListIndex;
      if (index < 0) return;
      var last = _awake[^1];
      _awake[index] = last;
      last.UpdateListIndex = index;
      _awake.RemoveAt(_awake.Count - 1);
      gem.UpdateListIndex = -1;
    }

    // Sizes the gem lists for a field while the game loads, instead of growing them in play.
    public void Reserve(int gems)
    {
      _live.EnsureCapacity(gems);
      _awake.EnsureCapacity(gems);
      _gpuCollections.EnsureCapacity(gems);
    }

    internal void TrackGpuCollection(Gem gem, double deliverAt, double retireAt, bool deliverHome)
      => _gpuCollections.Add(new GpuCollection
      {
        Gem = gem, Id = gem.Id, Lifetime = gem.LifetimeVersion,
        DeliverAt = deliverAt, RetireAt = retireAt, DeliverHome = deliverHome,
      });

    private void UpdateGpuCollections()
    {
      var clock = Gem.FlightClock;
      for (int i = 0; i < _gpuCollections.Count;)
      {
        var collection = _gpuCollections[i];
        var gem = collection.Gem;
        if (!gem.MatchesLifetime(collection.Id, collection.Lifetime) || !gem.CollectingOnGpu)
        {
          _gpuCollections[i] = _gpuCollections[^1];
          _gpuCollections.RemoveAt(_gpuCollections.Count - 1);
          continue;
        }
        if (collection.DeliverHome && clock >= collection.DeliverAt)
        {
          collection.DeliverHome = false;
          _gpuCollections[i] = collection;
          HarvesterCollectionSystem.Instance.CollectGem(gem, HomeBase.Instance.Entity.Get<Harvester>());
        }
        if (clock >= collection.RetireAt && !collection.DeliverHome)
        {
          gem.ShouldDestroy = true;
          _gpuCollections[i] = _gpuCollections[^1];
          _gpuCollections.RemoveAt(_gpuCollections.Count - 1);
          continue;
        }
        ++i;
      }
    }

    private void WakeNearMagnets(GemSpatialIndex grid)
    {
      foreach (var magnet in MagnetizerCache.ActiveMagnets)
        foreach (int index in grid.Query(magnet.Position.X, magnet.Position.Y, Gem.MagnetRange, Gem.MagnetRange))
        {
          var gem = _gemMapper.Get(grid.Gems[index].EntityId);
          if (gem != null && gem.UpdateRegistered) Wake(gem);
        }
    }

    private bool ClickOverlaps(int index, Vector2 position, float radius)
    {
      var grid = HarvesterCollectionSystem.Instance.flatSpatialHash;
      var gem = _gemMapper.Get(grid.Gems[index].EntityId);
      return gem != null && gem.IsLive && !gem.PickedUp && !gem.WasClicked && gem.OverlapsClick(position, radius);
    }

    private bool CollectManualGem(int index, double multiplier)
    {
      var grid = HarvesterCollectionSystem.Instance.flatSpatialHash;
      if (!grid.IsAvailable(index)) return false;
      ref var data = ref grid.Gems[index];
      var gem = _gemMapper.Get(data.EntityId);
      if (gem == null || !gem.UpdateRegistered || gem.PickedUp || gem.WasClicked || gem.ShouldDestroy) return false;
      multiplier *= 1 + BuriedGems.Dig(UpgradeManager.Instance.UG.ClickDig);
      gem.ManualClickBonus = UntitledGemGameGameScreen.Instance.ClickUtility.BonusValue(gem.BaseValue, multiplier);
      gem.OnClicked(false);
      UntitledGemGameGameScreen.Instance.OnGemHandCollected();
      return true;
    }

    // Tidal Pull and Magnet Cursor send a gem home like a click does, without counting as one:
    // no combo, no click talents.
    private bool PullGemHome(int index)
    {
      var grid = HarvesterCollectionSystem.Instance.flatSpatialHash;
      if (!grid.IsAvailable(index)) return false;
      var gem = _gemMapper.Get(grid.Gems[index].EntityId);
      if (gem == null || !gem.UpdateRegistered || gem.PickedUp || gem.WasClicked || gem.ShouldDestroy) return false;
      gem.ManualClickBonus = UntitledGemGameGameScreen.Instance.ClickUtility.BonusValue(gem.BaseValue,
        SignalStats.ClickValue * (1 + BuriedGems.Dig(UpgradeManager.Instance.UG.ClickDig)));
      gem.OnClicked(false);
      return true;
    }

    public const float MagnetCursorInterval = 0.1f;
    public const int MagnetCursorGems = 10;
    public const float TidalPullInterval = 8f;
    // The tide takes this share of the field's loose gems, from all over it.
    public const float TidalPullShare = 0.1f;
    public const int TidalPullMinimumGems = 500;
    // Seconds the tide's wave takes to run in to the home base. It starts a little beyond
    // the farthest gem it takes.
    public const float TidalPullWave = 1.3f;
    private const float TidalPullLead = 250f;
    private float _magnetCursorTimer, _tidalPullTimer;
    // The gems the running wave has yet to reach, sorted by distance from the home base. The
    // wave takes them from the far end.
    private (int Index, int Version)[] _tideGems = [];
    private float[] _tideDistances = [];
    private int[] _tidePicked = [];
    private int _tideLeft;
    // The wave, for RenderSystem: how far through its run it is (below zero when none is
    // running), where it runs to and the radius it started at.
    public float TidalWaveProgress { get; private set; } = -1f;
    public Vector2 TidalWaveCenter { get; private set; }
    public float TidalWaveRadius { get; private set; }

    // How far out the wave's front is: it falls onto the home base, slow at first and
    // fastest as it lands. ModuleEffects.fx (TidePS) draws the same curve.
    public static float TidalWaveFront(float radius, float progress) => radius * (1f - progress * progress);

    // Tidal Pull: every few seconds a wave runs in over the field onto the home base and
    // takes a share of the gems with it, each as the front passes it.
    private void UpdateTidalPull(GemSpatialIndex grid, float dt)
    {
      if (!UpgradeManager.Instance.UG.TidalPull || HomeBase.Instance?.Entity == null)
      {
        _tidalPullTimer = 0;
        _tideLeft = 0;
        TidalWaveProgress = -1f;
        return;
      }
      _tidalPullTimer += dt;
      if (_tidalPullTimer >= TidalPullInterval)
      {
        _tidalPullTimer = 0;
        StartTidalWave(grid, HomeBase.Instance.Entity.Get<Harvester>().BoundingCircle.Center);
        return;
      }
      if (TidalWaveProgress < 0f) return;
      TidalWaveProgress = Math.Min(1f, TidalWaveProgress + dt / TidalPullWave);
      float front = TidalWaveFront(TidalWaveRadius, TidalWaveProgress);
      while (_tideLeft > 0 && _tideDistances[_tideLeft - 1] >= front)
      {
        var (index, version) = _tideGems[--_tideLeft];
        // A slot recycled since the wave set out holds another gem.
        if (grid.SlotVersion(index) == version) PullGemHome(index);
      }
      if (TidalWaveProgress >= 1f) TidalWaveProgress = -1f;
    }

    private void StartTidalWave(GemSpatialIndex grid, Vector2 home)
    {
      int limit = Math.Max(TidalPullMinimumGems, (int)(grid.NumActiveGems * TidalPullShare));
      if (_tidePicked.Length < limit)
      {
        // Doubling keeps this to a few times in a run, as the field grows.
        int room = Math.Max(limit, _tidePicked.Length * 2);
        _tidePicked = new int[room];
        _tideGems = new (int, int)[room];
        _tideDistances = new float[room];
      }
      _tideLeft = grid.SampleAvailable(Random.Shared, _tidePicked.AsSpan(0, limit));
      TidalWaveProgress = -1f;
      if (_tideLeft == 0) return;
      for (int i = 0; i < _tideLeft; ++i)
      {
        int index = _tidePicked[i];
        _tideGems[i] = (index, grid.SlotVersion(index));
        _tideDistances[i] = Vector2.Distance(new Vector2(grid.Gems[index].X, grid.Gems[index].Y), home);
      }
      _tideDistances.AsSpan(0, _tideLeft).Sort(_tideGems.AsSpan(0, _tideLeft));
      TidalWaveProgress = 0f;
      TidalWaveCenter = home;
      TidalWaveRadius = _tideDistances[_tideLeft - 1] + TidalPullLead;
    }

    public Entity GetEntityP(int entityId) => GetEntity(entityId);

    public void FinishPrestigeCollection()
    {
      foreach (var gem in _live)
        gem.ShouldDestroy = true;
    }

    public override void Initialize(IComponentMapperService mapperService)
      => _gemMapper = mapperService.GetMapper<Gem>();

    public override void Update(GameTime gameTime)
    {
      var grid = HarvesterCollectionSystem.Instance.flatSpatialHash;
      var mouse = GameInput.Mouse;
      var mousePosition = m_camera.ScreenToWorld(mouse.Position.ToVector2());
      var screen = UntitledGemGameGameScreen.Instance;
      screen.CaptureGemPointer(mouse.Position.ToVector2(), JapeFramework.BaseGame.BoxingViewportAdapter.Viewport.Bounds,
        mouse.IsButtonDown(MouseButton.Right));
      bool hovering = screen.GemClickInputEnabled;
      float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
      Gem.FlightClock += dt;
      bool clicked = screen.WorldClickTriggered;
      SpawnerEffects.Update(dt);
      var bounds = PlayAreaBounds.ForCamera(m_camera);
      bool boundsChanged = bounds.Minimum != _previousBounds.Minimum || bounds.Maximum != _previousBounds.Maximum;
      _previousBounds = bounds;
      bool magnetsActive = MagnetizerCache.ActiveMagnets.Count > 0;
      UpdateTractorBelt(screen, grid, mouse.WasButtonPressed(MouseButton.Right),
        mouse.IsButtonDown(MouseButton.Right), hovering, mousePosition, dt);
      // Idle gems sleep indefinitely. Only camera changes require a population-wide
      // update; magnets wake the gems in their reach each frame. The extraction's
      // collapse swallows the field on the GPU (Gem.Swallow), so it wakes nothing.
      if (boundsChanged)
        foreach (var gem in _live) Wake(gem);
      else if (magnetsActive)
        WakeNearMagnets(grid);
      UpdateGpuCollections();

      // Hover and clicks use the same persistent index instead of touching every gem.
      ++_hoverFrame;
      _nextHovered.Clear();
      _directClicks.Clear();
      float clickRadius = screen.GemClickRadius;
      if (hovering && !mouse.IsButtonDown(MouseButton.Right))
      {
        foreach (int index in grid.QueryClickCandidates(mousePosition.X, mousePosition.Y, clickRadius))
        {
          var gem = _gemMapper.Get(grid.Gems[index].EntityId);
          // Factory spawns are indexed before ECS registers their components.
          if (gem == null || !gem.UpdateRegistered || gem.ShouldDestroy
            || !gem.OverlapsClick(mousePosition, clickRadius)) continue;
          gem.SetHovered(true);
          gem.HoverFrame = _hoverFrame;
          _nextHovered.Add(gem);
          if (clicked) _directClicks.Add(index);
        }
      }
      // Magnet Cursor: the cursor keeps picking up what it hovers, without a click.
      if (hovering && UpgradeManager.Instance.UG.MagnetCursor && !mouse.IsButtonDown(MouseButton.Right))
      {
        _magnetCursorTimer += dt;
        if (_magnetCursorTimer >= MagnetCursorInterval)
        {
          _magnetCursorTimer = 0;
          int pulled = 0;
          foreach (var gem in _nextHovered)
            if (pulled < MagnetCursorGems && PullGemHome(gem.GridIndex)) ++pulled;
        }
      }
      UpdateTidalPull(grid, dt);
      if (clicked && UntitledGemGameGameScreen.Instance.ClickUtility.Activate(
        grid, _directClicks, mousePosition, UpgradeManager.Instance.UG, _collectManualGem, System.Random.Shared.NextDouble(),
        UpgradeManager.Instance.Signals, UpgradeManager.Instance.UGM,
        clickRadius, _clickOverlaps))
        AudioManager.Instance.PlaySound(SoundEvent.GemClick);
      foreach (var gem in _hovered)
        if (gem.UpdateRegistered && gem.HoverFrame != _hoverFrame) gem.SetHovered(false);
      (_hovered, _nextHovered) = (_nextHovered, _hovered);

      for (int i = 0; i < _awake.Count;)
      {
        var gem = _awake[i];
        if (!gem.ShouldDestroy)
        {
          var previousPosition = gem.VisualPosition;
          var previousScale = gem.VisualScale;
          gem.Update(gameTime, dt);
          gem.ConstrainToPlayArea(bounds);
          if (previousPosition != gem.VisualPosition || previousScale != gem.VisualScale)
            RenderGemSystem.Instance?.UpdateGem(gem.Id);
          if (!gem.PickedUp && !gem.WasClicked)
            gem.SynchronizeSpatialIndex(grid);

          // Clicked gems have left the index. Deliver directly on arrival so
          // their flight never needs a spatial query or a second claim. The Tractor
          // Belt delivers its own gems at the end of the belt.
          if (gem.WasClicked && !gem.PickedUp && !gem.CollectingOnGpu && !gem.RidingTractorBelt)
          {
            var home = HomeBase.Instance.Entity.Get<Harvester>();
            float reach = BaseStats.GetHarvesterCollectionRange(home) + gem.CollectionRadius;
            if (Vector2.DistanceSquared(gem.BoundingCircle.Center, home.BoundingCircle.Center) <= reach * reach)
              HarvesterCollectionSystem.Instance.CollectGem(gem, home);
          }
        }

        if (gem.ShouldDestroy)
        {
          var entity = GetEntity(gem.Id);
          Sleep(gem);
          RemoveLive(gem);
          gem.UpdateRegistered = false;
          grid.RecycleIndex(gem.GridIndex);
          RenderGemSystem.Instance?.RemoveGem(gem.Id);
          EntityFactory.Instance.ParkGem(entity, gem);
        }
        else if (!gem.NeedsUpdate)
          Sleep(gem);
        else
          ++i;
      }
    }
  }
}
