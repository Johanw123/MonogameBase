using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>
/// Turns ability keys into cast commands. By default a key press starts aiming (the world
/// draws the ability's indicator) and the release casts; a left click while aiming casts too
/// and right click cancels. With <see cref="ClientSettings.CastOnPress"/> the press casts at
/// once. Unit-targeted casts send the unit the indicator highlights, so what the player sees
/// is what the host resolves.
/// </summary>
public sealed class CastController
{
  /// <summary>The slot being aimed (key held), or -1.</summary>
  public int AimingSlot { get; private set; } = -1;

  /// <summary>Left button went to confirming a cast; no basic attack until it is released.</summary>
  public bool SuppressAttack { get; private set; }

  public void Cancel()
  {
    AimingSlot = -1;
  }

  /// <param name="enabled">False while the hero cannot act or the mouse belongs to a screen.</param>
  public void Update(InputSampler input, ClientSettings settings, Scene scene, BuildCache build, ISession session, bool enabled, bool mouseOnUi)
  {
    if (SuppressAttack && !input.Down(GameAction.Attack)) SuppressAttack = false;
    var hero = build.Hero;
    if (!enabled || hero == null || scene.LocalHeroIndex < 0 || !scene.Units[scene.LocalHeroIndex].Alive)
    {
      AimingSlot = -1;
      return;
    }
    if (input.Pressed(GameAction.CancelCast)) AimingSlot = -1;

    for (int slot = 1; slot < SimConst.AbilitySlots; slot++)
    {
      if (!input.Pressed(Bindings.ForSlot(slot)) || hero.Abilities[slot] == null) continue;
      if (settings.CastOnPress)
      {
        Cast(slot, input.Aim, scene, hero, session);
        AimingSlot = -1;
      }
      else AimingSlot = slot;
    }

    if (AimingSlot < 0) return;
    if (input.Released(Bindings.ForSlot(AimingSlot)))
    {
      Cast(AimingSlot, input.Aim, scene, hero, session);
      AimingSlot = -1;
    }
    else if (input.Pressed(GameAction.Attack) && !mouseOnUi)
    {
      Cast(AimingSlot, input.Aim, scene, hero, session);
      AimingSlot = -1;
      SuppressAttack = true;
    }
  }

  /// <summary>The unit a cast of <paramref name="def"/> at the aim point would target (scene index), or -1.</summary>
  public static int TargetFor(AbilityDef def, Scene scene, NVector2 aim) => def.Targeting switch
  {
    TargetingType.UnitEnemy => Aiming.FindTarget(scene, scene.LocalHeroIndex, aim, hostile: true),
    TargetingType.UnitAlly => Aiming.FindTarget(scene, scene.LocalHeroIndex, aim, hostile: false) is int i && i >= 0 ? i : scene.LocalHeroIndex,
    _ => -1,
  };

  private static void Cast(int slot, NVector2 aim, Scene scene, HeroDef hero, ISession session)
  {
    var def = hero.Abilities[slot];
    int target = 0;
    int index = TargetFor(def, scene, aim);
    if (index >= 0) target = scene.Units[index].S.Id;
    session.SendCommand(PlayerCommand.CastAbility(slot, aim, target));
  }
}
