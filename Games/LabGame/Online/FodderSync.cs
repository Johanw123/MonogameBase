using System;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Online;

// Horde (fodder) replication. Fodder do not go through the snapshot delta codec: they are too
// many. Instead every client holds a model of each fodder (position, velocity and the tick they
// were set) that moves it in a straight line, and the host keeps an exact mirror of each
// client's model. Spawns, deaths, look changes (action, statuses) and the health of elites are
// sent to each client in full, in the next state; position corrections share a fixed byte
// budget per client, spent on the fodder whose model is furthest off, weighted by closeness to
// that client's hero, and first of all on fodder that just started or stopped walking or were
// knocked away. The transport is reliable and ordered, so the host updates its mirror as it
// sends and never needs acknowledgements: both sides run the same integer arithmetic on the
// same records. The client eases each correction in at a bounded speed, so bodies never jump.

/// <summary>The motion model both ends run (integer, so host mirror and client agree exactly).</summary>
internal static class FodderModel
{
  /// <summary>Model positions are in 1/16 world units.</summary>
  public const int Scale = 16;
  /// <summary>Velocities on the wire are in 1/8 world unit per tick (model velocity is twice that).</summary>
  public const int WireVelocityScale = 8;
  /// <summary>A fodder not corrected for this long stops where the model has it.</summary>
  public const int MaxExtrapolationTicks = 45;
  /// <summary>Slots above this are not replicated (the sim keeps them dense: a few thousand).</summary>
  public const int MaxSlots = 1 << 16;
  /// <summary>Most kinds (def, max hp, radius, affixes, team) numbered on the wire before the table restarts.</summary>
  public const int MaxKinds = 1024;

  /// <summary>How a fodder moves now: walking (velocity estimated over a few ticks), standing (in reach of its target, stunned, rooted), or forced (knocked back, pulled).</summary>
  public const byte Walking = 0, Standing = 1, Forced = 2;

  public static int Steps(int tick, int baseTick) => Math.Clamp(tick - baseTick, 0, MaxExtrapolationTicks);

  /// <summary>
  /// What a fodder looks like besides where it is: action (walking and standing are both 0, read
  /// back from the velocity) in the low byte, statuses above it.
  /// </summary>
  public static ulong PackLook(UnitAction action, StatusFlags statuses)
  {
    ulong a = action is UnitAction.Idle or UnitAction.Moving ? 0ul : (byte)action;
    return a | ((ulong)(uint)statuses << 8);
  }

  public static UnitAction LookAction(ulong look, bool moving)
  {
    var a = (UnitAction)(byte)look;
    return a != UnitAction.Idle ? a : moving ? UnitAction.Moving : UnitAction.Idle;
  }

  public static StatusFlags LookStatuses(ulong look) => (StatusFlags)(uint)(look >> 8);

  public static void WriteLook(ByteWriter w, ulong look)
  {
    w.Byte((byte)look);
    w.VarUInt((uint)(look >> 8));
  }

  public static ulong ReadLook(ref ByteReader r)
  {
    ulong a = r.Byte();
    return a | ((ulong)r.VarUInt() << 8);
  }

  /// <summary>Moving (and facing along the velocity) from a quarter unit per tick.</summary>
  public static bool IsMoving(int vx, int vy) => vx * vx + vy * vy >= 16;

  /// <summary>A velocity in 1/8 units per tick: two signed bytes, or (knockbacks) a marker byte and two shorts.</summary>
  public static void WriteVelocity(ByteWriter w, int vx, int vy)
  {
    if (vx is >= -127 and <= 127 && vy is >= -127 and <= 127)
    {
      w.Byte((byte)(sbyte)vx);
      w.Byte((byte)(sbyte)vy);
      return;
    }
    w.Byte(0x80);
    w.Short((short)vx);
    w.Short((short)vy);
  }

  public static void ReadVelocity(ref ByteReader r, out int vx, out int vy)
  {
    byte b = r.Byte();
    if (b == 0x80)
    {
      vx = r.Short();
      vy = r.Short();
      return;
    }
    vx = (sbyte)b;
    vy = (sbyte)r.Byte();
  }

  /// <summary>Wire velocity (1/8 units per tick) of a velocity in units per tick.</summary>
  public static int WireVelocity(float perTick) =>
    (int)Math.Clamp(MathF.Round(perTick * WireVelocityScale), short.MinValue + 1, short.MaxValue);

  // Health of elites, coarse (enough for a bar): hp in 63rds of max hp (63 = full), shield in
  // 32nds of max hp (up to about twice max hp).
  public const int FullHealth = 63;

  public static uint PackHealth(float hp, float shield, float maxHp)
  {
    if (!(maxHp > 0f)) return FullHealth;
    uint h = hp >= maxHp ? FullHealth : (uint)Math.Clamp((int)(hp / maxHp * FullHealth), 0, FullHealth - 1);
    uint s = shield > 0f ? (uint)Math.Clamp((int)MathF.Ceiling(shield / maxHp * 32f), 1, 63) : 0u;
    return h | s << 6;
  }

