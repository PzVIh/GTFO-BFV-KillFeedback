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
    private struct HitContext
    {
        public Vector3 Position;
        public int EnemyId;
        public bool IsWeakspot;
        public bool IsBoss;
        public bool IsMiniBoss;
        public long TickMs;
    }

    private struct DeathRecord
    {
        public int EnemyId;
        public Vector3 Position;
        public long TickMs;
    }

    // Zero-allocation ring buffers
    private const int RecentHitCapacity = 16;
    private static readonly HitContext[] RecentHits = new HitContext[RecentHitCapacity];
    private static int _recentHitCursor;

    private const int RecentDeathCapacity = 32;
    private static readonly DeathRecord[] RecentDeaths = new DeathRecord[RecentDeathCapacity];
    private static int _recentDeathCursor;

    private static long _lastLimbHitTickMs;

    private const long HitMatchWindowMs = 1500;
    private const long FallbackHitMatchWindowMs = 400;
    private const long DuplicateEnemyKillWindowMs = 1500;
    private const long DuplicatePosKillWindowMs = 350;
    private const long FallbackHitSuppressionMs = 180;
    private const float HitMatchMaxDistSqr = 3.5f * 3.5f;
    private const float DuplicatePosDistSqr = 0.75f * 0.75f;

    /// <summary>
    /// Records exact enemy/weakspot/boss metadata and triggers hit feedback.
    /// Does NOT trigger kill skulls directly — all confirmed kills flow through
    /// CrosshairGuiLayer.ShowDeathIndicator (single source of truth, fully compatible
    /// with vanilla GTFO and mods like KillIndicatorFix / DamageSync).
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
            int enemyId = 0;
            bool isBoss = false;
            bool isMiniBoss = false;

            if (owner != null)
            {
                enemyId = owner.GetInstanceID();
                if (owner.EnemyData != null)
                {
                    var enemyType = owner.EnemyData.EnemyType;
                    isBoss = enemyType == eEnemyType.Boss;
                    isMiniBoss = enemyType == eEnemyType.MiniBoss || owner.IsScout;
                }
            }

            RecentHits[_recentHitCursor] = new HitContext
            {
                Position = position,
                EnemyId = enemyId,
                IsWeakspot = hitWeakspot,
                IsBoss = isBoss,
                IsMiniBoss = isMiniBoss,
                TickMs = now
            };
            _recentHitCursor = (_recentHitCursor + 1) & (RecentHitCapacity - 1);

            if (!willDie)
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
    /// 1) Fallback hit trigger for non-limb damage sources.
    /// 2) Optionally suppresses GTFO's vanilla hitmarker.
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
            if (now - _lastLimbHitTickMs > FallbackHitSuppressionMs)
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
    /// Single source of truth for all confirmed kills (vanilla, KillIndicatorFix, mines, sentries, explosions).
    /// Matches recent hit context by world position to classify Headshot / MiniBoss / Boss,
    /// and deduplicates by EnemyId and position to guarantee exactly one skull per kill.
    /// </summary>
    [HarmonyPatch(typeof(CrosshairGuiLayer), nameof(CrosshairGuiLayer.ShowDeathIndicator))]
    [HarmonyPrefix]
    private static bool OnCrosshairShowDeathIndicator(Vector3 worldPos)
    {
        try
        {
            long now = Environment.TickCount64;

            bool matched = TryFindBestHitContext(worldPos, now, out HitContext ctx);
            int enemyId = matched ? ctx.EnemyId : 0;

            if (!IsDuplicateDeath(enemyId, worldPos, now))
            {
                RecordDeath(enemyId, worldPos, now);
                bool isWeakspot = matched && ctx.IsWeakspot;
                bool isBoss = matched && ctx.IsBoss;
                bool isMiniBoss = matched && ctx.IsMiniBoss;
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
    /// Cleans up active HUD elements and deduplication buffers when leaving a level.
    /// </summary>
    [HarmonyPatch(typeof(CrosshairGuiLayer), nameof(CrosshairGuiLayer.OnLevelCleanup))]
    [HarmonyPostfix]
    private static void OnLevelCleanup()
    {
        Array.Clear(RecentHits, 0, RecentHitCapacity);
        Array.Clear(RecentDeaths, 0, RecentDeathCapacity);
        _recentHitCursor = 0;
        _recentDeathCursor = 0;
        Plugin.Hud?.ClearAll();
    }

    private static bool TryFindBestHitContext(Vector3 worldPos, long now, out HitContext best)
    {
        best = default;
        bool foundSpatial = false;
        float bestDistSqr = HitMatchMaxDistSqr;
        long bestSpatialTick = -1;

        bool foundFallback = false;
        long latestFallbackTick = -1;
        HitContext fallback = default;

        for (int i = 0; i < RecentHitCapacity; i++)
        {
            var h = RecentHits[i];
            if (h.TickMs == 0) continue;

            long age = now - h.TickMs;
            if (age < 0 || age > HitMatchWindowMs) continue;

            float distSqr = (h.Position - worldPos).sqrMagnitude;
            if (distSqr <= bestDistSqr)
            {
                // Prefer closer hit, or more recent hit at similar distance
                if (!foundSpatial || distSqr < bestDistSqr - 0.05f || h.TickMs > bestSpatialTick)
                {
                    bestDistSqr = distSqr;
                    bestSpatialTick = h.TickMs;
                    best = h;
                    foundSpatial = true;
                }
            }

            if (age <= FallbackHitMatchWindowMs && h.TickMs > latestFallbackTick)
            {
                latestFallbackTick = h.TickMs;
                fallback = h;
                foundFallback = true;
            }
        }

        if (foundSpatial) return true;
        if (foundFallback)
        {
            best = fallback;
            return true;
        }
        return false;
    }

    private static bool IsDuplicateDeath(int enemyId, Vector3 worldPos, long now)
    {
        for (int i = 0; i < RecentDeathCapacity; i++)
        {
            var d = RecentDeaths[i];
            if (d.TickMs == 0) continue;

            long age = now - d.TickMs;
            if (age < 0) continue;

            if (enemyId != 0 && d.EnemyId == enemyId && age < DuplicateEnemyKillWindowMs)
                return true;

            if (age < DuplicatePosKillWindowMs && (d.Position - worldPos).sqrMagnitude <= DuplicatePosDistSqr)
                return true;
        }
        return false;
    }

    private static void RecordDeath(int enemyId, Vector3 worldPos, long now)
    {
        RecentDeaths[_recentDeathCursor] = new DeathRecord
        {
            EnemyId = enemyId,
            Position = worldPos,
            TickMs = now
        };
        _recentDeathCursor = (_recentDeathCursor + 1) & (RecentDeathCapacity - 1);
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
}
