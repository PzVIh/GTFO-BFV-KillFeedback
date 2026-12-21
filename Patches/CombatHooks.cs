using System;
using System.Collections.Generic;
using Enemies;
using GTFO.BFVKillFeedback.Config;
using GTFO.BFVKillFeedback.UI;
using HarmonyLib;
using UnityEngine;

namespace GTFO.BFVKillFeedback.Patches;

[HarmonyPatch]
public static class CombatHooks
{
    // Deduplication state so multi-pellet weapons & CrosshairGuiLayer fallbacks never double-trigger
    private static readonly Dictionary<int, long> RecentKilledEnemies = new();
    private static long _lastLimbHitTickMs;
    private static long _lastLimbKillTickMs;
    private static bool _lastLimbWasWeakspot;
    private static bool _lastLimbWasBoss;
    private static bool _lastLimbWasMiniBoss;

    private const long DuplicateKillWindowMs = 1500;
    private const long FallbackSuppressionWindowMs = 180;

    /// <summary>
    /// Primary combat hook: fired locally whenever the local player damages an enemy limb.
    /// Provides exact weakspot, armor, kill prediction, and EnemyAgent type (Standard/MiniBoss/Boss/Scout).
    /// </summary>
    [HarmonyPatch(typeof(Dam_EnemyDamageLimb), nameof(Dam_EnemyDamageLimb.ShowHitIndicator))]
    [HarmonyPostfix]
    private static void OnLimbShowHitIndicator(
        Dam_EnemyDamageLimb __instance,
        bool hitWeakspot,
        bool willDie,
        Vector3 position,
        bool hitArmor)
    {
        try
        {
            long now = Environment.TickCount64;
            _lastLimbHitTickMs = now;

            EnemyAgent? owner = __instance?.m_base?.Owner;
            bool isBoss = false;
            bool isMiniBoss = false;

            if (owner != null && owner.EnemyData != null)
            {
                var enemyType = owner.EnemyData.EnemyType;
                isBoss = enemyType == eEnemyType.Boss;
                isMiniBoss = enemyType == eEnemyType.MiniBoss || owner.IsScout;
            }

            _lastLimbWasWeakspot = hitWeakspot;
            _lastLimbWasBoss = isBoss;
            _lastLimbWasMiniBoss = isMiniBoss;

            if (willDie)
            {
                if (owner != null && IsAlreadyKilledRecently(owner.GetInstanceID(), now))
                {
                    // Shotgun pellet 2..N on same enemy in the same burst: still refresh hitmarker subtly, skip duplicate skull/sound
                    return;
                }

                if (owner != null)
                {
                    MarkEnemyKilled(owner.GetInstanceID(), now);
                }

                _lastLimbKillTickMs = now;
                DispatchKill(hitWeakspot, isBoss, isMiniBoss);
            }
            else
            {
                Plugin.Hud?.TriggerHitmarker(hitWeakspot, hitArmor, isKill: false);
                Plugin.Sounds?.PlayHit(hitWeakspot, hitArmor);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CombatHooks] Error in OnLimbShowHitIndicator: {ex}");
        }
    }

    /// <summary>
    /// Crosshair hit indicator hook:
    /// 1) Optionally suppresses GTFO's vanilla hitmarker when HideVanillaHitIndicator is enabled.
    /// 2) Acts as fallback trigger if a non-limb source calls CrosshairGuiLayer.ShowHitIndicator directly.
    /// </summary>
    [HarmonyPatch(typeof(CrosshairGuiLayer), nameof(CrosshairGuiLayer.ShowHitIndicator))]
    [HarmonyPrefix]
    private static bool OnCrosshairShowHitIndicator(
        Vector3 worldPos,
        bool isWeakspot,
        bool isFriendly,
        bool noDamage)
    {
        try
        {
            if (isFriendly)
                return true;

            long now = Environment.TickCount64;
            if (now - _lastLimbHitTickMs > FallbackSuppressionWindowMs)
            {
                Plugin.Hud?.TriggerHitmarker(isWeakspot, noDamage, isKill: false);
                Plugin.Sounds?.PlayHit(isWeakspot, noDamage);
            }

            if (PluginConfig.HideVanillaHitIndicator.Value)
                return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CombatHooks] Error in OnCrosshairShowHitIndicator: {ex}");
        }

        return true;
    }

    /// <summary>
    /// Crosshair death indicator hook:
    /// 1) Optionally suppresses GTFO's vanilla red X kill indicator.
    /// 2) Catches kills from mines, sentries, explosives, or KillIndicatorFix network-synced kills!
    /// </summary>
    [HarmonyPatch(typeof(CrosshairGuiLayer), nameof(CrosshairGuiLayer.ShowDeathIndicator))]
    [HarmonyPrefix]
    private static bool OnCrosshairShowDeathIndicator(Vector3 worldPos)
    {
        try
        {
            long now = Environment.TickCount64;
            if (now - _lastLimbKillTickMs > FallbackSuppressionWindowMs)
            {
                bool recentHitMatches = (now - _lastLimbHitTickMs) <= 400;
                bool isWeakspot = recentHitMatches && _lastLimbWasWeakspot;
                bool isBoss = recentHitMatches && _lastLimbWasBoss;
                bool isMiniBoss = recentHitMatches && _lastLimbWasMiniBoss;

                _lastLimbKillTickMs = now;
                DispatchKill(isWeakspot, isBoss, isMiniBoss);
            }

            if (PluginConfig.HideVanillaDeathIndicator.Value)
                return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[CombatHooks] Error in OnCrosshairShowDeathIndicator: {ex}");
        }

        return true;
    }

    /// <summary>
    /// Cleans up active HUD elements and kill deduplication cache when leaving a level.
    /// </summary>
    [HarmonyPatch(typeof(CrosshairGuiLayer), nameof(CrosshairGuiLayer.OnLevelCleanup))]
    [HarmonyPostfix]
    private static void OnLevelCleanup()
    {
        RecentKilledEnemies.Clear();
        Plugin.Hud?.ClearAll();
    }

    private static void DispatchKill(bool isHeadshot, bool isBoss, bool isMiniBoss)
    {
        int combo = Plugin.Hud != null ? Plugin.Hud.RegisterKillCombo() : 1;

        KillIconType iconType = (isBoss || isMiniBoss)
            ? KillIconType.Boss
            : (isHeadshot ? KillIconType.Headshot : KillIconType.Normal);

        Plugin.Hud?.TriggerHitmarker(isHeadshot, isArmor: false, isKill: true);
        Plugin.Hud?.TriggerKillSkull(iconType, combo, isBoss, isMiniBoss);
        Plugin.Sounds?.PlayKill(isHeadshot, isBoss, isMiniBoss, combo);
    }

    private static bool IsAlreadyKilledRecently(int instanceId, long now)
    {
        if (RecentKilledEnemies.TryGetValue(instanceId, out long ts))
        {
            if (now - ts < DuplicateKillWindowMs)
                return true;
        }
        return false;
    }

    private static void MarkEnemyKilled(int instanceId, long now)
    {
        RecentKilledEnemies[instanceId] = now;

        // Periodic lightweight pruning
        if (RecentKilledEnemies.Count > 64)
        {
            var expired = new List<int>();
            foreach (var kv in RecentKilledEnemies)
            {
                if (now - kv.Value > DuplicateKillWindowMs * 2)
                    expired.Add(kv.Key);
            }
            foreach (var id in expired)
                RecentKilledEnemies.Remove(id);
        }
    }
}