  /// <summary>Hp of packed health: the middle of its 63rd (so it packs back the same), or max hp when full.</summary>
  public static float HealthHp(uint packed, float maxHp) => (packed & 63) >= FullHealth ? maxHp : ((packed & 63) + 0.5f) * maxHp / FullHealth;
  /// <summary>Shield of packed health: the middle of its 32nd, 0 when none.</summary>
  public static float HealthShield(uint packed, float maxHp) => (packed >> 6 & 63) is var s and > 0 ? (s - 0.5f) * maxHp / 32f : 0f;

  /// <summary>Start of the fodder tail of a snapshot (ids strictly ascending from <see cref="SimConst.FodderIdBase"/>).</summary>
  public static int TailStart(Snapshot s)
  {
    int start = s.UnitCount;
    while (start > 0)
    {
      ref readonly var u = ref s.Units[start - 1];
      if (u.Id < SimConst.FodderIdBase || u.Rank != UnitRank.Fodder || u.Id - SimConst.FodderIdBase >= MaxSlots) break;
      if (start < s.UnitCount && u.Id >= s.Units[start].Id) break;
      start--;
    }
    return start;
  }
}

/// <summary>The fixed per-kind fields of a fodder, numbered on the wire.</summary>
internal struct FodderKind
{
  public int DefId;
  public float MaxHp;
  public float Radius;
  public EliteAffix Affixes;
  public Team Team;

  public readonly bool Matches(in UnitState u) =>
    u.DefId == DefId && u.MaxHp == MaxHp && u.Radius == Radius && u.Affixes == Affixes && u.Team == Team;

  public readonly void Write(ByteWriter w)
  {
    w.VarInt(DefId);
    w.Float(MaxHp);
    w.Float(Radius);
    w.Byte((byte)Affixes);
    w.Byte((byte)Team);
  }

  public static FodderKind Read(ref ByteReader r) => new()
  {
    DefId = r.VarInt(),
    MaxHp = r.Float(),
    Radius = r.Float(),
    Affixes = (EliteAffix)r.Byte(),
    Team = (Team)r.Byte(),
  };
}

/// <summary>Host: the fodder of the host's snapshots, tick by tick (births, deaths, looks, how they move, elite health).</summary>
internal sealed class FodderTrack
{
  /// <summary>Weight of the newest step in a walker's velocity estimate (an average smooths the crowd's shoving).</summary>
  public static float VelocitySmoothing = 0.3f;

  public int Tick = -1;
  /// <summary>Slots [0, SlotCount) may be alive.</summary>
  public int SlotCount;
  public int Count;
  public long Births, Deaths;
  public FodderKind[] Kinds = new FodderKind[16];
  public int KindCount;
  /// <summary>Bumped when the kind table restarts (every client then gets it again).</summary>
  public int KindsVersion;

  public bool[] Alive = new bool[256];
  /// <summary>Bumped on every birth (and kind change) of the slot: a different enemy.</summary>
  public uint[] Gen = new uint[256];
  /// <summary>Tick the slot's current enemy was first seen.</summary>
  public int[] Born = new int[256];
  public int[] Kind = new int[256];
  public ulong[] Look = new ulong[256];
  /// <summary>Position, and the velocity a model should get (units per tick).</summary>
  public float[] X = new float[256], Y = new float[256], Vx = new float[256], Vy = new float[256];
  public float[] Facing = new float[256];
  /// <summary><see cref="FodderModel.Walking"/>, <see cref="FodderModel.Standing"/> or <see cref="FodderModel.Forced"/>.</summary>
  public byte[] Mode = new byte[256];
  /// <summary>Packed coarse health (<see cref="FodderModel.PackHealth"/>), for kinds with affixes (elites).</summary>
  public uint[] Health = new uint[256];
  // A walker's velocity estimate (kept through a knockback or a stop).
  private float[] wx = new float[256], wy = new float[256];
  private int[] seen = new int[256];
  private int stamp;

  public bool Elite(int slot) => Kinds[Kind[slot]].Affixes != EliteAffix.None;

  public void Update(Snapshot s)
  {
    Tick = s.Tick;
    stamp++;
    int start = FodderModel.TailStart(s);
    int top = 0;
    float a = VelocitySmoothing;
    for (int i = start; i < s.UnitCount; i++)
    {
      ref readonly var u = ref s.Units[i];
      int slot = u.Id - SimConst.FodderIdBase;
      Ensure(slot + 1);
      seen[slot] = stamp;
      top = slot + 1;
      var p = u.Position;
      byte mode = (u.Statuses & StatusFlags.Displaced) != 0 ? FodderModel.Forced
        : u.Action == UnitAction.Moving ? FodderModel.Walking : FodderModel.Standing;
      if (!Alive[slot] || (uint)Kind[slot] >= (uint)KindCount || !Kinds[Kind[slot]].Matches(in u))
      {
        if (!Alive[slot]) Count++;
        Alive[slot] = true;
        Gen[slot]++;
        Born[slot] = Tick;
        Kind[slot] = KindOf(in u);
        wx[slot] = wy[slot] = 0f;
        Vx[slot] = Vy[slot] = 0f;
        Births++;
      }
      else
      {
        float dx = p.X - X[slot], dy = p.Y - Y[slot];
        switch (mode)
        {
          case FodderModel.Forced:
            // Knocked back or pulled: a straight line at a fixed speed; the last step is it.
            Vx[slot] = dx;
            Vy[slot] = dy;
            break;
          case FodderModel.Standing:
            Vx[slot] = Vy[slot] = 0f;
            break;
          default:
            if (Mode[slot] != FodderModel.Walking)
            {
              // Started walking (again): the average starts from this step, not from standing.
              wx[slot] = dx;
              wy[slot] = dy;
            }
            else
            {
              wx[slot] += (dx - wx[slot]) * a;
              wy[slot] += (dy - wy[slot]) * a;
            }
            Vx[slot] = wx[slot];
            Vy[slot] = wy[slot];
            break;
        }
      }
      Mode[slot] = mode;
      X[slot] = p.X;
      Y[slot] = p.Y;
      Look[slot] = FodderModel.PackLook(u.Action, u.Statuses);
      Facing[slot] = u.Facing;
      Health[slot] = u.Affixes != EliteAffix.None ? FodderModel.PackHealth(u.Hp, u.Shield, u.MaxHp) : FodderModel.FullHealth;
    }
    for (int slot = 0; slot < SlotCount; slot++)
    {
      if (!Alive[slot] || seen[slot] == stamp) continue;
      Alive[slot] = false;
      Count--;
      Deaths++;
    }
    SlotCount = top;
  }

