using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>The colour language of the game. Anything not listed falls back to a neutral colour.</summary>
public static class Palette
{
  public static readonly Color Void = new(12, 14, 18);

  // Teams. Friendly things lean teal, hostile things lean red.
  public static readonly Color Friendly = new(70, 220, 200);
  public static readonly Color Hostile = new(255, 70, 56);
  public static readonly Color HostileDark = new(120, 22, 18);

  // Zones.
  public static readonly Color Telegraph = new(255, 56, 40);
  public static readonly Color TelegraphCore = new(255, 120, 60);
  public static readonly Color Fire = new(255, 120, 40);
  public static readonly Color Frost = new(130, 210, 255);
  public static readonly Color Heal = new(18, 152, 126);
  public static readonly Color Portal = new(170, 110, 255);

  // Bars.
  public static readonly Color HpEnemy = new(225, 76, 80);
  public static readonly Color HpAlly = new(33, 161, 144);
  public static readonly Color HpLocal = new(18, 152, 126);
  public static readonly Color HpTrail = new(255, 236, 200);
  public static readonly Color Shield = new(120, 220, 255);
  public static readonly Color BarBack = new(18, 20, 26, 220);

  public static readonly Color Gold = new(255, 204, 72);
  public static readonly Color Elite = new(255, 190, 60);
  public static readonly Color Legendary = new(255, 160, 40);
  public static readonly Color Boss = new(230, 50, 70);

  private static readonly Color[] Players =
  [
    new(80, 196, 255),
    new(255, 170, 60),
    new(236, 100, 200),
    new(150, 220, 90),
  ];

  /// <summary>Colour that marks a player's hero, name and frames.</summary>
  public static Color Player(int playerId) => playerId >= 0 ? Players[playerId % Players.Length] : Friendly;

  public static Color Damage(DamageType type) => type switch
  {
    DamageType.Physical => new Color(236, 230, 218),
    DamageType.Fire => new Color(255, 140, 50),
    DamageType.Cold => new Color(120, 210, 255),
    DamageType.Lightning => new Color(255, 232, 80),
    DamageType.Arcane => new Color(200, 140, 255),
    _ => Color.White,
  };

  public static Color Affix(EliteAffix affix) => affix switch
  {
    EliteAffix.Hasted => new Color(255, 230, 90),
    EliteAffix.Shielded => new Color(120, 220, 255),
    EliteAffix.Volatile => new Color(255, 130, 40),
    EliteAffix.Vampiric => new Color(210, 40, 80),
    EliteAffix.Frenzied => new Color(255, 70, 60),
    EliteAffix.Juggernaut => new Color(170, 150, 130),
    EliteAffix.Molten => new Color(255, 110, 30),
    EliteAffix.Warded => new Color(150, 190, 255),
    _ => new Color(230, 230, 230),
  };

  public static string AffixName(EliteAffix affix) => affix switch
  {
    EliteAffix.Hasted => "Hasted",
    EliteAffix.Shielded => "Shielded",
    EliteAffix.Volatile => "Volatile",
    EliteAffix.Vampiric => "Vampiric",
    EliteAffix.Frenzied => "Frenzied",
    EliteAffix.Juggernaut => "Juggernaut",
    EliteAffix.Molten => "Molten",
    EliteAffix.Warded => "Warded",
    _ => affix.ToString(),
  };

  public static string AffixDescription(EliteAffix affix) => affix switch
  {
    EliteAffix.Hasted => "Faster movement and abilities.",
    EliteAffix.Shielded => "Starts with a large shield.",
    EliteAffix.Volatile => "Explodes after death; the blast is telegraphed.",
    EliteAffix.Vampiric => "Heals for part of the damage it deals.",
    EliteAffix.Frenzied => "Deals more damage.",
    EliteAffix.Juggernaut => "More health, resists crowd control.",
    EliteAffix.Molten => "Leaves burning ground where it walks.",
    EliteAffix.Warded => "Takes much less damage from far away: close in.",
    _ => "",
  };

  public static Color Reward(RewardType type) => type switch
  {
    RewardType.Gold => Gold,
    RewardType.Gem => new Color(90, 200, 255),
    RewardType.Shard => new Color(160, 230, 140),
    RewardType.Relic => new Color(220, 130, 255),
    RewardType.Socket => new Color(200, 210, 230),
    RewardType.Legendary => Legendary,
    _ => new Color(160, 170, 185),
  };

  public static string RewardName(RewardType type) => type switch
  {
    RewardType.Gold => "Gold",
    RewardType.Gem => "Support gem",
    RewardType.Shard => "Upgrade",
    RewardType.Relic => "Relic",
    RewardType.Socket => "Socket",
    RewardType.Legendary => "Legendary",
    RewardType.None => "None",
    _ => type.ToString(),
  };

  public static Color Room(RoomKind kind, bool elite) => kind switch
  {
    RoomKind.Shop => Gold,
    RoomKind.Boss => Boss,
    _ when elite => Elite,
    _ => new Color(110, 170, 255),
  };
}
