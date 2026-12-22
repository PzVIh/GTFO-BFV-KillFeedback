using System;
using System.Collections.Generic;
using System.IO;
using GTFO.BFVKillFeedback.Config;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UI;

namespace GTFO.BFVKillFeedback.UI;

public enum KillIconType
{
    Normal,
    Headshot,
    Boss
}

public sealed class BFVHudController : MonoBehaviour
{
    public BFVHudController(IntPtr ptr) : base(ptr) { }

    private const int MaxVisibleSkulls = 6;
    private const float SkullBaseSize = 68f;
    private const float SkullSpacing = 62f;
    private const float HitmarkerBaseSize = 46f;

    private static readonly Color ColorTransparentWhite = new(1f, 1f, 1f, 0f);
    private static readonly Color ColorOpaqueWhite = Color.white;
    private static readonly Color ColorHitNormal = new(1f, 1f, 1f, 0.95f);
    private static readonly Color ColorHitWeakspot = new(1.0f, 0.72f, 0.08f, 1f);
    private static readonly Color ColorHitArmor = new(0.55f, 0.76f, 0.96f, 0.95f);
    private static readonly Color ColorHitKill = new(1.0f, 0.16f, 0.16f, 1f);
    private static readonly Color ColorGlowNormal = new(1f, 1f, 1f, 0.65f);
    private static readonly Color ColorGlowHeadshot = new(1.0f, 0.56f, 0.05f, 0.85f);
    private static readonly Color ColorGlowBoss = new(0.92f, 0.14f, 0.14f, 0.85f);

    private sealed class SkullSlot
    {
        public GameObject Root = null!;
        public RectTransform Rect = null!;
        public RawImage Icon = null!;
        public RawImage Glow = null!;
        public RectTransform GlowRect = null!;

        public bool Active;
        public bool SettledInHold;
        public bool GlowHidden;
        public float Age;
        public float HoldDuration;
        public float TargetX;
        public float CurrentX;
        public Color GlowColor;
    }

    private Canvas? _canvas;
    private bool _canvasEnabled;
    private GameObject? _hitmarkerGo;
    private RectTransform? _hitmarkerRect;
    private RawImage? _hitmarkerImage;

    private Texture2D? _texSkullNormal;
    private Texture2D? _texSkullHeadshot;
    private Texture2D? _texSkullBoss;
    private Texture2D? _texHitmarker;
    private Texture2D? _texHitmarkerKill;
    private Texture2D? _texGlow;

    private readonly List<SkullSlot> _slots = new(MaxVisibleSkulls);
    private readonly List<SkullSlot> _activeOrder = new(MaxVisibleSkulls);

    // Hitmarker animation state
    private bool _hitActive;
    private float _hitAge;
    private float _hitDuration;
    private float _hitStartScale;
    private float _hitEndScale;
    private Color _hitColor = Color.white;

    // Combo tracking
    private int _comboCount;
    private float _lastKillTime = -999f;

    // Cached config values (avoid per-frame ConfigEntry lookups)
    private bool _enableVisuals;
    private bool _enableHitmarker;
    private bool _enableKillSkulls;
    private float _skullScale;
    private float _hitmarkerScale;
    private float _skullOffsetY;
    private float _comboWindow;
    private float _skullHold;
    private KeyCode _previewKey;

    private bool _initialized;
    private string _iconsDir = string.Empty;
    private int _previewCycle;

    [HideFromIl2Cpp]
    public void Setup(string iconsDir)
    {
        _iconsDir = iconsDir;
        RefreshCachedConfig();

        PluginConfig.EnableVisuals.SettingChanged += (_, _) => RefreshCachedConfig();
        PluginConfig.EnableHitmarker.SettingChanged += (_, _) => RefreshCachedConfig();
        PluginConfig.EnableKillSkulls.SettingChanged += (_, _) => RefreshCachedConfig();
        PluginConfig.SkullScale.SettingChanged += (_, _) => RefreshCachedConfig();
        PluginConfig.HitmarkerScale.SettingChanged += (_, _) => RefreshCachedConfig();
        PluginConfig.SkullOffsetY.SettingChanged += (_, _) => RefreshCachedConfig();
        PluginConfig.ComboWindowSeconds.SettingChanged += (_, _) => RefreshCachedConfig();
        PluginConfig.SkullHoldSeconds.SettingChanged += (_, _) => RefreshCachedConfig();
        PluginConfig.PreviewHotkey.SettingChanged += (_, _) => RefreshCachedConfig();
    }

