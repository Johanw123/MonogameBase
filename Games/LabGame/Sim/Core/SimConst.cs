namespace LabGame.Sim;

public static class SimConst
{
  public const int TicksPerSecond = 30;
  public const float TickSeconds = 1f / TicksPerSecond;
  public const int MaxPlayers = 4;
  public const int AbilitySlots = 6;
  public const int UltimateSlot = 5;
  public const int MaxSockets = 3;
  public const int MaxGemLevel = 3;
  public const int Acts = 3;
  public const int CombatRoomsPerAct = 4;
  public const int StartingLives = 2;
  public const float RespawnSeconds = 6f;
  public const float RespawnInvulnerableSeconds = 2f;
  public const float StandUpHpFraction = 0.35f;
  public const float RoomClearHealFraction = 0.15f;
  public const float DoorLockInSeconds = 1.5f;
  public const float DoorRadius = 110f;
  /// <summary>How far from the aim point a unit-targeted cast looks for a unit when no id is given.</summary>
  public const float UnitTargetTolerance = 220f;
  /// <summary>Extra trash hp per player beyond the first, as a fraction of base enemy hp (see EnemyScaling for the other ranks and counts).</summary>
  public const float HpPerExtraPlayer = 0.35f;

  // ---- Hordes (rank Fodder) ----

  /// <summary>
  /// Fodder unit ids are <c>FodderIdBase + slot</c>. Slots are dense, taken lowest first and
  /// reused only after <see cref="FodderIdQuarantineTicks"/>; other units count up from 1 and
  /// never reach this range.
  /// </summary>
  public const int FodderIdBase = 1 << 20;
  /// <summary>Ticks a freed fodder slot waits before its id is reused (death effects finish, old baselines expire).</summary>
  public const int FodderIdQuarantineTicks = 60;
  /// <summary>Fodder radius bounds (the crowd grid and the contact bound rely on them).</summary>
  public const float MinFodderRadius = 14f;
  public const float MaxFodderRadius = 32f;
}