  private int KindOf(in UnitState u)
  {
    for (int k = KindCount - 1; k >= 0; k--)
      if (Kinds[k].Matches(in u)) return k;
    if (KindCount == FodderModel.MaxKinds)
    {
      // Endless distinct kinds (hp scaling every room, say): start the table over. Fodder keep
      // their fields on the client, so only new kinds need the new table.
      KindCount = 0;
      KindsVersion++;
    }
    if (KindCount == Kinds.Length) Array.Resize(ref Kinds, KindCount * 2);
    Kinds[KindCount] = new FodderKind { DefId = u.DefId, MaxHp = u.MaxHp, Radius = u.Radius, Affixes = u.Affixes, Team = u.Team };
    return KindCount++;
  }

  private void Ensure(int slots)
  {
    if (slots <= Alive.Length) return;
    int n = Math.Max(slots, Alive.Length * 2);
    Array.Resize(ref Alive, n);
    Array.Resize(ref Gen, n);
    Array.Resize(ref Born, n);
    Array.Resize(ref Kind, n);
    Array.Resize(ref Look, n);
    Array.Resize(ref X, n);
    Array.Resize(ref Y, n);
    Array.Resize(ref Vx, n);
    Array.Resize(ref Vy, n);
    Array.Resize(ref Facing, n);
    Array.Resize(ref Mode, n);
    Array.Resize(ref Health, n);
    Array.Resize(ref wx, n);
    Array.Resize(ref wy, n);
    Array.Resize(ref seen, n);
  }
}

/// <summary>
/// Host, one per client: the exact mirror of that client's fodder models, and the writer of its
/// fodder sections. <see cref="Encode"/> writes a section and stages the mirror changes;
/// <see cref="Commit"/> applies them once the message is really sent.
/// </summary>
internal sealed class FodderEncoder
{
  [Flags]
  private enum SectionFlags : byte
  {
    None = 0,
    /// <summary>Forget every fodder and kind first (join, resync).</summary>
    Reset = 1,
    /// <summary>The kind table restarts at 0.</summary>
    KindsRestart = 2,
  }

  /// <summary>Fodder this far from the client's hero (or nearer) count in full; beyond, by (radius / distance)^2.</summary>
  public static float NearRadius = 1200f;
  /// <summary>Errors below this many units are not worth a correction.</summary>
  public static float MinError = 1.5f;
  /// <summary>Lowest weight of far fodder (so a far one that is very wrong still gets its turn).</summary>
  public static float MinWeight = 0.04f;
  /// <summary>A knocked fodder whose model is this many units per tick off is corrected first.</summary>
  public static float ForcedVelocityError = 4f;

  // The client's models (what it was last sent).
  private bool[] known = new bool[256];
  private uint[] gen = new uint[256];
  private ulong[] look = new ulong[256];
  private int[] bx = new int[256], by = new int[256], vx = new int[256], vy = new int[256], bt = new int[256];
  private byte[] mode = new byte[256];
  private uint[] health = new uint[256];
  private int knownSlots;
  private int knownKinds;
  private int kindsVersion;
  private bool reset = true;
  private bool committed;

  // Staged by Encode, applied by Commit.
  private int stagedTick;
  private SectionFlags stagedFlags;
  private int stagedKinds;
  private int[] removed = new int[64];
  private int removedCount;
  private int[] spawned = new int[64];
  private int spawnedCount;
  private int[] looked = new int[64];
  private int lookedCount;
  private int[] healed = new int[64];
  private int healedCount;
  private int[] corrected = new int[64];
  private int[] cbx = new int[64], cby = new int[64], cvx = new int[64], cvy = new int[64];
  private int correctedCount;
  private byte[] bucketOf = new byte[256];
  private readonly int[] histogram = new int[Buckets];
  private const int Buckets = 64;
  /// <summary>Squared priority of bucket 1 (everything below lands there too).</summary>
  private static readonly int LowBits = BitConverter.SingleToInt32Bits(0.01f) >> 22;
  private uint rotation;

  /// <summary>Forget the mirror: the next section starts the client over (join, resync request).</summary>
  public void Reset() => reset = true;

