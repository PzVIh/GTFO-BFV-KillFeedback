using BepInEx.Configuration;
using UnityEngine;

namespace GTFO.BFVKillFeedback.Config;

public static class PluginConfig
{
    // Audio
    public static ConfigEntry<bool> EnableSound { get; private set; } = null!;
    public static ConfigEntry<float> MasterVolume { get; private set; } = null!;
    public static ConfigEntry<float> HitVolume { get; private set; } = null!;
    public static ConfigEntry<float> KillVolume { get; private set; } = null!;
    public static ConfigEntry<bool> EnableHeadshotComboSequence { get; private set; } = null!;

    // Visuals
    public static ConfigEntry<bool> EnableVisuals { get; private set; } = null!;
    public static ConfigEntry<bool> EnableHitmarker { get; private set; } = null!;
    public static ConfigEntry<bool> EnableKillSkulls { get; private set; } = null!;
    public static ConfigEntry<float> SkullScale { get; private set; } = null!;
    public static ConfigEntry<float> HitmarkerScale { get; private set; } = null!;
    public static ConfigEntry<float> SkullOffsetY { get; private set; } = null!;
    public static ConfigEntry<float> ComboWindowSeconds { get; private set; } = null!;
    public static ConfigEntry<float> SkullHoldSeconds { get; private set; } = null!;

    // Vanilla HUD Overrides
    public static ConfigEntry<bool> HideVanillaHitIndicator { get; private set; } = null!;
    public static ConfigEntry<bool> HideVanillaDeathIndicator { get; private set; } = null!;

    // Debug / Preview
    public static ConfigEntry<KeyCode> PreviewHotkey { get; private set; } = null!;

    public static void Init(ConfigFile cfg)
    {
        EnableSound = cfg.Bind(
            "Audio", "EnableSound", true,
            "Enable Battlefield V hit and kill sound effects.");

        MasterVolume = cfg.Bind(
            "Audio", "MasterVolume", 0.4f,
            new ConfigDescription("Master volume for all BFV sounds (0.0 to 1.0).", new AcceptableValueRange<float>(0f, 1f)));

        HitVolume = cfg.Bind(
            "Audio", "HitVolume", 0.4f,
            new ConfigDescription("Relative volume for hit sounds (0.0 to 1.0).", new AcceptableValueRange<float>(0f, 1f)));

        KillVolume = cfg.Bind(
            "Audio", "KillVolume", 0.4f,
            new ConfigDescription("Relative volume for kill sounds (0.0 to 1.0).", new AcceptableValueRange<float>(0f, 1f)));

        EnableHeadshotComboSequence = cfg.Bind(
            "Audio", "EnableHeadshotComboSequence", true,
            "Step through BFV rising headshot kill chimes (0..9) on rapid consecutive kills.");

        EnableVisuals = cfg.Bind(
            "Visuals", "EnableVisuals", true,
            "Enable Battlefield V HUD visual effects (skulls & hitmarker).");

        EnableHitmarker = cfg.Bind(
            "Visuals", "EnableHitmarker", true,
            "Show BFV diagonal crosshair hitmarker on hits and kills.");

        EnableKillSkulls = cfg.Bind(
            "Visuals", "EnableKillSkulls", true,
            "Show BFV kill skulls (white skull, orange headshot skull, crimson boss gear) below crosshair.");

        SkullScale = cfg.Bind(
            "Visuals", "SkullScale", 0.6f,
            new ConfigDescription("Scale multiplier for kill skull icons.", new AcceptableValueRange<float>(0.2f, 2.5f)));

        HitmarkerScale = cfg.Bind(
            "Visuals", "HitmarkerScale", 0.6f,
            new ConfigDescription("Scale multiplier for the center hitmarker.", new AcceptableValueRange<float>(0.2f, 2.5f)));

        SkullOffsetY = cfg.Bind(
            "Visuals", "SkullOffsetY", -140f,
            new ConfigDescription("Vertical offset (in 1080p pixels) of the kill skull row relative to screen center.", new AcceptableValueRange<float>(-480f, 480f)));

        ComboWindowSeconds = cfg.Bind(
            "Visuals", "ComboWindowSeconds", 4.5f,
            new ConfigDescription("Time window in seconds to chain consecutive kills into a multi-kill row.", new AcceptableValueRange<float>(1.0f, 12.0f)));

        SkullHoldSeconds = cfg.Bind(
            "Visuals", "SkullHoldSeconds", 2.2f,
            new ConfigDescription("How long each kill skull stays fully visible before fading out.", new AcceptableValueRange<float>(0.6f, 6.0f)));

        HideVanillaHitIndicator = cfg.Bind(
            "Vanilla", "HideVanillaHitIndicator", false,
            "Hide GTFO's built-in crosshair hit indicator (keep BFV hitmarker only).");

        HideVanillaDeathIndicator = cfg.Bind(
            "Vanilla", "HideVanillaDeathIndicator", false,
            "Hide GTFO's built-in red kill cross indicator (keep BFV kill skull only).");

        PreviewHotkey = cfg.Bind(
            "Debug", "PreviewHotkey", KeyCode.F8,
            "Press this key in-game or in lobby to preview BFV kill skulls & sounds (set to None to disable).");
    }
}
