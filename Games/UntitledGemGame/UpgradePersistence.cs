using System;
using System.Collections.Generic;
using System.Linq;
using UntitledGemGame.Screens;

namespace UntitledGemGame
{
  public partial class UpgradeManager
  {
    private void ApplyUpgradeEffect(UpgradeData upgradeData, UpgradeDataLevel currentLevelInfo)
    {
      if (upgradeData.UpgradeDefinition.Type == "float")
      {
        UG.Increment(upgradeData.UpgradeDefinition.ShortName, currentLevelInfo.m_upgradeAmountFloat);
        UGA.Increment(upgradeData.UpgradeDefinition.ShortName, currentLevelInfo.m_upgradeAmountFloat);
        UGM.Increment(upgradeData.UpgradeDefinition.ShortName, currentLevelInfo.m_upgradeAmountFloat);
      }
      else if (upgradeData.UpgradeDefinition.Type == "int")
      {
        UG.Increment(upgradeData.UpgradeDefinition.ShortName, currentLevelInfo.m_upgradeAmountInt);
        UGA.Increment(upgradeData.UpgradeDefinition.ShortName, currentLevelInfo.m_upgradeAmountInt);
        UGM.Increment(upgradeData.UpgradeDefinition.ShortName, currentLevelInfo.m_upgradeAmountInt);
      }
      else if (upgradeData.UpgradeDefinition.Type == "bool")
      {
        UG.Set(upgradeData.UpgradeDefinition.ShortName, currentLevelInfo.m_upgradesToBool);
        UGA.Set(upgradeData.UpgradeDefinition.ShortName, currentLevelInfo.m_upgradesToBool);
        UGM.Set(upgradeData.UpgradeDefinition.ShortName, currentLevelInfo.m_upgradesToBool);
        if (currentLevelInfo.m_upgradesToBool)
        {
          switch (upgradeData.UpgradeDefinition.ShortName)
          {
            case "HB": UG.HomeBaseCollector = true; break;
            case "SYU": Modules.StartSalvage(Random.Shared); break;
            case "HU": UG.HarvesterCount++; break;
            case "AHU": UG.AdvancedHarvesterCount++; break;
            case "PHU": UG.PerimeterHarvesterCount++; break;
            case "EHU": UG.ExpertHarvesterCount++; break;
            case "UHU": UG.UltimateHarvesterCount++; break;
          }
        }
      }

    }

    // Free run upgrades remain earned if the talent is later unlearned.
    public void CompleteObsoleteFuelUpgrades()
    {
      if (!UGM.InfiniteFleetFuel) return;
      bool changed = false;
      foreach (var button in CurrentUpgrades.UpgradeButtons.Values)
      {
        if (button.Data.UpgradeDefinition.ShortName is not ("FMF" or "FR" or "RH" or "AR")) continue;
        while (button.CurrentLevel < button.Data.NumLevels)
        {
          ApplyUpgradeEffect(button.Data, button.Data.LevelInfo[button.CurrentLevel++]);
          changed = true;
        }
      }
      if (changed) RefreshRestoredTree(CurrentUpgrades.UpgradeButtons, CurrentUpgrades.UpgradeJoints);
    }

    public void CaptureProgress(GameSave save)
    {
      save.HarvesterUnlockAchievements = new(harvesterUnlockAchievements);
      save.Upgrades = CaptureLevels(CurrentUpgrades.UpgradeButtons);
      save.Abilities = CaptureLevels(CurrentUpgrades.UpgradeButtonsAbilities);
      save.Meta = CaptureLevels(CurrentUpgrades.UpgradeButtonsMeta);
      save.Weapons = m_gameState.Weapons.Clone();
    }

    private static Dictionary<string, int> CaptureLevels(Dictionary<string, UpgradeButton> buttons)
      => buttons.Where(pair => pair.Value.CurrentLevel > 0)
        .ToDictionary(pair => pair.Key, pair => pair.Value.CurrentLevel);

    public bool IsWeaponBlueprintUnlocked(MainShipWeapon weapon)
    {
      if (weapon == MainShipWeapon.Cannon) return true;
      if (!Weaponry.IsAvailable(weapon)) return false;
      string root = Weaponry.ForWeapon(weapon).Root;
      return CurrentUpgrades.UpgradeButtons.TryGetValue(root, out var button) && button.CurrentLevel > 0;
    }