  /// <summary>Whether a section is needed: fodder on either side, or a reset of a client that had some.</summary>
  public bool HasWork(FodderTrack t) => t.SlotCount > 0 || knownSlots > 0 || (reset && committed);

  /// <summary>
  /// Writes the fodder section for <paramref name="tick"/>: kinds, deaths, spawns, look and
  /// health changes in full, then position corrections up to <paramref name="correctionBudget"/> bytes.
  /// </summary>
  public void Encode(ByteWriter w, FodderTrack t, int tick, Vector2 hero, bool hasHero, int correctionBudget)
  {
    bool fresh = reset;
    stagedTick = tick;
    var flags = fresh ? SectionFlags.Reset : SectionFlags.None;
    int fromKind = fresh ? 0 : knownKinds;
    if (!fresh && kindsVersion != t.KindsVersion)
    {
      flags |= SectionFlags.KindsRestart;
      fromKind = 0;
    }
    if (fromKind > t.KindCount) fromKind = 0;
    stagedFlags = flags;
    stagedKinds = t.KindCount;
    w.Byte((byte)flags);
    w.VarUInt((uint)(t.KindCount - fromKind));
    for (int k = fromKind; k < t.KindCount; k++) t.Kinds[k].Write(w);

    // One pass: deaths (and slots holding a different enemy now), spawns, look and health changes.
    int scan = Math.Max(t.SlotCount, fresh ? 0 : knownSlots);
    EnsureScratch(scan);
    removedCount = spawnedCount = lookedCount = healedCount = 0;
    int hostSlots = t.SlotCount, mirrorSlots = fresh ? 0 : knownSlots;
    var alive = t.Alive;
    var tgen = t.Gen;
    var tlook = t.Look;
    var thealth = t.Health;
    for (int s = 0; s < scan; s++)
    {
      bool hostHas = s < hostSlots && alive[s];
      bool clientHas = s < mirrorSlots && known[s];
      if (clientHas)
      {
        if (!hostHas || gen[s] != tgen[s])
        {
          removed[removedCount++] = s;
          clientHas = false;
        }
        else
        {
          if (look[s] != tlook[s]) looked[lookedCount++] = s;
          if (health[s] != thealth[s]) healed[healedCount++] = s;
        }
      }
      if (hostHas && !clientHas) spawned[spawnedCount++] = s;
    }
    w.VarUInt((uint)removedCount);
    int prev = -1;
    for (int i = 0; i < removedCount; i++)
    {
      w.VarUInt((uint)(removed[i] - prev - 1));
      prev = removed[i];
    }

    // Spawns: the whole fodder, exactly where the host has it.
    w.VarUInt((uint)spawnedCount);
    prev = -1;
    for (int i = 0; i < spawnedCount; i++)
    {
      int s = spawned[i];
      w.VarUInt((uint)(s - prev - 1));
      prev = s;
      w.VarUInt((uint)t.Kind[s]);
      w.Short(Quant.PosToShort(t.X[s]));
      w.Short(Quant.PosToShort(t.Y[s]));
      FodderModel.WriteVelocity(w, FodderModel.WireVelocity(t.Vx[s]), FodderModel.WireVelocity(t.Vy[s]));
      w.Byte(Quant.AngleToByte(t.Facing[s]));
      FodderModel.WriteLook(w, t.Look[s]);
      if (t.Elite(s)) w.VarUInt(t.Health[s]);
    }

    // Look changes (action, statuses) of fodder the client already has.
    w.VarUInt((uint)lookedCount);
    prev = -1;
    for (int i = 0; i < lookedCount; i++)
    {
      int s = looked[i];
      w.VarUInt((uint)(s - prev - 1));
      prev = s;
      FodderModel.WriteLook(w, t.Look[s]);
    }

    // Health changes of elites the client already has (ordinary fodder always read full).
    w.VarUInt((uint)healedCount);
    prev = -1;
    for (int i = 0; i < healedCount; i++)
    {
      int s = healed[i];
      w.VarUInt((uint)(s - prev - 1));
      prev = s;
      w.VarUInt(t.Health[s]);
    }

    WriteCorrections(w, t, tick, hero, hasHero, correctionBudget, fresh);
  }

