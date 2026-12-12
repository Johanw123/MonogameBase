namespace LabGame.Sim;

/// <summary>
/// Door-pool fights: hordes. Each act has eight, built from its crowd (<see cref="ActPools"/>) on
/// the act's curve (<see cref="EnemyScaling"/>), and each has its own character so a door says
/// what kind of crowd is behind it: a fast swarm, a slow wall of bruisers, a surge from one side,
/// a pincer, crescendos with lulls between them, or a crowd escorting specials and captains.
/// Specials and captains are few; shooters (marked shots only) appear in two rooms per act at most.
/// </summary>
public static class StandardEncounters
{
  internal static void Register()
  {
    for (int act = 1; act <= SimConst.Acts; act++) RegisterAct(act);
  }

  private static void RegisterAct(int act)
  {
    var p = ActPools.For(act);
    var f = p.Fodder;
    switch (act)
    {
      case 1:
        Add(p, "ashtide", "Ash Tide", "A steady tide of thralls; an Ironhorn Charger rides in behind it.",
          ActPools.Curve(act).MixedCrowd(p).Special(p.Captain(0), 0.55f));
        Add(p, "mitestorm", "Mite Storm", "Hundreds of cinder mites and ember wisps, fast and frail. Keep moving and keep swinging.",
          ActPools.Curve(act, size: 1.3f, pace: 1.5f, alive: 1.3f)
            .Add(f.Swarmer, 6f).Add(f.Sprinter, 3f, from: 0.2f).Add(f.Walker, 1.5f));
        Add(p, "slagwall", "Slag Wall", "Slow ranks of slag hulks and kiln brands with Stonehide Brutes among them. Hard to push back.",
          ActPools.Curve(act, size: 0.6f, pace: 0.75f, alive: 0.7f)
            .Add(f.Bruiser, 1.3f).Add(f.Walker, 4.5f).Add(f.Striker, 1f, from: 0.2f)
            .Special(TrashEnemies.StonehideBrute, 0.3f).Special(TrashEnemies.StonehideBrute, 0.7f));
        Add(p, "cindersurge", "Cinder Surge", "The whole crowd pours in from one side of the room.",
          Side(ActPools.Curve(act, size: 1.1f, pace: 1.2f), HordeEntry.OneSide)
            .Add(f.Walker, 5f).Add(f.Swarmer, 3f).Add(f.Sprinter, 1f, from: 0.3f).Add(f.Bruiser, 0.4f, from: 0.5f));
        Add(p, "broodnest", "Brood Nest", "A Brood Matron holds the middle while the nest empties at you in waves.",
          Pulse(ActPools.Curve(act), 11f).MixedCrowd(p).Special(CaptainEnemies.BroodMatron, 0f));
        Add(p, "pyre", "Emberseer's Pyre", "An Emberseer calls fire under you from behind a crowd of brands.",
          ActPools.Curve(act, size: 0.9f).Add(f.Walker, 5f).Add(f.Striker, 1.5f).Add(f.Swarmer, 1.5f)
            .Special(CaptainEnemies.Emberseer, 0.35f));
        Add(p, "rabble", "Endless Rabble", "Crescendo after crescendo, each one bigger, with two Stonehide Brutes at the end.",
          Pulse(ActPools.Curve(act, size: 1.25f, alive: 1.2f), 13f).MixedCrowd(p)
            .Special(TrashEnemies.StonehideBrute, 0.85f, 2));
        Add(p, "kilnguard", "Kiln Guard", "A pincer: thralls and brands from two sides, cinder ticks that burst in the middle.",
          Side(ActPools.Curve(act), HordeEntry.OppositeSides).Add(f.Walker, 5f).Add(f.Striker, 1f).Add(f.Swarmer, 2f)
            .Special(TrashEnemies.CinderTick, 0.25f, 2).Special(TrashEnemies.CinderTick, 0.6f, 2));
        break;

      case 2:
        Add(p, "boghorde", "Bog Horde", "The Mire's ordinary crowd; the Mirefather wades in at its back.",
          ActPools.Curve(act).MixedCrowd(p).Special(CaptainEnemies.Mirefather, 0.6f));
        Add(p, "leechswarm", "Leech Swarm", "Leeches and bog flies by the hundred, fast and frail.",
          ActPools.Curve(act, size: 1.3f, pace: 1.5f, alive: 1.3f)
            .Add(f.Swarmer, 6f).Add(f.Sprinter, 3f, from: 0.2f).Add(f.Walker, 1.5f));
        Add(p, "peatwall", "Peat Wall", "Peat hulks shrug off fire and knockback; Bloat Oozes split among them.",
          ActPools.Curve(act, size: 0.6f, pace: 0.75f, alive: 0.7f)
            .Add(f.Bruiser, 1.3f).Add(f.Walker, 4.5f).Add(f.Striker, 1f, from: 0.2f)
            .Special(MireEnemies.BloatOoze, 0.3f).Special(MireEnemies.BloatOoze, 0.7f));
        Add(p, "mireflank", "Mire Flank", "Everything comes from one side, with Pouncers leaping out ahead of it.",
          Side(ActPools.Curve(act, size: 1.1f, pace: 1.2f), HordeEntry.OneSide)
            .Add(f.Walker, 5f).Add(f.Swarmer, 3f).Add(f.Sprinter, 1f, from: 0.3f).Add(f.Bruiser, 0.4f, from: 0.5f)
            .Special(MireEnemies.Pouncer, 0.2f, 2).Special(MireEnemies.Pouncer, 0.55f, 2));
        Add(p, "sporefield", "Spore Field", "Spore bloaters drift in under mortar fire: keep moving between the marks.",
          ActPools.Curve(act, size: 0.9f).Add(f.Walker, 5f).Add(f.Striker, 0.9f).Add(f.Swarmer, 1.5f)
            .Special(MireEnemies.SporeMortar, 0.15f).Special(MireEnemies.SporeMortar, 0.6f));
        Add(p, "undermined", "Undermined", "Tunnelers burrow under the crowd and erupt beneath you.",
          Pulse(ActPools.Curve(act), 12f).MixedCrowd(p)
            .Special(MireEnemies.Tunneler, 0.2f).Special(MireEnemies.Tunneler, 0.45f).Special(MireEnemies.Tunneler, 0.7f));
        Add(p, "thornsnare", "Thorn Snare", "Lashvine pairs string thorn beams across the crowd's path.",
          ActPools.Curve(act).MixedCrowd(p).Special(MireEnemies.Lashvine, 0.15f, 2).Special(MireEnemies.Lashvine, 0.55f, 2));
        Add(p, "risingmire", "Rising Mire", "A pincer that swells and ebbs, bigger every time; the Mirefather and the Sporemother come last.",
          Pulse(Side(ActPools.Curve(act, size: 1.1f, alive: 1.2f), HordeEntry.OppositeSides), 14f).MixedCrowd(p)
            .Special(CaptainEnemies.Mirefather, 0.8f).Special(CaptainEnemies.Sporemother, 0.9f));
        break;

      default:
        Add(p, "legion", "Gilded Legion", "Rank after rank of conscripts; the Bastion Warden marches at the back.",
          ActPools.Curve(act).MixedCrowd(p).Special(CaptainEnemies.BastionWarden, 0.6f));
        Add(p, "skirmish", "Skirmisher Screen", "Skirmishers and penitents by the hundred, fast and frail.",
          ActPools.Curve(act, size: 1.3f, pace: 1.5f, alive: 1.3f)
            .Add(f.Swarmer, 6f).Add(f.Sprinter, 3f, from: 0.2f).Add(f.Walker, 1.5f));
        Add(p, "shieldwall", "Shield Wall", "Ironclads that blades and arrows glance off, with Bulwarks in the line.",
          ActPools.Curve(act, size: 0.6f, pace: 0.75f, alive: 0.7f)
            .Add(f.Bruiser, 1.3f).Add(f.Walker, 4.5f).Add(f.Striker, 1f, from: 0.2f)
            .Special(BastionEnemies.Bulwark, 0.3f).Special(BastionEnemies.Bulwark, 0.7f));
        Add(p, "flankcharge", "Flanking Charge", "Lancers and conscripts charge in from one side; Veilblades blink ahead of them.",
          Side(ActPools.Curve(act, size: 1.1f, pace: 1.2f), HordeEntry.OneSide)
            .Add(f.Walker, 5f).Add(f.Striker, 1.5f).Add(f.Swarmer, 2f).Add(f.Sprinter, 1f, from: 0.3f)
            .Special(BastionEnemies.Veilblade, 0.25f, 2).Special(BastionEnemies.Veilblade, 0.6f));
        Add(p, "killzone", "Kill Zone", "Two Longshots lock lanes through the crowd while a banner drives it on.",
          ActPools.Curve(act, size: 0.9f).MixedCrowd(p)
            .Special(BastionEnemies.Longshot, 0.1f, 2).Special(BastionEnemies.StandardBearer, 0.4f));
        Add(p, "bannerhost", "Banner Host", "Standard-Bearers raise banners over the crowd: hardened and quickened, it presses harder.",
          Pulse(ActPools.Curve(act), 12f).MixedCrowd(p)
            .Special(BastionEnemies.StandardBearer, 0.2f).Special(BastionEnemies.StandardBearer, 0.6f));
        Add(p, "bladecourt", "Court of Blades", "The Veil Duelist hunts you through a screen of skirmishers.",
          ActPools.Curve(act, size: 1.1f, pace: 1.2f).Add(f.Swarmer, 4f).Add(f.Walker, 3f).Add(f.Sprinter, 1.5f, from: 0.3f)
            .Special(CaptainEnemies.VeilDuelist, 0.3f).Special(BastionEnemies.Veilblade, 0.65f, 2));
        Add(p, "fallenbastion", "Siege of the Bastion", "A pincer that swells and ebbs; the Warden and the Duelist lead the last assaults.",
          Pulse(Side(ActPools.Curve(act, size: 1.1f, alive: 1.2f), HordeEntry.OppositeSides), 14f).MixedCrowd(p)
            .Special(CaptainEnemies.BastionWarden, 0.5f).Special(CaptainEnemies.VeilDuelist, 0.85f));
        break;
    }
  }

  private static void Add(ActPools.Pool p, string key, string name, string description, HordeDef horde) =>
    Content.AddEncounter(new EncounterDef(key, name)
    {
      Description = description,
      MinAct = p.Act,
      MaxAct = p.Act,
      Horde = horde,
      Layouts = p.Layouts,
    });

  private static HordeDef Side(HordeDef h, HordeEntry entry)
  {
    h.Entry = entry;
    return h;
  }

  private static HordeDef Pulse(HordeDef h, float seconds)
  {
    h.PulseSeconds = seconds;
    return h;
  }
}
