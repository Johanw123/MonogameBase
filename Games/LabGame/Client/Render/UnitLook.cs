using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>
/// How a unit definition is drawn, derived once from the definition tables (name, colour,
/// arrival time). Heroes, enemies and summons added to the content later get a look
/// automatically; unknown ids get a neutral one.
/// </summary>
public sealed class UnitLook
{
  private static readonly Dictionary<int, UnitLook> cache = new();

  public string Name = "Unknown";
  public Color Color = new(180, 180, 190);
  public HeroDef? Hero;
  public EnemyDef? Enemy;
  /// <summary>Seconds an enemy takes to arrive (spawn-in fade).</summary>
  public float SpawnSeconds = 0.7f;

  public static UnitLook For(UnitKind kind, int defId)
  {
    int key = ((int)kind << 24) | (defId & 0xFFFFFF);
    if (cache.TryGetValue(key, out var look)) return look;
    look = new UnitLook();
    if (kind == UnitKind.Hero)
    {
      var hero = Content.Heroes.Get(defId);
      if (hero != null)
      {
        look.Hero = hero;
        look.Name = hero.Name;
        look.Color = Gfx.Opaque(Gfx.Rgba(hero.Color));
      }
    }
    else
    {
      var enemy = Content.Enemies.Get(defId);
      if (enemy != null)
      {
        look.Enemy = enemy;
        look.Name = enemy.Name;
        look.Color = Gfx.Opaque(Gfx.Rgba(enemy.Color));
        look.SpawnSeconds = MathF.Max(0.05f, enemy.SpawnSeconds);
      }
    }
    cache[key] = look;
    return look;
  }
}