  /// <summary>
  /// Corrections: priority = how far the client's model is off now, times the closeness weight;
  /// fodder that started or stopped walking or were knocked away since their model was set come
  /// first. A histogram of priorities finds the cut that fits the budget in two linear passes;
  /// records go out in slot order (small gaps, one byte each).
  /// </summary>
  private void WriteCorrections(ByteWriter w, FodderTrack t, int tick, Vector2 hero, bool hasHero, int budget, bool fresh)
  {
    correctedCount = 0;
    Array.Clear(histogram);
    int candidates = 0;
    float near2 = NearRadius * NearRadius;
    float minError2 = MinError * MinError;
    float minWeight2 = MinWeight * MinWeight;
    const float Inv = 1f / FodderModel.Scale;
    int top = fresh ? 0 : Math.Min(t.SlotCount, knownSlots);
    var alive = t.Alive;
    var tgen = t.Gen;
    var tx = t.X;
    var ty = t.Y;
    var tmode = t.Mode;
    float heroX = hero.X, heroY = hero.Y;
    for (int s = 0; s < top; s++)
    {
      bucketOf[s] = 0;
      if (!alive[s] || !known[s] || gen[s] != tgen[s]) continue;
      int k = FodderModel.Steps(tick, bt[s]);
      float hx = tx[s], hy = ty[s];
      float ex = hx - (bx[s] + vx[s] * k) * Inv, ey = hy - (by[s] + vy[s] * k) * Inv;
      float e2 = ex * ex + ey * ey;
      int b;
      float fvx = 0f, fvy = 0f;
      if (tmode[s] == FodderModel.Forced)
      {
        fvx = t.Vx[s] - vx[s] * Inv;
        fvy = t.Vy[s] - vy[s] * Inv;
      }
      if (tmode[s] != mode[s] || fvx * fvx + fvy * fvy > ForcedVelocityError * ForcedVelocityError)
      {
        // Started or stopped walking, knocked away, or a knockback picked up speed: the model's
        // velocity is wrong from here on.
        b = Buckets - 1;
      }
      else
      {
        if (e2 < minError2) continue;
        if (hasHero)
        {
          float dx = hx - heroX, dy = hy - heroY;
          float d2 = dx * dx + dy * dy;
          if (d2 > near2)
          {
            float w2 = near2 / d2;
            e2 *= MathF.Max(minWeight2, w2 * w2);
          }
        }
        // Log buckets of the squared priority: a quarter octave of the priority each.
        b = (BitConverter.SingleToInt32Bits(e2) >> 22) - LowBits + 1;
        b = b < 1 ? 1 : b > Buckets - 2 ? Buckets - 2 : b;
      }
      bucketOf[s] = (byte)b;
      histogram[b]++;
      candidates++;
    }

    // Cut: whole buckets from the top while they fit (about 5 bytes a record), then part of one.
    const int RecordBytes = 5;
    int room = Math.Max(0, budget / RecordBytes);
    int cut = 1, selected = candidates;
    for (int b = Buckets - 1; b >= 1; b--)
    {
      if (histogram[b] <= room)
      {
        room -= histogram[b];
        continue;
      }
      // Part of this bucket, from a rotating start so no slot range is always last.
      int skip = histogram[b] - room;
      rotation = rotation * 1664525u + 1013904223u;
      int at = top > 0 ? (int)(rotation % (uint)top) : 0;
      for (int i = 0; i < top && skip > 0; i++)
      {
        int s = at + i;
        if (s >= top) s -= top;
        if (bucketOf[s] != b) continue;
        bucketOf[s] = 0;
        skip--;
      }
      cut = b;
      selected = candidates - SumBelow(b) - (histogram[b] - room);
      break;
    }

    EnsureCorrections(selected);
    w.VarUInt((uint)selected);
    int prev = -1;
    for (int s = 0; s < top; s++)
    {
      if (bucketOf[s] < cut) continue;
      int k = FodderModel.Steps(tick, bt[s]);
      int px = bx[s] + vx[s] * k, py = by[s] + vy[s] * k;
      // Relative in half units to the model's position when close, else absolute (quarter units).
      int halfX = (px + 4) >> 3, halfY = (py + 4) >> 3;
      int dx = (int)MathF.Round(tx[s] * 2f) - halfX, dy = (int)MathF.Round(ty[s] * 2f) - halfY;
      bool abs = dx < -128 || dx > 127 || dy < -128 || dy > 127;
      w.VarUInt((uint)((s - prev - 1) << 1 | (abs ? 1 : 0)));
      prev = s;
      int nbx, nby;
      if (abs)
      {
        short qx = Quant.PosToShort(tx[s]), qy = Quant.PosToShort(ty[s]);
        w.Short(qx);
        w.Short(qy);
        nbx = qx * 4;
        nby = qy * 4;
      }
      else
      {
        w.Byte((byte)(sbyte)dx);
        w.Byte((byte)(sbyte)dy);
        nbx = (halfX + dx) * 8;
        nby = (halfY + dy) * 8;
      }
      int wvx = FodderModel.WireVelocity(t.Vx[s]), wvy = FodderModel.WireVelocity(t.Vy[s]);
      FodderModel.WriteVelocity(w, wvx, wvy);
      corrected[correctedCount] = s;
      cbx[correctedCount] = nbx;
      cby[correctedCount] = nby;
      cvx[correctedCount] = wvx * 2;
      cvy[correctedCount] = wvy * 2;
      correctedCount++;
    }
    System.Diagnostics.Debug.Assert(correctedCount == selected, "fodder corrections written as counted");
  }

  private int SumBelow(int bucket)
  {
    int n = 0;
    for (int b = 1; b < bucket; b++) n += histogram[b];
    return n;
  }

