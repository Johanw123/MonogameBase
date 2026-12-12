using System;
using System.Numerics;

namespace LabGame.Sim;

public enum CommandType : byte
{
  None,
  /// <summary>Lobby: A = hero def id.</summary>
  SelectHero,
  /// <summary>Lobby: A = 1 ready, 0 not ready.</summary>
  SetReady,
  /// <summary>Slot = ability slot 0-5, Point = aim point, A = target unit id (0 = pick nearest to the aim point).</summary>
  CastAbility,
  /// <summary>A = offer id, Index = option index (-1 = skip the offer).</summary>
  ChooseReward,
  /// <summary>A = gem uid, Slot = ability slot, Index = socket index. Replaces (unsockets) whatever was there.</summary>
  SocketGem,
  /// <summary>Slot = ability slot, Index = socket index.</summary>
  UnsocketGem,
  /// <summary>A, B = two gem uids of the same gem and level; they become one gem of the next level.</summary>
  CombineGems,
  /// <summary>Index = shop item index.</summary>
  BuyShopItem,
  RerollShop,
}

/// <summary>
/// A discrete player action. Sent reliably and in order; the host validates and silently
/// ignores anything invalid. Plain value type with a compact binary form.
/// </summary>
public struct PlayerCommand : IEquatable<PlayerCommand>
{
  public CommandType Type;
  public int Slot;
  public int Index;
  public int A;
  public int B;
  public Vector2 Point;

  public static PlayerCommand SelectHero(int heroId) => new() { Type = CommandType.SelectHero, A = heroId };
  public static PlayerCommand SetReady(bool ready) => new() { Type = CommandType.SetReady, A = ready ? 1 : 0 };
  public static PlayerCommand CastAbility(int slot, Vector2 aimPoint, int targetUnitId = 0) =>
    new() { Type = CommandType.CastAbility, Slot = slot, Point = aimPoint, A = targetUnitId };
  public static PlayerCommand ChooseReward(int offerId, int optionIndex) =>
    new() { Type = CommandType.ChooseReward, A = offerId, Index = optionIndex };
  public static PlayerCommand SocketGem(int gemUid, int slot, int socketIndex) =>
    new() { Type = CommandType.SocketGem, A = gemUid, Slot = slot, Index = socketIndex };
  public static PlayerCommand UnsocketGem(int slot, int socketIndex) =>
    new() { Type = CommandType.UnsocketGem, Slot = slot, Index = socketIndex };
  public static PlayerCommand CombineGems(int gemUidA, int gemUidB) =>
    new() { Type = CommandType.CombineGems, A = gemUidA, B = gemUidB };
  public static PlayerCommand BuyShopItem(int itemIndex) => new() { Type = CommandType.BuyShopItem, Index = itemIndex };
  public static PlayerCommand RerollShop() => new() { Type = CommandType.RerollShop };

  public readonly void Write(ByteWriter w)
  {
    w.Byte((byte)Type);
    switch (Type)
    {
      case CommandType.SelectHero:
      case CommandType.SetReady:
        w.VarInt(A);
        break;
      case CommandType.CastAbility:
        w.Byte((byte)Slot);
        w.Pos(MathX.IsFinite(Point) ? Point : Vector2.Zero);
        w.VarInt(A);
        break;
      case CommandType.ChooseReward:
        w.VarInt(A);
        w.VarInt(Index);
        break;
      case CommandType.SocketGem:
        w.VarInt(A);
        w.Byte((byte)Slot);
        w.Byte((byte)Index);
        break;
      case CommandType.UnsocketGem:
        w.Byte((byte)Slot);
        w.Byte((byte)Index);
        break;
      case CommandType.CombineGems:
        w.VarInt(A);
        w.VarInt(B);
        break;
      case CommandType.BuyShopItem:
        w.VarInt(Index);
        break;
    }
  }

  /// <summary>Reads one command; false (and <c>default</c>) for malformed bytes.</summary>
  public static bool TryRead(ref ByteReader r, out PlayerCommand cmd)
  {
    cmd = default;
    var type = (CommandType)r.Byte();
    cmd.Type = type;
    switch (type)
    {
      case CommandType.SelectHero:
      case CommandType.SetReady:
        cmd.A = r.VarInt();
        break;
      case CommandType.CastAbility:
        cmd.Slot = r.Byte();
        cmd.Point = r.Pos();
        cmd.A = r.VarInt();
        break;
      case CommandType.ChooseReward:
        cmd.A = r.VarInt();
        cmd.Index = r.VarInt();
        break;
      case CommandType.SocketGem:
        cmd.A = r.VarInt();
        cmd.Slot = r.Byte();
        cmd.Index = r.Byte();
        break;
      case CommandType.UnsocketGem:
        cmd.Slot = r.Byte();
        cmd.Index = r.Byte();
        break;
      case CommandType.CombineGems:
        cmd.A = r.VarInt();
        cmd.B = r.VarInt();
        break;
      case CommandType.BuyShopItem:
        cmd.Index = r.VarInt();
        break;
      case CommandType.RerollShop:
        break;
      default:
        cmd = default;
        return false;
    }
    if (!r.Ok)
    {
      cmd = default;
      return false;
    }
    return true;
  }

  public readonly bool Equals(PlayerCommand o) =>
    Type == o.Type && Slot == o.Slot && Index == o.Index && A == o.A && B == o.B && Point == o.Point;
  public override readonly bool Equals(object? obj) => obj is PlayerCommand o && Equals(o);
  public override readonly int GetHashCode() => HashCode.Combine(Type, Slot, Index, A, B, Point);
  public static bool operator ==(PlayerCommand a, PlayerCommand b) => a.Equals(b);
  public static bool operator !=(PlayerCommand a, PlayerCommand b) => !a.Equals(b);
  public override readonly string ToString() => $"{Type}(slot {Slot}, index {Index}, a {A}, b {B}, {Point})";
}