    [HideFromIl2Cpp]
    private void RefreshCachedConfig()
    {
        _enableVisuals = PluginConfig.EnableVisuals.Value;
        _enableHitmarker = PluginConfig.EnableHitmarker.Value;
        _enableKillSkulls = PluginConfig.EnableKillSkulls.Value;
        _skullScale = PluginConfig.SkullScale.Value;
        _hitmarkerScale = PluginConfig.HitmarkerScale.Value;
        _skullOffsetY = PluginConfig.SkullOffsetY.Value;
        _comboWindow = PluginConfig.ComboWindowSeconds.Value;
        _skullHold = PluginConfig.SkullHoldSeconds.Value;
        _previewKey = PluginConfig.PreviewHotkey.Value;
    }

    private void Start()
    {
        EnsureInitialized();
    }

    [HideFromIl2Cpp]
    private void EnsureInitialized()
    {
        if (_initialized || string.IsNullOrEmpty(_iconsDir)) return;
        _initialized = true;

        _texSkullNormal = LoadTexture(Path.Combine(_iconsDir, "skull_normal.png"));
        _texSkullHeadshot = LoadTexture(Path.Combine(_iconsDir, "skull_headshot.png"));
        _texSkullBoss = LoadTexture(Path.Combine(_iconsDir, "skull_boss.png"));
        _texHitmarker = LoadTexture(Path.Combine(_iconsDir, "hitmarker.png"));
        _texHitmarkerKill = LoadTexture(Path.Combine(_iconsDir, "hitmarker_kill.png"));
        _texGlow = LoadTexture(Path.Combine(_iconsDir, "glow.png"));

        BuildCanvas();
        Plugin.Log.LogInfo("[BFVHudController] HUD Canvas initialized.");
    }