  /// <summary>The section went out: the client now has what it says.</summary>
  public void Commit(FodderTrack t)
  {
    int tick = stagedTick;
    committed = true;
    if ((stagedFlags & SectionFlags.Reset) != 0)
    {
      Array.Clear(known, 0, knownSlots);
      knownSlots = 0;
      reset = false;
    }
    knownKinds = stagedKinds;
    kindsVersion = t.KindsVersion;
    for (int i = 0; i < removedCount; i++) known[removed[i]] = false;
    for (int i = 0; i < spawnedCount; i++)
    {
      int s = spawned[i];
      EnsureMirror(s + 1);
      known[s] = true;
      gen[s] = t.Gen[s];
      look[s] = t.Look[s];
      health[s] = t.Health[s];
      mode[s] = t.Mode[s];
      bx[s] = Quant.PosToShort(t.X[s]) * 4;
      by[s] = Quant.PosToShort(t.Y[s]) * 4;
      vx[s] = FodderModel.WireVelocity(t.Vx[s]) * 2;
      vy[s] = FodderModel.WireVelocity(t.Vy[s]) * 2;
      bt[s] = tick;
      if (s >= knownSlots) knownSlots = s + 1;
    }
    for (int i = 0; i < lookedCount; i++) look[looked[i]] = t.Look[looked[i]];
    for (int i = 0; i < healedCount; i++) health[healed[i]] = t.Health[healed[i]];
    for (int i = 0; i < correctedCount; i++)
    {
      int s = corrected[i];
      bx[s] = cbx[i];
      by[s] = cby[i];
      vx[s] = cvx[i];
      vy[s] = cvy[i];
      bt[s] = tick;
      mode[s] = t.Mode[s];
    }
    while (knownSlots > 0 && !known[knownSlots - 1]) knownSlots--;
  }

  private void EnsureScratch(int slots)
  {
    if (removed.Length < slots) removed = new int[Math.Max(slots, removed.Length * 2)];
    if (spawned.Length < slots) spawned = new int[Math.Max(slots, spawned.Length * 2)];
    if (looked.Length < slots) looked = new int[Math.Max(slots, looked.Length * 2)];
    if (healed.Length < slots) healed = new int[Math.Max(slots, healed.Length * 2)];
    if (bucketOf.Length < slots) bucketOf = new byte[Math.Max(slots, bucketOf.Length * 2)];
    EnsureMirror(slots);
  }

  private void EnsureCorrections(int n)
  {
    if (corrected.Length >= n) return;
    int size = Math.Max(n, corrected.Length * 2);
    corrected = new int[size];
    cbx = new int[size];
    cby = new int[size];
    cvx = new int[size];
    cvy = new int[size];
  }

  private void EnsureMirror(int slots)
  {
    if (known.Length >= slots) return;
    int n = Math.Max(slots, known.Length * 2);
    Array.Resize(ref known, n);
    Array.Resize(ref gen, n);
    Array.Resize(ref look, n);
    Array.Resize(ref health, n);
    Array.Resize(ref mode, n);
    Array.Resize(ref bx, n);
    Array.Resize(ref by, n);
    Array.Resize(ref vx, n);
    Array.Resize(ref vy, n);
    Array.Resize(ref bt, n);
  }
}

/// <summary>
/// Client: every fodder's model, fed by the host's fodder sections, and written into each
/// snapshot as the fodder tail (ids ascending, as the host orders them). A correction moves the
/// model at once; what is shown eases over to it (<see cref="Smoothing"/> per tick, but never
/// faster than <see cref="EaseSpeed"/>), so a body never jumps unless the correction is a
/// teleport (<see cref="SnapDistance"/>).
/// </summary>
internal sealed class FodderReplica
{
  private bool[] alive = new bool[256];
  private int[] def = new int[256];
  private float[] maxHp = new float[256], radius = new float[256];
  private EliteAffix[] affixes = new EliteAffix[256];
  private Team[] team = new Team[256];
  private ulong[] look = new ulong[256];
  private uint[] health = new uint[256];
  private int[] bx = new int[256], by = new int[256], vx = new int[256], vy = new int[256], bt = new int[256];
  private float[] facing = new float[256];
  // What is left to ease in: the offset (and its length) shown at tick ot.
  private float[] ox = new float[256], oy = new float[256], om = new float[256];
  private int[] ot = new int[256];
  private int[] born = new int[256];
  private int[] snapAt = new int[256];
  private int slots;
  /// <summary>Tick of the last section read (its snapshot is the last one built), -1 if none.</summary>
  private int lastTick = -1;
  private FodderKind[] kinds = new FodderKind[16];
  private int kindCount;
  private readonly float[] decay = new float[DecayTicks];
  private float decayFor = -1f;
  private const int DecayTicks = 32;

  public int Count { get; private set; }
  public int Slots => slots;
  /// <summary>Share of a correction's jump still shown one tick later (0: as fast as <see cref="EaseSpeed"/> allows).</summary>
  public float Smoothing = 0.5f;
  /// <summary>Most a correction moves a body on screen per tick, on top of its own movement.</summary>
  public float EaseSpeed = 12f;
  /// <summary>Jumps longer than this are teleports, shown at once.</summary>
  public float SnapDistance = 400f;
  public long Corrections, Spawns, Removals, Snaps;

  /// <summary>Tick of the state that spawned the slot's current fodder, -1 if empty (tests: a reused id must be a new enemy).</summary>
  public int BornTick(int slot) => (uint)slot < (uint)slots && alive[slot] ? born[slot] : -1;

  /// <summary>Tick of the slot's last correction shown at once (longer than <see cref="SnapDistance"/>), for tests.</summary>
  internal int SnapTick(int slot) => (uint)slot < (uint)slots ? snapAt[slot] : -1;

  public void Clear()
  {
    Array.Clear(alive, 0, slots);
    slots = 0;
    Count = 0;
    kindCount = 0;
    lastTick = -1;
  }

