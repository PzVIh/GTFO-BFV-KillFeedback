# GTFO - Battlefield V Kill & Hit Feedback

Battlefield V style crosshair hitmarkers, animated multi-kill skull chains, and authentic BFV hit/kill sound effects for **GTFO** (BepInEx 6 IL2CPP).

为 **GTFO** 添加《战地 5》风格的准星命中反馈、多杀骷髅连杀特效以及原版战地 5 命中/击杀音效。

---

## Features / 功能特性

### Visual Feedback / 视觉反馈
- **BFV Center Hitmarker**: Crisp diagonal crosshair hitmarker with color-coded pop animations:
  - White: Normal hit / 普通命中
  - Gold / Orange: Weakspot / headshot hit / 弱点命中
  - Steel Blue: Armor / blocked hit / 护甲（无伤）命中
  - Crimson Red: Kill shot / 击杀反馈
- **BFV Multi-Kill Skull Chain**: Iconic BFV kill skulls appear below the crosshair with radial glow bursts and smooth horizontal slide-in chaining (up to 6 visible at once):
  - White Skull: Normal enemy kill / 普通敌人击杀
  - Orange Lightning Skull: Weakspot / headshot kill / 弱点/爆头击杀
  - Crimson Gear: MiniBoss / Scout / Boss elimination / 精英/侦察兵/Boss 击杀

### Audio Engine / 音效系统
- Built-in low-latency polyphonic PCM audio mixer (`winmm.dll` / 48kHz stereo, up to 24 simultaneous voices) that runs independently of GTFO's Wwise engine with zero extra native DLL dependencies.
- Authentic Battlefield V sound effects:
  - Normal hit, weakspot hit, and armor hit variations
  - Normal kill sound
  - **Rising-pitch headshot multi-kill chime sequence** (`headkill_0` → `headkill_9`)
  - MiniBoss / Scout kill sound & Boss elimination sound

### Customization / 配置项
Launch the game once to generate `BepInEx/config/com.bfv.gtfo.killfeedback.cfg`:
- **[Audio]**: `EnableSound`, `MasterVolume` (default `0.4`), `HitVolume` (default `0.4`), `KillVolume` (default `0.4`), `EnableHeadshotComboSequence`
- **[Visuals]**: `EnableVisuals`, `EnableHitmarker`, `EnableKillSkulls`, `SkullScale` (default `0.6`), `HitmarkerScale` (default `0.6`), `SkullOffsetY`, `ComboWindowSeconds`, `SkullHoldSeconds`
- **[Vanilla]**: `HideVanillaHitIndicator`, `HideVanillaDeathIndicator`
- **[Debug]**: `PreviewHotkey` (default `F8` — press in lobby or level to preview kill skulls & sounds; set to `None` to disable)

---

## Installation / 安装方式

### r2modman / Thunderstore Mod Manager (Recommended)
Install directly from Thunderstore or import the release `.zip` via `Settings -> Import local mod`.

### Manual Installation / 手动安装
1. Install **BepInExPack_GTFO** (BepInEx 6 IL2CPP).
2. Extract `GTFO.BFVKillFeedback` into `BepInEx/plugins/GTFO.BFVKillFeedback/` so that `GTFO.BFVKillFeedback.dll` and `Assets/` sit side by side.

---

## Building from Source / 源码编译
```powershell
dotnet build GTFO.BFVKillFeedback.csproj -c Release -p:BepInExDir="PATH\TO\YOUR\BepInEx"
```

---

## Credits & Disclaimer / 素材来源与声明
- **Audio & Visual Style / 音效与视觉风格**：All hit/kill sound effects and kill-feedback UI aesthetics originate from **Battlefield V (《战地风云 5》)** © Electronic Arts Inc. / DICE.
- **Icon Assets Reference / 图标素材参考**：Kill skull & boss elimination icons are adapted from the Helldivers 2 mod *BFV Hit and Kill Feedback (战地命中与击杀反馈 v2.6.0)*.
- **Disclaimer / 免责声明**：This is an unofficial, non-commercial fan-made mod for GTFO. All original audio and visual trademarks belong to their respective owners (EA / DICE & 10 Chambers). If there are any copyright concerns, please open an issue for prompt removal.

