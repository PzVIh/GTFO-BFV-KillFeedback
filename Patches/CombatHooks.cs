using System;
using Enemies;
using GTFO.BFVKillFeedback.Config;
using GTFO.BFVKillFeedback.UI;
using HarmonyLib;
using UnityEngine;

namespace GTFO.BFVKillFeedback.Patches;

[HarmonyPatch]
public static class CombatHooks
{
    private struct KilledRecord
    {
        public int InstanceId;
        public long TickMs;
    }

    // Zero-allocation ring buffer for deduplicating multi-pellet shotgun / fallback kills
    private const int RecentKillCapacity = 32;
    private static readonly KilledRecord[] RecentKills = new KilledRecord[RecentKillCapacity];
    private static int _recentKillCursor;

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
                if (owner != null)
                {
                    int id = owner.GetInstanceID();
                    if (IsAlreadyKilledRecently(id, now))
                        return;
                    MarkEnemyKilled(id, now);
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
    /// 2) Catches kills from mines, sentries, explosives, or KillIndicatorFix network-synced kills.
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
        Array.Clear(RecentKills, 0, RecentKillCapacity);
        _recentKillCursor = 0;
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
        for (int i = 0; i < RecentKillCapacity; i++)
        {
            if (RecentKills[i].InstanceId == instanceId && (now - RecentKills[i].TickMs) < DuplicateKillWindowMs)
                return true;
        }
        return false;
    }

    private static void MarkEnemyKilled(int instanceId, long now)
    {
        RecentKills[_recentKillCursor] = new KilledRecord { InstanceId = instanceId, TickMs = now };
        _recentKillCursor = (_recentKillCursor + 1) & (RecentKillCapacity - 1);
    }
}