  /// <summary>Applies one fodder section (the state of <paramref name="tick"/>); false if malformed.</summary>
  public bool Read(ref ByteReader r, int tick)
  {
    byte flags = r.Byte();
    if ((flags & 1) != 0) Clear();
    if ((flags & 2) != 0) kindCount = 0;
    int newKinds = r.Count(FodderModel.MaxKinds);
    if (!r.Ok || kindCount + newKinds > FodderModel.MaxKinds) return false;
    if (kinds.Length < kindCount + newKinds) Array.Resize(ref kinds, Math.Max(kindCount + newKinds, kinds.Length * 2));
    for (int i = 0; i < newKinds; i++) kinds[kindCount++] = FodderKind.Read(ref r);
    if (!r.Ok) return false;

    int count = r.Count(FodderModel.MaxSlots);
    int s = -1;
    for (int i = 0; i < count; i++)
    {
      s += (int)r.VarUInt() + 1;
      if (!r.Ok || (uint)s >= (uint)slots) return false;
      if (alive[s])
      {
        alive[s] = false;
        Count--;
      }
      Removals++;
    }
    while (slots > 0 && !alive[slots - 1]) slots--;

    count = r.Count(FodderModel.MaxSlots);
    s = -1;
    for (int i = 0; i < count; i++)
    {
      s += (int)r.VarUInt() + 1;
      int kind = (int)r.VarUInt();
      short x = r.Short(), y = r.Short();
      FodderModel.ReadVelocity(ref r, out int wvx, out int wvy);
      byte face = r.Byte();
      ulong lk = FodderModel.ReadLook(ref r);
      if (!r.Ok || (uint)s >= FodderModel.MaxSlots || (uint)kind >= (uint)kindCount) return false;
      ref readonly var k = ref kinds[kind];
      uint hp = k.Affixes != EliteAffix.None ? r.VarUInt() : FodderModel.FullHealth;
      if (!r.Ok) return false;
      Ensure(s + 1);
      if (!alive[s]) Count++;
      alive[s] = true;
      def[s] = k.DefId;
      maxHp[s] = k.MaxHp;
      radius[s] = k.Radius;
      affixes[s] = k.Affixes;
      team[s] = k.Team;
      look[s] = lk;
      health[s] = hp;
      bx[s] = x * 4;
      by[s] = y * 4;
      vx[s] = wvx * 2;
      vy[s] = wvy * 2;
      bt[s] = tick;
      facing[s] = Quant.ByteToAngle(face);
      ox[s] = oy[s] = om[s] = 0f;
      born[s] = tick;
      snapAt[s] = -1;
      if (s >= slots) slots = s + 1;
      Spawns++;
    }

    count = r.Count(FodderModel.MaxSlots);
    s = -1;
    for (int i = 0; i < count; i++)
    {
      s += (int)r.VarUInt() + 1;
      ulong lk = FodderModel.ReadLook(ref r);
      if (!r.Ok || (uint)s >= (uint)slots || !alive[s]) return false;
      look[s] = lk;
    }

    count = r.Count(FodderModel.MaxSlots);
    s = -1;
    for (int i = 0; i < count; i++)
    {
      s += (int)r.VarUInt() + 1;
      uint hp = r.VarUInt();
      if (!r.Ok || (uint)s >= (uint)slots || !alive[s] || affixes[s] == EliteAffix.None) return false;
      health[s] = hp;
    }

    count = r.Count(FodderModel.MaxSlots);
    s = -1;
    PrepareDecay();
    float snap2 = SnapDistance * SnapDistance;
    const float Inv = 1f / FodderModel.Scale;
    int t0 = lastTick >= 0 && lastTick < tick ? lastTick : tick;
    int since = Math.Min(tick - t0, FodderModel.MaxExtrapolationTicks);
    for (int i = 0; i < count; i++)
    {
      uint head = r.VarUInt();
      s += (int)(head >> 1) + 1;
      if (!r.Ok || (uint)s >= (uint)slots || !alive[s]) return false;
      int k = FodderModel.Steps(tick, bt[s]);
      int px = bx[s] + vx[s] * k, py = by[s] + vy[s] * k;
      int nbx, nby;
      if ((head & 1) != 0)
      {
        nbx = r.Short() * 4;
        nby = r.Short() * 4;
      }
      else
      {
        int dx = (sbyte)r.Byte(), dy = (sbyte)r.Byte();
        nbx = (((px + 4) >> 3) + dx) * 8;
        nby = (((py + 4) >> 3) + dy) * 8;
      }
      FodderModel.ReadVelocity(ref r, out int wvx, out int wvy);
      if (!r.Ok) return false;
      int nvx = wvx * 2, nvy = wvy * 2;
      // Where the old model has it now stays shown; the difference eases out.
      float f = Fade(om[s], tick - ot[s]);
      float sx = (px - nbx) * Inv + ox[s] * f, sy = (py - nby) * Inv + oy[s] * f;
      float m2 = sx * sx + sy * sy;
      if (since > 0 && m2 > 0f)
      {
        // Or: since the last snapshot it went on at its new velocity (it was knocked away, or
        // started walking, in between). Whichever needs less easing; nothing was shown between.
        int k0 = FodderModel.Steps(t0, bt[s]);
        float f0 = Fade(om[s], t0 - ot[s]);
        float ax = (bx[s] + vx[s] * k0 + nvx * since - nbx) * Inv + ox[s] * f0;
        float ay = (by[s] + vy[s] * k0 + nvy * since - nby) * Inv + oy[s] * f0;
        float a2 = ax * ax + ay * ay;
        if (a2 < m2)
        {
          sx = ax;
          sy = ay;
          m2 = a2;
        }
      }
      if (m2 > snap2)
      {
        sx = sy = m2 = 0f;
        snapAt[s] = tick;
        Snaps++;
      }
      ox[s] = sx;
      oy[s] = sy;
      om[s] = MathF.Sqrt(m2);
      ot[s] = tick;
      bx[s] = nbx;
      by[s] = nby;
      vx[s] = nvx;
      vy[s] = nvy;
      bt[s] = tick;
      if (FodderModel.IsMoving(nvx, nvy)) facing[s] = MathF.Atan2(nvy, nvx);
      Corrections++;
    }
    if (r.Ok) lastTick = tick;
    return r.Ok;
  }

