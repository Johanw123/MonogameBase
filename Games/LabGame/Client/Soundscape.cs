using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Audio;

namespace LabGame.Client;

/// <summary>One voice per cue. Repeated damage and horde summaries share a gate, independent of sim tick rate.</summary>
public sealed class Soundscape : IDisposable
{
  private enum Cue
  {
    Click, Gold, Clear, Down, Revive, Heal, Ice, Critical, Draw, Sweep, Impact, Hurt,
    Break, Fire, Inferno, Thunder, Rift, Phase, Spirit, Hex, Horn, Step, Slam
  }

  private readonly Dictionary<Cue, SoundEffect> clips = new();
  private readonly Dictionary<Cue, SoundEffectInstance> voices = new();
  private readonly float[] next = new float[Enum.GetValues<Cue>().Length];
  private readonly Random variation = new(361);
  private float clock;
  private bool enabled;

  public void Load()
  {
    try
    {
      foreach (var cue in Enum.GetValues<Cue>())
      {
        using var stream = JapeFramework.TitleFiles.OpenStream($"Content/Audio/{cue.ToString().ToLowerInvariant()}.wav");
        var clip = SoundEffect.FromStream(stream);
        clips.Add(cue, clip);
        voices.Add(cue, clip.CreateInstance());
      }
    }
    catch (Exception ex)
    {
      // A headless machine or a browser without an audio device must still be playable.
      Disable(ex);
    }
  }

  public void Update(float seconds, bool audible)
  {
    clock += seconds;
    if (enabled && !audible)
      foreach (var voice in voices.Values) voice.Stop();
    enabled = audible && voices.Count > 0;
  }

  public void Click() => Play(Cue.Click, .28f);
  public void Footstep() => Play(Cue.Step, .075f, gap: .11f);

  private void Play(Cue cue, float volume, float pan = 0, float gap = .12f, bool priority = false)
  {
    if (!enabled || (!priority && clock < next[(int)cue])) return;
    var voice = voices[cue];
    try
    {
      if (voice.State == SoundState.Playing)
      {
        if (!priority) return;
        voice.Stop();
      }
      voice.Volume = volume;
      voice.Pan = Math.Clamp(pan, -.64f, .64f);
      voice.Pitch = cue is Cue.Click or Cue.Down or Cue.Revive or Cue.Clear ? 0 : (variation.NextSingle() - .5f) * .14f;
      voice.Play();
      next[(int)cue] = clock + gap;
    }
    catch (Exception ex) { Disable(ex); }
  }

  public void Process(List<SimEvent> events, Scene scene, int localUnit, int player)
  {
    if (!enabled || events.Count == 0) return;
    scene.TryGetPosition(localUnit, out var listener, out _);
    // Resolve local casts before allies so a matching spell nearby can't drown out our own.
    foreach (var e in events)
      if (e.Type == SimEventType.Cast && localUnit != 0 && e.Source == localUnit)
        Cast(e.Def, true, 0);
    foreach (var e in events)
    {
      switch (e.Type)
      {
        case SimEventType.Cast:
          if (e.Source != localUnit && scene.TryGetState(e.Source, out var caster) && caster.Kind == UnitKind.Hero)
            Cast(e.Def, false, (caster.Position.X - listener.X) / 1350);
          break;
        case SimEventType.Damage:
        case SimEventType.DamageSummary:
          if ((e.Flags & SimEventFlags.DoT) != 0) break;
          if (e.Type == SimEventType.Damage && e.Target == localUnit) Play(Cue.Hurt, .31f, gap: .3f);
          else if (e.Source == localUnit && localUnit != 0)
          {
            var hit = e.Pos;
            if (e.Type == SimEventType.Damage) scene.TryGetPosition(e.Target, out hit, out _);
            Play(e.IsCrit ? Cue.Critical : Cue.Impact, e.IsCrit ? .21f : .16f, (hit.X - listener.X) / 1450, .16f);
          }
          break;
        case SimEventType.Death:
        case SimEventType.DeathSummary:
          Play(Cue.Break, .14f, (e.Pos.X - listener.X) / 1400, .34f);
          break;
        case SimEventType.ZoneTriggered:
          if ((ZoneVisual)e.Sub == ZoneVisual.Meteor ||
              ((ZoneVisual)e.Sub == ZoneVisual.Eruption && Content.Abilities.Get(e.Def)?.Key == "vanguard.rift"))
          {
            float distance = System.Numerics.Vector2.Distance(listener, e.Pos);
            Play(Cue.Slam, .46f * Math.Clamp(1f - distance / 1900f, 0, 1), (e.Pos.X - listener.X) / 1350, .28f);
          }
          break;
        case SimEventType.HeroDowned: Play(Cue.Down, .44f); break;
        case SimEventType.HeroRevived: Play(Cue.Revive, .41f); break;
        case SimEventType.RewardChosen when e.Target == player:
        case SimEventType.GoldGained when e.Target == player: Play(Cue.Gold, .23f, gap: .65f); break;
        case SimEventType.RoomEntered when (RoomKind)e.Sub == RoomKind.Boss:
        case SimEventType.BossEnraged: Play(Cue.Horn, .42f, gap: 2); break;
        case SimEventType.RoomCleared: Play(Cue.Clear, .37f); break;
        case SimEventType.DoorChosen: Play(Cue.Phase, .25f); break;
      }
    }
  }

  private void Cast(int id, bool local, float pan)
  {
    if (Content.Abilities.Get(id) is not { } ability) return;
    Cue cue = ability.Key switch
    {
      "vanguard.sweep" or "vanguard.rush" => Cue.Sweep,
      "vanguard.bellow" or "support.pack" => Cue.Horn,
      "vanguard.stomp" or "vanguard.rift" or "marksman.hailfall" => Cue.Rift,
      "marksman.roll" or "mage.flicker" => Cue.Phase,
      "mage.cinderbolt" => Cue.Fire,
      "mage.skyfall" or "mage.tide" => Cue.Inferno,
      "mage.rimenova" => Cue.Ice,
      "mage.arclash" => Cue.Thunder,
      "support.spiritbolt" => Cue.Spirit,
      "support.hex" or "marksman.snare" => Cue.Hex,
      "support.verdant" or "support.ward" or "support.totem" => Cue.Heal,
      _ => Cue.Draw
    };
    float volume = ability.IsBasicAttack ? .23f : .39f;
    Play(cue, volume * (local ? 1 : .38f), pan, .1f, local);
  }

  private void Disable(Exception ex)
  {
    Console.Error.WriteLine($"Sound effects unavailable: {ex.Message}");
    Dispose();
  }

  public void Dispose()
  {
    enabled = false;
    foreach (var voice in voices.Values) voice.Dispose();
    foreach (var clip in clips.Values) clip.Dispose();
    voices.Clear();
    clips.Clear();
  }
}
