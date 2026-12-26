# Changelog

## 1.0.3
- Fixed white square appearing at screen center on hit after level transitions (`Resources.UnloadUnusedAssets()` was unloading runtime `Texture2D` icons because they lacked `HideFlags.HideAndDontSave`).
- Added automatic texture recovery check before rendering hitmarkers and kill skulls.
- Moved `SettingChanged` event subscriptions out of the IL2CPP `MonoBehaviour` to eliminate Il2CppInterop startup warnings.

## 1.0.2
- Fixed duplicate kill skulls (two skulls popping for a single enemy kill), especially when playing with `KillIndicatorFix` / `DamageSync` or in multiplayer.
- Unified all kill triggers exclusively through `CrosshairGuiLayer.ShowDeathIndicator` with enemy-ID and spatial deduplication, while matching recent limb hits for accurate Headshot / MiniBoss / Boss classification.

## 1.0.1
- Adjusted default audio volumes (`MasterVolume`, `HitVolume`, `KillVolume`) to `0.4` (40%).
- Adjusted default icon scales (`SkullScale`, `HitmarkerScale`) to `0.6` (60%).
- Performance optimizations:
  - `WaveOutMixer` now sleeps at ~0% CPU when idle and wakes on demand via `AutoResetEvent`, with cached `WAVEHDR` field offset and value-type voices.
  - `BFVHudController` disables the overlay `Canvas` when idle, caches config entries, uploads textures with `markNonReadable: true` to free CPU RAM, and skips redundant IL2CPP transform/color updates during the skull hold phase.
  - `CombatHooks` kill deduplication now uses a fixed 32-slot zero-allocation ring buffer.

## 1.0.0
- Initial release.
- Added Battlefield V style crosshair hitmarkers (normal, weakspot, armor, kill).
- Added Battlefield V multi-kill skull chain (normal skull, orange headshot skull, crimson boss gear) with glow burst and slide-in animation.
- Added built-in low-latency polyphonic `winmm.dll` PCM audio mixer with 38 authentic Battlefield V hit/kill sound effects and rising headshot combo chime sequence.
- Default audio volumes set to `0.5` (50%) across Master, Hit, and Kill channels.
- Added BepInEx configuration file and `F8` in-game preview hotkey.