  /// <summary>Appends every fodder as of <paramref name="tick"/> to <paramref name="snap"/> (slot order: ids ascending).</summary>
  public void AppendTo(Snapshot snap, int tick)
  {
    // Room to grow: the timeline's snapshots then reach their size after a growth or two each.
    int need = snap.UnitCount + Count;
    if (snap.Units.Length < need) snap.EnsureUnitCapacity(need + need / 4 + 16);
    PrepareDecay();
    const float Inv = 1f / FodderModel.Scale;
    var units = snap.Units;
    int n = snap.UnitCount;
    for (int s = 0; s < slots; s++)
    {
      if (!alive[s]) continue;
      int k = FodderModel.Steps(tick, bt[s]);
      float f = om[s] > 0f ? Fade(om[s], tick - ot[s]) : 0f;
      ref var u = ref units[n++];
      u.Id = SimConst.FodderIdBase + s;
      u.DefId = def[s];
      u.Kind = UnitKind.Enemy;
      u.Team = team[s];
      u.Rank = UnitRank.Fodder;
      u.Position = new Vector2((bx[s] + vx[s] * k) * Inv + ox[s] * f, (by[s] + vy[s] * k) * Inv + oy[s] * f);
      u.Facing = facing[s];
      float max = maxHp[s];
      u.MaxHp = max;
      if (affixes[s] == EliteAffix.None)
      {
        u.Hp = max;
        u.Shield = 0f;
      }
      else
      {
        u.Hp = FodderModel.HealthHp(health[s], max);
        u.Shield = FodderModel.HealthShield(health[s], max);
      }
      u.Radius = radius[s];
      u.Statuses = FodderModel.LookStatuses(look[s]);
      u.Action = FodderModel.LookAction(look[s], k < FodderModel.MaxExtrapolationTicks && FodderModel.IsMoving(vx[s], vy[s]));
      u.ActionAbilityId = -1;
      u.ActionProgress = 0f;
      u.Affixes = affixes[s];
      u.OwnerPlayer = -1;
    }
    snap.UnitCount = n;
  }

  /// <summary>
  /// Share of an offset of length <paramref name="length"/> still shown <paramref name="ticks"/>
  /// later. Each tick takes away <see cref="Smoothing"/>'s complement of what is left, but no
  /// more than <see cref="EaseSpeed"/> units: long offsets first shrink at that speed, then fade.
  /// </summary>
  private float Fade(float length, int ticks)
  {
    if (ticks <= 0) return 1f;
    if (length <= 0f) return 0f;
    float keep = Math.Clamp(Smoothing, 0f, 0.95f);
    float cap = MathF.Max(0.5f, EaseSpeed);
    // While the length is above this, a tick's share is more than the cap: the cap applies.
    float linearAbove = cap / (1f - keep);
    if (length > linearAbove)
    {
      int linear = (int)MathF.Ceiling((length - linearAbove) / cap);
      if (ticks <= linear) return (length - ticks * cap) / length;
      return (length - linear * cap) / length * Geometric(ticks - linear);
    }
    return Geometric(ticks);
  }

  private float Geometric(int ticks) => (uint)ticks < DecayTicks ? decay[ticks] : 0f;

  private void PrepareDecay()
  {
    if (decayFor == Smoothing) return;
    decayFor = Smoothing;
    float f = 1f;
    for (int i = 0; i < DecayTicks; i++)
    {
      decay[i] = f;
      f *= Math.Clamp(Smoothing, 0f, 0.95f);
    }
  }

  private void Ensure(int n)
  {
    if (alive.Length >= n) return;
    int size = Math.Max(n, alive.Length * 2);
    Array.Resize(ref alive, size);
    Array.Resize(ref def, size);
    Array.Resize(ref maxHp, size);
    Array.Resize(ref radius, size);
    Array.Resize(ref affixes, size);
    Array.Resize(ref team, size);
    Array.Resize(ref look, size);
    Array.Resize(ref health, size);
    Array.Resize(ref bx, size);
    Array.Resize(ref by, size);
    Array.Resize(ref vx, size);
    Array.Resize(ref vy, size);
    Array.Resize(ref bt, size);
    Array.Resize(ref facing, size);
    Array.Resize(ref ox, size);
    Array.Resize(ref oy, size);
    Array.Resize(ref om, size);
    Array.Resize(ref ot, size);
    Array.Resize(ref born, size);
    Array.Resize(ref snapAt, size);
  }
}