    public void SyncWeaponrySlots()
    {
      m_gameState.Weapons.SyncWithUnlockedBlueprints(IsWeaponBlueprintUnlocked);
      UG.MiningLaser = IsWeaponBlueprintUnlocked(MainShipWeapon.Laser) && m_gameState.Weapons.IsFitted(MainShipWeapon.Laser);
      UG.ArcHarpoon = IsWeaponBlueprintUnlocked(MainShipWeapon.Harpoon) && m_gameState.Weapons.IsFitted(MainShipWeapon.Harpoon);
      UG.RocketPods = IsWeaponBlueprintUnlocked(MainShipWeapon.Rockets) && m_gameState.Weapons.IsFitted(MainShipWeapon.Rockets);
      UG.Railgun = IsWeaponBlueprintUnlocked(MainShipWeapon.Railgun) && m_gameState.Weapons.IsFitted(MainShipWeapon.Railgun);
      UG.FlakBattery = IsWeaponBlueprintUnlocked(MainShipWeapon.Flak) && m_gameState.Weapons.IsFitted(MainShipWeapon.Flak);
    }

    // Called after all three trees have initialized their base values.
    // Apply only upgrade effects: loading must not spend currency, refund points, or trigger prestige.
    public void RestoreProgress(GameSave save)
    {
      harvesterUnlockAchievements = new(save.HarvesterUnlockAchievements);
      m_gameState.Weapons = (save.Weapons ?? new WeaponryLoadout()).Clone();
      RestoreTree(CurrentUpgrades.UpgradeButtons, CurrentUpgrades.UpgradeJoints, save.Upgrades);
      RestoreTree(CurrentUpgrades.UpgradeButtonsAbilities, CurrentUpgrades.UpgradeJointsAbilities, save.Abilities);
      RestoreTree(CurrentUpgrades.UpgradeButtonsMeta, CurrentUpgrades.UpgradeJointsMeta, save.Meta);
      CompleteObsoleteFuelUpgrades();
      SyncWeaponrySlots();
      foreach (var button in CurrentUpgrades.UpgradeButtons.Values
        .Concat(CurrentUpgrades.UpgradeButtonsAbilities.Values).Concat(CurrentUpgrades.UpgradeButtonsMeta.Values))
      {
        ulong balance = button.Data.UpgradeDefinition.Currency switch
        {
          "red" => save.RedGems,
          "blue" => save.BlueGems,
          "purple" => save.PurpleGems,
          CoreShards.Currency => save.CoreShards,
          _ => 0
        };
        button.CanAfford = !button.IsMaxLevel && !IsExpandSpaceLocked(button)
          && balance >= button.GetNextLevelCost();
      }
      ApplyExpandSpace();
    }

    // Rebuild only affected stats, preserving live slider changes in other systems.
    public void SetDebugLevels(Dictionary<string, UpgradeButton> buttons,
      Dictionary<string, UpgradeJoint> joints, Dictionary<string, int> levels)
    {
      var affected = new HashSet<string>();
      foreach (var (id, level) in levels)
      {
        if (!buttons.TryGetValue(id, out var button)) continue;
        affected.Add(button.Data.UpgradeDefinition.ShortName);
        button.CurrentLevel = Math.Clamp(level, 0, Math.Min(button.Data.NumLevels, button.Data.LevelInfo.Count));
      }
      var all = CurrentUpgrades.UpgradeButtons.Values.Concat(CurrentUpgrades.UpgradeButtonsAbilities.Values)
        .Concat(CurrentUpgrades.UpgradeButtonsMeta.Values);
      foreach (string stat in affected)
      {
        UG.Reset(stat); UGA.Reset(stat); UGM.Reset(stat);
        foreach (var button in all.Where(b => b.Data.UpgradeDefinition.ShortName == stat))
          foreach (var info in button.Data.LevelInfo.Take(button.CurrentLevel))
          {
            if (button.Data.UpgradeDefinition.Type == "float")
            { UG.Increment(stat, info.m_upgradeAmountFloat); UGA.Increment(stat, info.m_upgradeAmountFloat); UGM.Increment(stat, info.m_upgradeAmountFloat); }
            else if (button.Data.UpgradeDefinition.Type == "int")
            { UG.Increment(stat, info.m_upgradeAmountInt); UGA.Increment(stat, info.m_upgradeAmountInt); UGM.Increment(stat, info.m_upgradeAmountInt); }
            else
            { UG.Set(stat, info.m_upgradesToBool); UGA.Set(stat, info.m_upgradesToBool); UGM.Set(stat, info.m_upgradesToBool); }
          }
      }
      foreach (var (unlock, count) in new[] { ("HU", "HC"), ("AHU", "AHC"), ("EHU", "EHC"), ("UHU", "UHC"), ("PHU", "PHC") })
      {
        if (!affected.Contains(unlock) && !affected.Contains(count)) continue;
        UG.Reset(count);
        foreach (var node in CurrentUpgrades.UpgradeButtons.Values.Where(b => b.Data.UpgradeDefinition.ShortName == count))
          foreach (var info in node.Data.LevelInfo.Take(node.CurrentLevel)) UG.Increment(count, info.m_upgradeAmountInt);
        if (UG.GetBool(unlock, out bool enabled) && enabled)
        {
          UG.Increment(count, 1);
          if (GetHarvesterUnlockAchievementId(unlock) is { } achievement) harvesterUnlockAchievements.Add(achievement);
        }
      }
      if (affected.Contains("SYU") && UGM.ShipyardUnlocked) Modules.StartSalvage(Random.Shared);
      RefreshRestoredTree(buttons, joints);
      if (ReferenceEquals(buttons, CurrentUpgrades.UpgradeButtons)
        || ReferenceEquals(buttons, CurrentUpgrades.UpgradeButtonsMeta))
        SyncWeaponrySlots();
      ApplyExpandSpace();
      HideTooltip();
    }