    [HideFromIl2Cpp]
    private void BuildCanvas()
    {
        var canvasGo = new GameObject("BFV_KillFeedback_Canvas");
        DontDestroyOnLoad(canvasGo);

        _canvas = canvasGo.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 32000;
        _canvas.enabled = false;
        _canvasEnabled = false;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // 1. Center Crosshair Hitmarker
        _hitmarkerGo = new GameObject("BFV_Hitmarker");
        _hitmarkerGo.transform.SetParent(canvasGo.transform, false);
        _hitmarkerRect = _hitmarkerGo.AddComponent<RectTransform>();
        _hitmarkerRect.anchorMin = new Vector2(0.5f, 0.5f);
        _hitmarkerRect.anchorMax = new Vector2(0.5f, 0.5f);
        _hitmarkerRect.pivot = new Vector2(0.5f, 0.5f);
        _hitmarkerRect.anchoredPosition = Vector2.zero;
        _hitmarkerRect.sizeDelta = new Vector2(HitmarkerBaseSize, HitmarkerBaseSize);

        _hitmarkerImage = _hitmarkerGo.AddComponent<RawImage>();
        _hitmarkerImage.raycastTarget = false;
        _hitmarkerImage.texture = _texHitmarker;
        _hitmarkerImage.color = ColorTransparentWhite;
        _hitmarkerGo.SetActive(false);

        // 2. Kill Skull Pool (up to MaxVisibleSkulls in a horizontal BFV chain)
        for (int i = 0; i < MaxVisibleSkulls; i++)
        {
            var slotGo = new GameObject($"BFV_KillSkull_{i}");
            slotGo.transform.SetParent(canvasGo.transform, false);
            var rect = slotGo.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(SkullBaseSize, SkullBaseSize);

            var glowGo = new GameObject("Glow");
            glowGo.transform.SetParent(slotGo.transform, false);
            var glowRect = glowGo.AddComponent<RectTransform>();
            glowRect.anchorMin = new Vector2(0.5f, 0.5f);
            glowRect.anchorMax = new Vector2(0.5f, 0.5f);
            glowRect.pivot = new Vector2(0.5f, 0.5f);
            glowRect.anchoredPosition = Vector2.zero;
            glowRect.sizeDelta = new Vector2(SkullBaseSize * 2.1f, SkullBaseSize * 2.1f);

            var glowImg = glowGo.AddComponent<RawImage>();
            glowImg.raycastTarget = false;
            glowImg.texture = _texGlow;
            glowImg.color = ColorTransparentWhite;

            var iconGo = new GameObject("Icon");
            iconGo.transform.SetParent(slotGo.transform, false);
            var iconRect = iconGo.AddComponent<RectTransform>();
            iconRect.anchorMin = new Vector2(0.5f, 0.5f);
            iconRect.anchorMax = new Vector2(0.5f, 0.5f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.anchoredPosition = Vector2.zero;
            iconRect.sizeDelta = new Vector2(SkullBaseSize, SkullBaseSize);

            var iconImg = iconGo.AddComponent<RawImage>();
            iconImg.raycastTarget = false;
            iconImg.texture = _texSkullNormal;
            iconImg.color = ColorOpaqueWhite;

            slotGo.SetActive(false);

            _slots.Add(new SkullSlot
            {
                Root = slotGo,
                Rect = rect,
                Icon = iconImg,
                Glow = glowImg,
                GlowRect = glowRect,
                Active = false
            });
        }
    }

    [HideFromIl2Cpp]
    private void SetCanvasActive(bool enabled)
    {
        if (_canvas == null || _canvasEnabled == enabled)
            return;
        _canvas.enabled = enabled;
        _canvasEnabled = enabled;
    }

    [HideFromIl2Cpp]
    private static Texture2D? LoadTexture(string path)
    {
        if (!File.Exists(path))
        {
            Plugin.Log.LogWarning($"[BFVHudController] Texture not found: {path}");
            return null;
        }

        byte[] bytes = File.ReadAllBytes(path);
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        // markNonReadable: true releases CPU-side texture copy after GPU upload
        ImageConversion.LoadImage(tex, bytes, true);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        DontDestroyOnLoad(tex);
        return tex;
    }

    [HideFromIl2Cpp]
    public int RegisterKillCombo()
    {
        float now = Time.unscaledTime;
        if (now - _lastKillTime <= _comboWindow)
        {
            _comboCount++;
        }
        else
        {
            _comboCount = 1;
        }
        _lastKillTime = now;
        return _comboCount;
    }

    [HideFromIl2Cpp]
    public void TriggerHitmarker(bool isWeakspot, bool isArmor, bool isKill)
    {
        if (!_enableVisuals || !_enableHitmarker)
            return;
        if (_hitmarkerImage == null || _hitmarkerGo == null)
            return;

        _hitActive = true;
        _hitAge = 0f;

        if (isKill)
        {
            _hitmarkerImage.texture = _texHitmarkerKill != null ? _texHitmarkerKill : _texHitmarker;
            _hitColor = ColorHitKill;
            _hitStartScale = 1.60f;
            _hitEndScale = 1.12f;
            _hitDuration = 0.28f;
        }
        else if (isArmor)
        {
            _hitmarkerImage.texture = _texHitmarker;
            _hitColor = ColorHitArmor;
            _hitStartScale = 1.18f;
            _hitEndScale = 0.92f;
            _hitDuration = 0.18f;
        }
        else if (isWeakspot)
        {
            _hitmarkerImage.texture = _texHitmarker;
            _hitColor = ColorHitWeakspot;
            _hitStartScale = 1.42f;
            _hitEndScale = 1.02f;
            _hitDuration = 0.22f;
        }
        else
        {
            _hitmarkerImage.texture = _texHitmarker;
            _hitColor = ColorHitNormal;
            _hitStartScale = 1.28f;
            _hitEndScale = 0.96f;
            _hitDuration = 0.19f;
        }

        SetCanvasActive(true);
        _hitmarkerImage.color = _hitColor;
        if (!_hitmarkerGo.activeSelf)
            _hitmarkerGo.SetActive(true);
    }

    [HideFromIl2Cpp]
    public void TriggerKillSkull(KillIconType iconType, int comboStreak, bool isBoss, bool isMiniBoss)
    {
        if (!_enableVisuals || !_enableKillSkulls)
            return;

        SkullSlot? slot = null;
        for (int i = 0; i < _slots.Count; i++)
        {
            if (!_slots[i].Active)
            {
                slot = _slots[i];
                break;
            }
        }

        if (slot == null && _activeOrder.Count > 0)
        {
            slot = _activeOrder[0];
            _activeOrder.RemoveAt(0);
        }

        if (slot == null)
            return;

        slot.Active = true;
        slot.SettledInHold = false;
        slot.GlowHidden = false;
        slot.Age = 0f;
        slot.HoldDuration = _skullHold;

        // Refresh hold timers on existing combo skulls slightly so the BFV chain stays together
        for (int i = 0; i < _activeOrder.Count; i++)
        {
            var existing = _activeOrder[i];
            existing.SettledInHold = false;
            if (existing.Age < existing.HoldDuration)
            {
                existing.HoldDuration = Math.Max(existing.HoldDuration, existing.Age + 1.35f);
            }
        }

        switch (iconType)
        {
            case KillIconType.Boss:
                slot.Icon.texture = _texSkullBoss != null ? _texSkullBoss : _texSkullNormal;
                slot.GlowColor = ColorGlowBoss;
                break;
            case KillIconType.Headshot:
                slot.Icon.texture = _texSkullHeadshot != null ? _texSkullHeadshot : _texSkullNormal;
                slot.GlowColor = ColorGlowHeadshot;
                break;
            default:
                slot.Icon.texture = _texSkullNormal;
                slot.GlowColor = ColorGlowNormal;
                break;
        }

        _activeOrder.Add(slot);
        RecalculateSkullTargets(snapNewest: true);
        SetCanvasActive(true);
        if (!slot.Root.activeSelf)
            slot.Root.SetActive(true);
    }

    [HideFromIl2Cpp]
    private void RecalculateSkullTargets(bool snapNewest)
    {
        int count = _activeOrder.Count;
        if (count == 0) return;

        float spacing = SkullSpacing * _skullScale;
        float totalWidth = (count - 1) * spacing;
        float startX = -totalWidth * 0.5f;

        for (int i = 0; i < count; i++)
        {
            var s = _activeOrder[i];
            s.TargetX = startX + i * spacing;
            s.SettledInHold = false;
            if (snapNewest && i == count - 1)
            {
                s.CurrentX = s.TargetX;
            }
        }
    }

    [HideFromIl2Cpp]
    public void ClearAll()
    {
        _comboCount = 0;
        _lastKillTime = -999f;

        _hitActive = false;
        if (_hitmarkerGo != null && _hitmarkerGo.activeSelf)
            _hitmarkerGo.SetActive(false);

        for (int i = 0; i < _slots.Count; i++)
        {
            var s = _slots[i];
            s.Active = false;
            if (s.Root.activeSelf)
                s.Root.SetActive(false);
        }
        _activeOrder.Clear();
        SetCanvasActive(false);
    }

    private void Update()
    {
        if (!_initialized)
        {
            EnsureInitialized();
            if (!_initialized) return;
        }

        if (_previewKey != KeyCode.None && Input.GetKeyDown(_previewKey))
        {
            RunPreviewStep();
        }

        // Fast idle path: zero Unity/IL2CPP calls when nothing is animating
        if (!_hitActive && _activeOrder.Count == 0)
        {
            if (_canvasEnabled)
                SetCanvasActive(false);
            return;
        }

        float dt = Time.unscaledDeltaTime;
        if (dt <= 0f || dt > 0.25f) dt = 0.016f;

        if (_hitActive)
            UpdateHitmarker(dt);

        if (_activeOrder.Count > 0)
            UpdateSkulls(dt);

        if (!_hitActive && _activeOrder.Count == 0)
            SetCanvasActive(false);
    }

    [HideFromIl2Cpp]
    private void RunPreviewStep()
    {
        int step = _previewCycle++ % 4;
        int combo = RegisterKillCombo();
        switch (step)
        {
            case 0:
                TriggerHitmarker(false, false, true);
                TriggerKillSkull(KillIconType.Normal, combo, false, false);
                Plugin.Sounds?.PlayKill(false, false, false, combo);
                break;
            case 1:
                TriggerHitmarker(true, false, true);
                TriggerKillSkull(KillIconType.Headshot, combo, false, false);
                Plugin.Sounds?.PlayKill(true, false, false, combo);
                break;
            case 2:
                TriggerHitmarker(true, false, true);
                TriggerKillSkull(KillIconType.Headshot, combo, false, false);
                Plugin.Sounds?.PlayKill(true, false, false, combo);
                break;
            case 3:
                TriggerHitmarker(true, false, true);
                TriggerKillSkull(KillIconType.Boss, combo, true, false);
                Plugin.Sounds?.PlayKill(true, true, false, combo);
                break;
        }
    }

    [HideFromIl2Cpp]
    private void UpdateHitmarker(float dt)
    {
        if (_hitmarkerRect == null || _hitmarkerImage == null || _hitmarkerGo == null)
        {
            _hitActive = false;
            return;
        }

        _hitAge += dt;
        if (_hitAge >= _hitDuration)
        {
            _hitActive = false;
            _hitmarkerGo.SetActive(false);
            return;
        }

        float t = _hitAge / _hitDuration;
        float popT = t < 0.35f ? (t / 0.35f) : 1f;
        float invPop = 1f - popT;
        float easeOut = 1f - invPop * invPop;
        float scale = (_hitStartScale + (_hitEndScale - _hitStartScale) * easeOut) * _hitmarkerScale;
        _hitmarkerRect.localScale = new Vector3(scale, scale, 1f);

        float alpha = t < 0.45f ? 1f : (1f - (t - 0.45f) / 0.55f);
        var c = _hitColor;
        c.a *= alpha < 0f ? 0f : (alpha > 1f ? 1f : alpha);
        _hitmarkerImage.color = c;
    }

    [HideFromIl2Cpp]
    private void UpdateSkulls(float dt)
    {
        const float slamDuration = 0.13f;
        const float fadeDuration = 0.42f;
        const float glowDur = 0.32f;

        float baseScale = _skullScale;
        float baseY = _skullOffsetY;
        float lerpFactor = dt * 16f;
        if (lerpFactor > 1f) lerpFactor = 1f;

        bool removedAny = false;
        for (int i = _activeOrder.Count - 1; i >= 0; i--)
        {
            var s = _activeOrder[i];
            s.Age += dt;

            float totalLife = s.HoldDuration + fadeDuration;
            if (s.Age >= totalLife)
            {
                s.Active = false;
                s.Root.SetActive(false);
                _activeOrder.RemoveAt(i);
                removedAny = true;
                continue;
            }

            // Skip IL2CPP transform/color updates completely while skull is stationary in its hold phase
            if (s.SettledInHold && s.Age < s.HoldDuration)
                continue;

            bool isSliding = MathF.Abs(s.CurrentX - s.TargetX) > 0.1f;
            if (isSliding)
            {
                s.CurrentX += (s.TargetX - s.CurrentX) * lerpFactor;
            }
            else
            {
                s.CurrentX = s.TargetX;
            }

            float scale;
            float iconAlpha = 1f;
            float yOffset = 0f;

            if (s.Age < slamDuration)
            {
                float p = s.Age / slamDuration;
                float inv = 1f - p;
                float ease = 1f - inv * inv * inv;
                scale = (1.90f - 0.90f * ease) * baseScale;
                iconAlpha = p * 3.0f;
                if (iconAlpha > 1f) iconAlpha = 1f;
            }
            else if (s.Age < s.HoldDuration)
            {
                scale = baseScale;
            }
            else
            {
                float fp = (s.Age - s.HoldDuration) / fadeDuration;
                iconAlpha = 1f - fp;
                if (iconAlpha < 0f) iconAlpha = 0f;
                scale = (1.0f - 0.12f * fp) * baseScale;
                yOffset = -18f * fp;
            }

            s.Rect.anchoredPosition = new Vector2(s.CurrentX, baseY + yOffset);
            s.Rect.localScale = new Vector3(scale, scale, 1f);
            s.Icon.color = iconAlpha >= 0.999f ? ColorOpaqueWhite : new Color(1f, 1f, 1f, iconAlpha);

            if (s.Age < glowDur)
            {
                float gp = s.Age / glowDur;
                float gScale = 0.65f + 0.90f * gp;
                s.GlowRect.localScale = new Vector3(gScale, gScale, 1f);
                var gc = s.GlowColor;
                float invGp = 1f - gp;
                gc.a *= invGp * invGp;
                s.Glow.color = gc;
            }
            else if (!s.GlowHidden)
            {
                s.Glow.color = ColorTransparentWhite;
                s.GlowHidden = true;
            }

            if (!isSliding && s.GlowHidden && s.Age >= slamDuration && s.Age < s.HoldDuration)
            {
                s.SettledInHold = true;
            }
        }

        if (removedAny && _activeOrder.Count > 0)
        {
            RecalculateSkullTargets(snapNewest: false);
        }
    }
}
