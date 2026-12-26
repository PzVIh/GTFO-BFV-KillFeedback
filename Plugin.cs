using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using GTFO.BFVKillFeedback.Audio;
using GTFO.BFVKillFeedback.Config;
using GTFO.BFVKillFeedback.UI;
using HarmonyLib;

namespace GTFO.BFVKillFeedback;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "com.bfv.gtfo.killfeedback";
    public const string PluginName = "GTFO BFV Kill Feedback";
    public const string PluginVersion = "1.0.3";

    public new static ManualLogSource Log { get; private set; } = null!;
    public static SoundManager? Sounds { get; private set; }
    public static BFVHudController? Hud { get; private set; }

    private Harmony? _harmony;

    public override void Load()
    {
        Log = base.Log;
        PluginConfig.Init(Config);

        string pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
        string assetsDir = Path.Combine(pluginDir, "Assets");
        string soundsDir = Path.Combine(assetsDir, "Sounds");
        string iconsDir = Path.Combine(assetsDir, "Icons");

        // Fallback: allow Assets/ to live in a subfolder named after the plugin
        if (!Directory.Exists(assetsDir))
        {
            string alt = Path.Combine(Paths.PluginPath, "GTFO.BFVKillFeedback", "Assets");
            if (Directory.Exists(alt))
            {
                assetsDir = alt;
                soundsDir = Path.Combine(assetsDir, "Sounds");
                iconsDir = Path.Combine(assetsDir, "Icons");
            }
        }

        Sounds = new SoundManager();
        Sounds.Initialize(soundsDir);

        Hud = AddComponent<BFVHudController>();
        Hud.Setup(iconsDir);

        void OnVisualConfigChanged(object? _, System.EventArgs __) => Hud?.RefreshCachedConfig();
        PluginConfig.EnableVisuals.SettingChanged += OnVisualConfigChanged;
        PluginConfig.EnableHitmarker.SettingChanged += OnVisualConfigChanged;
        PluginConfig.EnableKillSkulls.SettingChanged += OnVisualConfigChanged;
        PluginConfig.SkullScale.SettingChanged += OnVisualConfigChanged;
        PluginConfig.HitmarkerScale.SettingChanged += OnVisualConfigChanged;
        PluginConfig.SkullOffsetY.SettingChanged += OnVisualConfigChanged;
        PluginConfig.ComboWindowSeconds.SettingChanged += OnVisualConfigChanged;
        PluginConfig.SkullHoldSeconds.SettingChanged += OnVisualConfigChanged;
        PluginConfig.PreviewHotkey.SettingChanged += OnVisualConfigChanged;

        _harmony = new Harmony(PluginGuid);
        _harmony.PatchAll(Assembly.GetExecutingAssembly());

        Log.LogInfo($"{PluginName} v{PluginVersion} loaded! Assets: {assetsDir}");
    }

    public override bool Unload()
    {
        _harmony?.UnpatchSelf();
        Sounds?.Dispose();
        Sounds = null;
        return base.Unload();
    }
}