    // Free and lasts until prestige, like the Emergency Autopilot node it stands in for.
    public void GrantDebugAutoRefuel()
    {
      var button = CurrentUpgrades.UpgradeButtons["AR1"];
      if (button.CurrentLevel > 0) return;
      ApplyUpgradeEffect(button.Data, button.Data.LevelInfo[0]);
      button.CurrentLevel = 1;
      RefreshRestoredTree(CurrentUpgrades.UpgradeButtons, CurrentUpgrades.UpgradeJoints);
    }

    public ulong RespecPrestigeTalents()
    {
      var buttons = CurrentUpgrades.UpgradeButtonsMeta;
      ulong refund = PrestigeTalentLayout.SpentPoints(buttons);
      if (refund == 0) return 0;

      m_gameState.CurrentPurpleGemCount = PrestigeProgression.AddSaturating(
        m_gameState.CurrentPurpleGemCount, refund);
      foreach (var button in buttons.Values)
      {
        button.CurrentLevel = 0;
        UGM.Reset(button.Data.UpgradeDefinition.ShortName);
      }
      RefreshRestoredTree(buttons, CurrentUpgrades.UpgradeJointsMeta);
      SyncWeaponrySlots();
      ApplyExpandSpace();
      HideTooltip();
      UntitledGemGameGameScreen.Instance?.SaveProgress();
      return refund;
    }

    private void RestoreTree(Dictionary<string, UpgradeButton> buttons,
      Dictionary<string, UpgradeJoint> joints, Dictionary<string, int> levels)
    {
      foreach (var (id, button) in buttons)
      {
        // Removed upgrades are ignored; shortened level lists are clamped to the current definition.
        levels.TryGetValue(id, out int level);
        button.CurrentLevel = Math.Clamp(level, 0, Math.Min(button.Data.NumLevels, button.Data.LevelInfo.Count));
        for (int i = 0; i < button.CurrentLevel; i++)
          ApplyUpgradeEffect(button.Data, button.Data.LevelInfo[i]);
      }

      RefreshRestoredTree(buttons, joints);
    }

    // What the learned talents' Gem Lore makes every gem worth (CoreExtraction).
    public double GemLoreMultiplier { get; private set; } = 1;

    // Free tier rewards are claimed by reaching their tier after the first extraction. One
    // granted directly (debug tools, presets) stays claimed until talents are refunded.
    private void ClaimFreeRewards(Dictionary<string, UpgradeButton> buttons)
    {
      var claimed = new Dictionary<string, bool>();
      foreach (var (id, button) in buttons)
      {
        if (!PrestigeTalentLayout.IsFreeReward(id)) continue;
        bool reached = !PrestigeTalentLayout.IsDemoLocked(id) && (button.CurrentLevel > 0 || m_gameState.CoreExtractions > 0
          && PrestigeTalentLayout.IsTierReached(buttons, PrestigeTalentLayout.TierIndex(id)));
        button.CurrentLevel = reached ? 1 : 0;
        string stat = button.Data.UpgradeDefinition.ShortName;
        claimed[stat] = claimed.GetValueOrDefault(stat) || reached;
      }
      foreach (var (stat, reached) in claimed)
        UGM.Set(stat, reached);
      GemLoreMultiplier = CoreExtraction.GemLoreMultiplier(buttons, m_gameState.CoreExtractions);
    }

