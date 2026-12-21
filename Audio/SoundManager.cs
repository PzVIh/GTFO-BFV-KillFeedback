using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GTFO.BFVKillFeedback.Config;

namespace GTFO.BFVKillFeedback.Audio;

public enum SoundCategory
{
    HitNormal,
    HitWeakspot,
    HitArmor,
    KillNormal,
    KillHeadshot,
    KillMiniBoss,
    KillBoss
}

public sealed class SoundManager : IDisposable
{
    private readonly WaveOutMixer _mixer = new();
    private readonly Dictionary<SoundCategory, List<float[]>> _clips = new();
    private readonly Random _rng = new();

    private long _lastHitTickMs;
    private const long MinHitSoundIntervalMs = 28;

    public void Initialize(string soundsRootDir)
    {
        if (!_mixer.Start())
        {
            Plugin.Log.LogWarning("[SoundManager] Failed to initialize WaveOutMixer; audio disabled.");
            return;
        }

        foreach (SoundCategory cat in Enum.GetValues<SoundCategory>())
        {
            _clips[cat] = new List<float[]>();
            string dir = Path.Combine(soundsRootDir, cat.ToString());
            if (!Directory.Exists(dir))
            {
                Plugin.Log.LogWarning($"[SoundManager] Missing sound directory: {dir}");
                continue;
            }

            // Sort naturally so headkill_0 .. headkill_9 stay in rising pitch order!
            var files = Directory.GetFiles(dir, "*.wav", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (var file in files)
            {
                try
                {
                    var pcm = LoadWavAsStereo48k(file);
                    if (pcm != null && pcm.Length > 0)
                    {
                        _clips[cat].Add(pcm);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"[SoundManager] Failed to load '{Path.GetFileName(file)}': {ex.Message}");
                }
            }

            Plugin.Log.LogInfo($"[SoundManager] Loaded {_clips[cat].Count} clip(s) for {cat}.");
        }
    }

    public void PlayHit(bool isWeakspot, bool isArmor)
    {
        if (!PluginConfig.EnableSound.Value || !_mixer.IsInitialized)
            return;

        long now = Environment.TickCount64;
        if (now - _lastHitTickMs < MinHitSoundIntervalMs)
            return;
        _lastHitTickMs = now;

        float vol = PluginConfig.MasterVolume.Value * PluginConfig.HitVolume.Value;
        SoundCategory cat = isArmor
            ? SoundCategory.HitArmor
            : (isWeakspot ? SoundCategory.HitWeakspot : SoundCategory.HitNormal);

        PlayRandom(cat, vol);
    }

    public void PlayKill(bool isHeadshot, bool isBoss, bool isMiniBoss, int comboStreak)
    {
        if (!PluginConfig.EnableSound.Value || !_mixer.IsInitialized)
            return;

        float vol = PluginConfig.MasterVolume.Value * PluginConfig.KillVolume.Value;

        if (isBoss)
        {
            PlayRandom(SoundCategory.KillBoss, vol);
            if (isHeadshot)
            {
                PlayHeadshotChime(comboStreak, vol * 0.85f);
            }
            return;
        }

        if (isMiniBoss)
        {
            PlayRandom(SoundCategory.KillMiniBoss, vol * 0.95f);
            if (isHeadshot)
            {
                PlayHeadshotChime(comboStreak, vol * 0.85f);
            }
            return;
        }

        if (isHeadshot)
        {
            PlayHeadshotChime(comboStreak, vol);
        }
        else
        {
            PlayRandom(SoundCategory.KillNormal, vol);
        }
    }

    private void PlayHeadshotChime(int comboStreak, float volume)
    {
        if (!_clips.TryGetValue(SoundCategory.KillHeadshot, out var list) || list.Count == 0)
        {
            PlayRandom(SoundCategory.KillNormal, volume);
            return;
        }

        int index;
        if (PluginConfig.EnableHeadshotComboSequence.Value)
        {
            // 1st kill -> index 0, 2nd -> 1, ..., clamped to list.Count - 1
            index = Math.Clamp(comboStreak - 1, 0, list.Count - 1);
        }
        else
        {
            index = _rng.Next(list.Count);
        }

        _mixer.PlayOneShot(list[index], volume);
    }

    private void PlayRandom(SoundCategory category, float volume)
    {
        if (!_clips.TryGetValue(category, out var list) || list.Count == 0)
            return;

        int idx = list.Count == 1 ? 0 : _rng.Next(list.Count);
        _mixer.PlayOneShot(list[idx], volume);
    }

    /// <summary>
    /// Parses a standard RIFF WAV file (PCM 8/16/24-bit or IEEE Float 32-bit, mono or stereo, any sample rate)
    /// and converts it to interleaved 48000 Hz stereo float[] in [-1, 1].
    /// </summary>
    private static float[]? LoadWavAsStereo48k(string path)
    {
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);

        if (fs.Length < 44) return null;
        string riff = Encoding.ASCII.GetString(br.ReadBytes(4));
        if (riff != "RIFF") return null;
        br.ReadInt32(); // file size
        string wave = Encoding.ASCII.GetString(br.ReadBytes(4));
        if (wave != "WAVE") return null;

        ushort audioFormat = 0;
        ushort channels = 0;
        int sampleRate = 0;
        ushort bitsPerSample = 0;
        byte[]? rawData = null;

        while (fs.Position + 8 <= fs.Length)
        {
            string chunkId = Encoding.ASCII.GetString(br.ReadBytes(4));
            int chunkSize = br.ReadInt32();
            if (chunkSize < 0 || fs.Position + chunkSize > fs.Length)
                break;

            if (chunkId == "fmt ")
            {
                long start = fs.Position;
                audioFormat = br.ReadUInt16();
                channels = br.ReadUInt16();
                sampleRate = br.ReadInt32();
                br.ReadInt32(); // byteRate
                br.ReadUInt16(); // blockAlign
                bitsPerSample = br.ReadUInt16();
                fs.Position = start + chunkSize;
            }
            else if (chunkId == "data")
            {
                rawData = br.ReadBytes(chunkSize);
            }
            else
            {
                fs.Position += chunkSize;
            }

            if ((chunkSize & 1) == 1 && fs.Position < fs.Length)
                fs.Position++;
        }

        if (rawData == null || channels == 0 || sampleRate <= 0 || bitsPerSample == 0)
            return null;

        int bytesPerSample = bitsPerSample / 8;
        int totalSamples = rawData.Length / bytesPerSample;
        int frameCount = totalSamples / channels;
        if (frameCount <= 0) return null;

        // Decode to interleaved stereo float[] at source sample rate
        float[] stereo = new float[frameCount * 2];
        int offset = 0;
        for (int f = 0; f < frameCount; f++)
        {
            float left = ReadSample(rawData, ref offset, audioFormat, bitsPerSample);
            float right = channels >= 2 ? ReadSample(rawData, ref offset, audioFormat, bitsPerSample) : left;
            // Skip any extra channels (>2)
            for (int extra = 2; extra < channels; extra++)
            {
                ReadSample(rawData, ref offset, audioFormat, bitsPerSample);
            }
            stereo[f * 2] = left;
            stereo[f * 2 + 1] = right;
        }

        if (sampleRate == WaveOutMixer.SampleRate)
            return stereo;

        // Linear resample to 48000 Hz
        double ratio = (double)sampleRate / WaveOutMixer.SampleRate;
        int outFrames = (int)Math.Ceiling(frameCount / ratio);
        float[] resampled = new float[outFrames * 2];
        for (int i = 0; i < outFrames; i++)
        {
            double srcPos = i * ratio;
            int idx0 = (int)srcPos;
            int idx1 = Math.Min(idx0 + 1, frameCount - 1);
            float frac = (float)(srcPos - idx0);

            resampled[i * 2] = stereo[idx0 * 2] * (1f - frac) + stereo[idx1 * 2] * frac;
            resampled[i * 2 + 1] = stereo[idx0 * 2 + 1] * (1f - frac) + stereo[idx1 * 2 + 1] * frac;
        }

        return resampled;
    }

    private static float ReadSample(byte[] buf, ref int offset, ushort audioFormat, ushort bitsPerSample)
    {
        if (audioFormat == 3 && bitsPerSample == 32)
        {
            float v = BitConverter.ToSingle(buf, offset);
            offset += 4;
            return v;
        }

        switch (bitsPerSample)
        {
            case 8:
                {
                    float v = (buf[offset] - 128) / 128f;
                    offset += 1;
                    return v;
                }
            case 16:
                {
                    short s = BitConverter.ToInt16(buf, offset);
                    offset += 2;
                    return s / 32768f;
                }
            case 24:
                {
                    int v = buf[offset] | (buf[offset + 1] << 8) | (buf[offset + 2] << 16);
                    if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
                    offset += 3;
                    return v / 8388608f;
                }
            case 32:
                {
                    int v = BitConverter.ToInt32(buf, offset);
                    offset += 4;
                    return v / 2147483648f;
                }
            default:
                offset += bitsPerSample / 8;
                return 0f;
        }
    }

    public void Dispose()
    {
        _mixer.Dispose();
    }
}
