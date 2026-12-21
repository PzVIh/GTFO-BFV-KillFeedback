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

    private sealed class SkullSlot
    {
        public GameObject Root = null!;
        public RectTransform Rect = null!;
        public RawImage Icon = null!;
        public RawImage Glow = null!;
        public RectTransform GlowRect = null!;

        public bool Active;
        public float Age;
        public float HoldDuration;
        public float TargetX;
        public float CurrentX;
        public Color GlowColor;
    }

    private Canvas? _canvas;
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

    // Combo tracking (shared with SoundManager via Plugin)
    private int _comboCount;
    private float _lastKillTime = -999f;

    private bool _initialized;
    private string _iconsDir = string.Empty;
    private int _previewCycle;

    [HideFromIl2Cpp]
    public void Setup(string iconsDir)
    {
        _iconsDir = iconsDir;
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

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // 1. Center Crosshair Hitmarker
        var hmGo = new GameObject("BFV_Hitmarker");
        hmGo.transform.SetParent(canvasGo.transform, false);
        _hitmarkerRect = hmGo.AddComponent<RectTransform>();
        _hitmarkerRect.anchorMin = new Vector2(0.5f, 0.5f);
        _hitmarkerRect.anchorMax = new Vector2(0.5f, 0.5f);
        _hitmarkerRect.pivot = new Vector2(0.5f, 0.5f);
        _hitmarkerRect.anchoredPosition = Vector2.zero;
        _hitmarkerRect.sizeDelta = new Vector2(HitmarkerBaseSize, HitmarkerBaseSize);

        _hitmarkerImage = hmGo.AddComponent<RawImage>();
        _hitmarkerImage.raycastTarget = false;
        _hitmarkerImage.texture = _texHitmarker;
        _hitmarkerImage.color = new Color(1f, 1f, 1f, 0f);
        hmGo.SetActive(false);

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

            // Radial glow behind the skull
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
            glowImg.color = new Color(1f, 1f, 1f, 0f);

            // Crisp BFV skull icon on top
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
            iconImg.color = Color.white;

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
    private static Texture2D? LoadTexture(string path)
    {
        if (!File.Exists(path))
        {
            Plugin.Log.LogWarning($"[BFVHudController] Texture not found: {path}");
            return null;
        }

        byte[] bytes = File.ReadAllBytes(path);
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        ImageConversion.LoadImage(tex, bytes, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        DontDestroyOnLoad(tex);
        return tex;
    }

    [HideFromIl2Cpp]
    public int RegisterKillCombo()
    {
        float now = Time.unscaledTime;
        if (now - _lastKillTime <= PluginConfig.ComboWindowSeconds.Value)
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
        if (!PluginConfig.EnableVisuals.Value || !PluginConfig.EnableHitmarker.Value)
            return;
        if (_hitmarkerImage == null || _hitmarkerRect == null)
            return;

        _hitActive = true;
        _hitAge = 0f;

        if (isKill)
        {
            _hitmarkerImage.texture = _texHitmarkerKill != null ? _texHitmarkerKill : _texHitmarker;
            _hitColor = new Color(1.0f, 0.16f, 0.16f, 1f); // BFV Crimson Kill Hitmarker
            _hitStartScale = 1.60f;
            _hitEndScale = 1.12f;
            _hitDuration = 0.28f;
        }
        else if (isArmor)
        {
            _hitmarkerImage.texture = _texHitmarker;
            _hitColor = new Color(0.55f, 0.76f, 0.96f, 0.95f); // Steel Blue Armor Clink
            _hitStartScale = 1.18f;
            _hitEndScale = 0.92f;
            _hitDuration = 0.18f;
        }
        else if (isWeakspot)
        {
            _hitmarkerImage.texture = _texHitmarker;
            _hitColor = new Color(1.0f, 0.72f, 0.08f, 1f); // BFV Orange/Gold Weakspot
            _hitStartScale = 1.42f;
            _hitEndScale = 1.02f;
            _hitDuration = 0.22f;
        }
        else
        {
            _hitmarkerImage.texture = _texHitmarker;
            _hitColor = new Color(1f, 1f, 1f, 0.95f); // Crisp White Normal Hit
            _hitStartScale = 1.28f;
            _hitEndScale = 0.96f;
            _hitDuration = 0.19f;
        }

        _hitmarkerImage.color = _hitColor;
        _hitmarkerRect.gameObject.SetActive(true);
    }

    [HideFromIl2Cpp]
    public void TriggerKillSkull(KillIconType iconType, int comboStreak, bool isBoss, bool isMiniBoss)
    {
        if (!PluginConfig.EnableVisuals.Value)
            return;

        if (PluginConfig.EnableKillSkulls.Value)
        {
            // Find an inactive slot, or recycle the oldest active skull if row is full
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

            if (slot != null)
            {
                slot.Active = true;
                slot.Age = 0f;
                slot.HoldDuration = PluginConfig.SkullHoldSeconds.Value;

                // Refresh hold timers on existing combo skulls slightly so the BFV chain stays together
                foreach (var existing in _activeOrder)
                {
                    if (existing.Age < existing.HoldDuration)
                    {
                        existing.HoldDuration = Math.Max(existing.HoldDuration, existing.Age + 1.35f);
                    }
                }

                switch (iconType)
                {
                    case KillIconType.Boss:
                        slot.Icon.texture = _texSkullBoss != null ? _texSkullBoss : _texSkullNormal;
                        slot.GlowColor = new Color(0.92f, 0.14f, 0.14f, 0.85f);
                        break;
                    case KillIconType.Headshot:
                        slot.Icon.texture = _texSkullHeadshot != null ? _texSkullHeadshot : _texSkullNormal;
                        slot.GlowColor = new Color(1.0f, 0.56f, 0.05f, 0.85f);
                        break;
                    default:
                        slot.Icon.texture = _texSkullNormal;
                        slot.GlowColor = new Color(1.0f, 1.0f, 1.0f, 0.65f);
                        break;
                }

                _activeOrder.Add(slot);
                RecalculateSkullTargets(snapNewest: true);
                slot.Root.SetActive(true);
            }
        }
    }

    [HideFromIl2Cpp]
    private void RecalculateSkullTargets(bool snapNewest)
    {
        int count = _activeOrder.Count;
        if (count == 0) return;

        float spacing = SkullSpacing * PluginConfig.SkullScale.Value;
        float totalWidth = (count - 1) * spacing;
        float startX = -totalWidth * 0.5f;

        for (int i = 0; i < count; i++)
        {
            var s = _activeOrder[i];
            s.TargetX = startX + i * spacing;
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
        if (_hitmarkerRect != null) _hitmarkerRect.gameObject.SetActive(false);

        foreach (var s in _slots)
        {
            s.Active = false;
            s.Root.SetActive(false);
        }
        _activeOrder.Clear();
    }

    private void Update()
    {
        if (!_initialized)
        {
            EnsureInitialized();
            if (!_initialized) return;
        }

        // Optional preview hotkey (default F8) to test BFV effects immediately in lobby or level
        var previewKey = PluginConfig.PreviewHotkey.Value;
        if (previewKey != KeyCode.None && Input.GetKeyDown(previewKey))
        {
            RunPreviewStep();
        }

        float dt = Time.unscaledDeltaTime;
        if (dt <= 0f || dt > 0.25f) dt = 0.016f;

        UpdateHitmarker(dt);
        UpdateSkulls(dt);
    }

    [HideFromIl2Cpp]
    private void RunPreviewStep()
    {
        int step = _previewCycle++ % 4;
        int combo = RegisterKillCombo();
        switch (step)
        {
            case 0: // Normal kill
                TriggerHitmarker(false, false, true);
                TriggerKillSkull(KillIconType.Normal, combo, false, false);
                Plugin.Sounds?.PlayKill(false, false, false, combo);
                break;
            case 1: // Headshot kill
                TriggerHitmarker(true, false, true);
                TriggerKillSkull(KillIconType.Headshot, combo, false, false);
                Plugin.Sounds?.PlayKill(true, false, false, combo);
                break;
            case 2: // Headshot multi-kill
                TriggerHitmarker(true, false, true);
                TriggerKillSkull(KillIconType.Headshot, combo, false, false);
                Plugin.Sounds?.PlayKill(true, false, false, combo);
                break;
            case 3: // Boss kill
                TriggerHitmarker(true, false, true);
                TriggerKillSkull(KillIconType.Boss, combo, true, false);
                Plugin.Sounds?.PlayKill(true, true, false, combo);
                break;
        }
    }

    [HideFromIl2Cpp]
    private void UpdateHitmarker(float dt)
    {
        if (!_hitActive || _hitmarkerRect == null || _hitmarkerImage == null)
            return;

        _hitAge += dt;
        if (_hitAge >= _hitDuration)
        {
            _hitActive = false;
            _hitmarkerRect.gameObject.SetActive(false);
            return;
        }

        float t = _hitAge / _hitDuration;
        // Fast pop down in first 35% of duration
        float popT = Math.Min(1f, t / 0.35f);
        float easeOut = 1f - (1f - popT) * (1f - popT);
        float scale = Mathf.Lerp(_hitStartScale, _hitEndScale, easeOut) * PluginConfig.HitmarkerScale.Value;
        _hitmarkerRect.localScale = new Vector3(scale, scale, 1f);

        // Crisp hold then fade out in final 55%
        float alpha = t < 0.45f ? 1f : 1f - ((t - 0.45f) / 0.55f);
        var c = _hitColor;
        c.a *= Mathf.Clamp01(alpha);
        _hitmarkerImage.color = c;
    }

    [HideFromIl2Cpp]
    private void UpdateSkulls(float dt)
    {
        if (_activeOrder.Count == 0) return;

        const float slamDuration = 0.13f;
        const float fadeDuration = 0.42f;
        float baseScale = PluginConfig.SkullScale.Value;
        float baseY = PluginConfig.SkullOffsetY.Value;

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

            // Smooth horizontal slide when new skulls join the row
            s.CurrentX = Mathf.Lerp(s.CurrentX, s.TargetX, Math.Min(1f, dt * 16f));

            // Slam-in scale (1.9x -> 1.0x cubic ease-out)
            float scale;
            float iconAlpha = 1f;
            float yOffset = 0f;

            if (s.Age < slamDuration)
            {
                float p = s.Age / slamDuration;
                float ease = 1f - (1f - p) * (1f - p) * (1f - p);
                scale = Mathf.Lerp(1.90f, 1.0f, ease) * baseScale;
                iconAlpha = Mathf.Clamp01(p * 3.0f);
            }
            else if (s.Age < s.HoldDuration)
            {
                scale = baseScale;
            }
            else
            {
                float fp = (s.Age - s.HoldDuration) / fadeDuration;
                iconAlpha = Mathf.Clamp01(1f - fp);
                scale = Mathf.Lerp(1.0f, 0.88f, fp) * baseScale;
                yOffset = -18f * fp;
            }

            s.Rect.anchoredPosition = new Vector2(s.CurrentX, baseY + yOffset);
            s.Rect.localScale = new Vector3(scale, scale, 1f);
            s.Icon.color = new Color(1f, 1f, 1f, iconAlpha);

            // Radial glow burst during the first 0.32s
            const float glowDur = 0.32f;
            if (s.Age < glowDur)
            {
                float gp = s.Age / glowDur;
                float gScale = Mathf.Lerp(0.65f, 1.55f, gp);
                s.GlowRect.localScale = new Vector3(gScale, gScale, 1f);
                var gc = s.GlowColor;
                gc.a *= (1f - gp) * (1f - gp);
                s.Glow.color = gc;
            }
            else
            {
                s.Glow.color = new Color(1f, 1f, 1f, 0f);
            }
        }

        if (removedAny && _activeOrder.Count > 0)
        {
            RecalculateSkullTargets(snapNewest: false);
        }
    }
}