    private void RefreshRestoredTree(Dictionary<string, UpgradeButton> buttons,
      Dictionary<string, UpgradeJoint> joints)
    {
      bool prestigeTalents = ReferenceEquals(buttons, CurrentUpgrades.UpgradeButtonsMeta);
      bool systemTalents = ReferenceEquals(buttons, CurrentUpgrades.UpgradeButtonsAbilities);
      bool fixedLayout = prestigeTalents || systemTalents;
      bool Purchased(string id) => !string.IsNullOrEmpty(id)
        && buttons.TryGetValue(id, out var prerequisite) && prerequisite.CurrentLevel > 0;
      if (prestigeTalents) ClaimFreeRewards(buttons);

      foreach (var button in buttons.Values)
      {
        var data = button.Data;
        var state = UpgradeButton.UnlockState.Invisible;
        bool inTree = prestigeTalents ? PrestigeTalentLayout.IsShown(data.ShortName)
          : !systemTalents || ShipSystems.IsInTree(data.ShortName);
        // Fixed-layout trees show every talent from the start, greyed out until learnable.
        // The demo's first locked tier stays readable; the ones below it show names only.
        if (prestigeTalents && inTree && PrestigeTalentLayout.IsDemoLocked(data.ShortName))
          state = DemoLimits.PreviewsTier(PrestigeTalentLayout.TierIndex(data.ShortName))
            ? UpgradeButton.UnlockState.Revealed : UpgradeButton.UnlockState.DemoLocked;
        else if (prestigeTalents && PrestigeTalentLayout.IsFreeReward(data.ShortName))
          state = button.CurrentLevel > 0 ? UpgradeButton.UnlockState.MaxedOut : UpgradeButton.UnlockState.Revealed;
        else if (prestigeTalents && inTree)
          state = PrestigeTalentLayout.CanLearn(buttons, data.ShortName)
            ? UpgradeButton.UnlockState.Unlocked : UpgradeButton.UnlockState.Revealed;
        else if (systemTalents && inTree)
          state = ShipSystems.CanLearn(buttons, data.ShortName)
            ? UpgradeButton.UnlockState.Unlocked : UpgradeButton.UnlockState.Revealed;
        bool root = string.IsNullOrEmpty(data.HiddenBy) && string.IsNullOrEmpty(data.LockedBy)
          && string.IsNullOrEmpty(data.BlockedBy);
        if (!fixedLayout && Weaponry.IsInTree(data.ShortName))
        {
          if (Purchased("HB"))
            state = (root || Purchased(data.BlockedBy)) ? UpgradeButton.UnlockState.Unlocked : UpgradeButton.UnlockState.Revealed;
        }
        else if (!fixedLayout && (root || Purchased(data.BlockedBy)))
          state = UpgradeButton.UnlockState.Unlocked;
        else if (!fixedLayout && Purchased(data.LockedBy))
          state = UpgradeButton.UnlockState.Revealed;
        else if (!fixedLayout && Purchased(data.HiddenBy))
          state = UpgradeButton.UnlockState.Hidden;

        if (button.CurrentLevel > 0 && inTree && !(prestigeTalents && PrestigeTalentLayout.IsDemoLocked(data.ShortName)))
          state = button.IsMaxLevel ? UpgradeButton.UnlockState.MaxedOut : UpgradeButton.UnlockState.Purchased;
        SetButtonState(button, state);
        button.ClickedTime = button.CurrentLevel > 0 ? 1.0f : 0.0f;
      }

      foreach (var joint in joints.Values)
      {
        joint.State = joint.EndButton.State switch
        {
          // Normal purchase animations finish at Purchased, including a button's final level.
          UpgradeButton.UnlockState.MaxedOut or UpgradeButton.UnlockState.Purchased => UpgradeJoint.JointState.Purchased,
          UpgradeButton.UnlockState.Unlocked or UpgradeButton.UnlockState.Revealed => UpgradeJoint.JointState.Unlocked,
          // A ship system the demo holds back keeps its links, so its tab still reads as a tree.
          UpgradeButton.UnlockState.DemoLocked when systemTalents => UpgradeJoint.JointState.Unlocked,
          _ => UpgradeJoint.JointState.Hidden
        };
        // The renderer uses these fractions even when no animation is running.
        joint.UnlockingTime = joint.State == UpgradeJoint.JointState.Hidden ? 0.0f : 1.0f;
        joint.PurchasingTime = joint.State == UpgradeJoint.JointState.Purchased ? 1.0f : 0.0f;
      }
    }
  }
}
