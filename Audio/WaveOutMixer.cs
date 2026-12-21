using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace GTFO.BFVKillFeedback.Audio;

/// <summary>
/// Lightweight, zero-dependency low-latency polyphonic PCM audio mixer using Windows winmm.dll (waveOut).
/// Works independently of Unity's disabled FMOD engine and GTFO's Wwise audio engine.
/// Output format: 48000 Hz, 2 channels (stereo), 16-bit PCM.
/// </summary>
public sealed class WaveOutMixer : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    private const int BitsPerSample = 16;
    private const int BlockFrames = 512; // ~10.67 ms per block
    private const int BlockSamples = BlockFrames * Channels;
    private const int BlockBytes = BlockSamples * sizeof(short);
    private const int BufferCount = 4;
    private const int MaxVoices = 24;

    private const uint WAVE_MAPPER = 0xFFFFFFFF;
    private const uint CALLBACK_NULL = 0x00000000;
    private const uint WHDR_DONE = 0x00000001;
    private const ushort WAVE_FORMAT_PCM = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutOpen(out IntPtr hWaveOut, uint uDeviceID, ref WAVEFORMATEX lpFormat, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);

    [DllImport("winmm.dll")]
    private static extern uint waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll")]
    private static extern uint waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll")]
    private static extern uint waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll")]
    private static extern uint waveOutReset(IntPtr hWaveOut);

    [DllImport("winmm.dll")]
    private static extern uint waveOutClose(IntPtr hWaveOut);

    private sealed class Voice
    {
        public float[] Samples = Array.Empty<float>();
        public int Position;
        public float Volume;
    }

    private sealed class AudioBuffer : IDisposable
    {
        public readonly short[] Data;
        public readonly GCHandle DataHandle;
        public readonly IntPtr HeaderPtr;

        public AudioBuffer()
        {
            Data = new short[BlockSamples];
            DataHandle = GCHandle.Alloc(Data, GCHandleType.Pinned);
            HeaderPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>());
            var hdr = new WAVEHDR
            {
                lpData = DataHandle.AddrOfPinnedObject(),
                dwBufferLength = (uint)BlockBytes,
                dwFlags = WHDR_DONE
            };
            Marshal.StructureToPtr(hdr, HeaderPtr, false);
        }

        public bool IsDone
        {
            get
            {
                uint flags = (uint)Marshal.ReadInt32(HeaderPtr, (int)Marshal.OffsetOf<WAVEHDR>(nameof(WAVEHDR.dwFlags)));
                return (flags & WHDR_DONE) != 0;
            }
        }

        public void Dispose()
        {
            if (DataHandle.IsAllocated) DataHandle.Free();
            if (HeaderPtr != IntPtr.Zero) Marshal.FreeHGlobal(HeaderPtr);
        }
    }

    private IntPtr _hWaveOut;
    private readonly AudioBuffer[] _buffers = new AudioBuffer[BufferCount];
    private readonly List<Voice> _voices = new(MaxVoices);
    private readonly object _voiceLock = new();
    private readonly float[] _mixBuffer = new float[BlockSamples];
    private Thread? _mixerThread;
    private volatile bool _running;
    private bool _disposed;

    public bool IsInitialized { get; private set; }

    public bool Start()
    {
        var fmt = new WAVEFORMATEX
        {
            wFormatTag = WAVE_FORMAT_PCM,
            nChannels = Channels,
            nSamplesPerSec = SampleRate,
            wBitsPerSample = BitsPerSample,
            nBlockAlign = (ushort)(Channels * BitsPerSample / 8),
            nAvgBytesPerSec = SampleRate * Channels * BitsPerSample / 8,
            cbSize = 0
        };

        uint res = waveOutOpen(out _hWaveOut, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL);
        if (res != 0 || _hWaveOut == IntPtr.Zero)
        {
            Plugin.Log.LogError($"[WaveOutMixer] waveOutOpen failed with code {res}.");
            return false;
        }

        uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
        for (int i = 0; i < BufferCount; i++)
        {
            _buffers[i] = new AudioBuffer();
            waveOutPrepareHeader(_hWaveOut, _buffers[i].HeaderPtr, hdrSize);
            // Prime with silence so waveOut sets WHDR_DONE as each block finishes
            waveOutWrite(_hWaveOut, _buffers[i].HeaderPtr, hdrSize);
        }

        _running = true;
        IsInitialized = true;
        _mixerThread = new Thread(MixerLoop)
        {
            Name = "BFV_WaveOutMixer",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };
        _mixerThread.Start();
        return true;
    }

    public void PlayOneShot(float[] interleavedStereo48k, float volume)
    {
        if (!IsInitialized || interleavedStereo48k.Length == 0 || volume <= 0.001f)
            return;

        lock (_voiceLock)
        {
            if (_voices.Count >= MaxVoices)
            {
                _voices.RemoveAt(0);
            }
            _voices.Add(new Voice
            {
                Samples = interleavedStereo48k,
                Position = 0,
                Volume = volume
            });
        }
    }

    private void MixerLoop()
    {
        uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();

        while (_running)
        {
            bool submittedAny = false;

            for (int i = 0; i < BufferCount; i++)
            {
                var buf = _buffers[i];
                if (!buf.IsDone)
                    continue;

                FillMixBuffer(buf.Data);
                waveOutWrite(_hWaveOut, buf.HeaderPtr, hdrSize);
                submittedAny = true;
            }

            if (!submittedAny)
            {
                Thread.Sleep(4);
            }
        }
    }

    private void FillMixBuffer(short[] output)
    {
        Array.Clear(_mixBuffer, 0, _mixBuffer.Length);

        bool hasAudio = false;
        lock (_voiceLock)
        {
            for (int v = _voices.Count - 1; v >= 0; v--)
            {
                var voice = _voices[v];
                int remaining = voice.Samples.Length - voice.Position;
                int count = remaining < BlockSamples ? remaining : BlockSamples;
                float vol = voice.Volume;
                int pos = voice.Position;
                float[] src = voice.Samples;

                for (int i = 0; i < count; i++)
                {
                    _mixBuffer[i] += src[pos + i] * vol;
                }

                voice.Position += count;
                hasAudio = true;

                if (voice.Position >= voice.Samples.Length)
                {
                    _voices.RemoveAt(v);
                }
            }
        }

        if (!hasAudio)
        {
            Array.Clear(output, 0, output.Length);
            return;
        }

        for (int i = 0; i < BlockSamples; i++)
        {
            float s = _mixBuffer[i];
            // Soft clip to prevent harsh digital distortion during intense multi-kills
            if (s > 0.95f || s < -0.95f)
            {
                s = MathF.Tanh(s);
            }
            int sample = (int)(s * 32767f);
            if (sample > short.MaxValue) sample = short.MaxValue;
            else if (sample < short.MinValue) sample = short.MinValue;
            output[i] = (short)sample;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _running = false;
        IsInitialized = false;

        try { _mixerThread?.Join(250); } catch { /* ignore */ }

        if (_hWaveOut != IntPtr.Zero)
        {
            waveOutReset(_hWaveOut);
            uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
            for (int i = 0; i < BufferCount; i++)
            {
                if (_buffers[i] != null)
                {
                    waveOutUnprepareHeader(_hWaveOut, _buffers[i].HeaderPtr, hdrSize);
                    _buffers[i].Dispose();
                }
            }
            waveOutClose(_hWaveOut);
            _hWaveOut = IntPtr.Zero;
        }
    }
}
