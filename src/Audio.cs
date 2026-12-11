using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PoeChatNotifier
{
    /// <summary>A decoded sound: 16-bit PCM plus its format.</summary>
    public sealed class PcmSound
    {
        public byte[] Data;
        public int SampleRate;
        public int Channels;
        public int BitsPerSample;

        public int DurationMs
        {
            get
            {
                int block = Channels * (BitsPerSample / 8);
                if (block <= 0 || SampleRate <= 0) return 0;
                return (int)(1000L * (Data.Length / block) / SampleRate);
            }
        }

        /// <summary>Convert to 16-bit PCM (the only width waveOut is asked to play).</summary>
        public PcmSound ToPcm16()
        {
            if (BitsPerSample == 16) return this;

            if (BitsPerSample == 8)
            {
                // 8-bit WAV is unsigned; 16-bit is signed.
                int n = Data.Length;
                var dst = new byte[n * 2];
                for (int k = 0; k < n; k++)
                {
                    int v = (Data[k] - 128) << 8;
                    dst[k * 2] = (byte)(v & 0xFF);
                    dst[k * 2 + 1] = (byte)((v >> 8) & 0xFF);
                }
                return new PcmSound { Data = dst, SampleRate = SampleRate, Channels = Channels, BitsPerSample = 16 };
            }

            if (BitsPerSample == 32)
            {
                // Either 32-bit float or 32-bit int; float is by far the common case.
                int frames = Data.Length / 4;
                var dst = new byte[frames * 2];
                for (int k = 0; k < frames; k++)
                {
                    float f = BitConverter.ToSingle(Data, k * 4);
                    int v = (int)Math.Max(-32768, Math.Min(32767, f * 32767f));
                    dst[k * 2] = (byte)(v & 0xFF);
                    dst[k * 2 + 1] = (byte)((v >> 8) & 0xFF);
                }
                return new PcmSound { Data = dst, SampleRate = SampleRate, Channels = Channels, BitsPerSample = 16 };
            }

            return null; // unknown width: refuse rather than emit noise
        }
    }

    /// <summary>
    /// Sound path resolution (build.md §8.2).
    ///
    /// Resolve at PLAY time, in this order:
    ///   1. the rule's sound_path, relative paths resolved against the EXE directory (a shortcut
    ///      can set any working directory);
    ///   2. if that file does not exist → the bundled default;
    ///   3. bundled default = &lt;exe dir&gt;/default_sound.wav;
    ///   4. if neither exists → the system chime.
    /// Never go silent because a file was deleted — the fallback is deliberate.
    /// </summary>
    public static class SoundPaths
    {
        public const string DefaultSoundName = "default_sound.wav";

        public static string ExeDirectory
        {
            get
            {
                try
                {
                    var asm = System.Reflection.Assembly.GetEntryAssembly();
                    if (asm != null && !string.IsNullOrEmpty(asm.Location)) return Path.GetDirectoryName(asm.Location);
                }
                catch { }
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        public static string DefaultSoundFile()
        {
            return Path.Combine(ExeDirectory, DefaultSoundName);
        }

        public static string SystemChime()
        {
            string c = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                                    @"Media\Windows Notify System Generic.wav");
            if (File.Exists(c)) return c;
            c = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Media\chimes.wav");
            return File.Exists(c) ? c : null;
        }

        /// <summary>Resolve a rule sound (may be empty) to a file that exists, or null.</summary>
        public static string ResolvePlayable(string bundledDefaultPath, string rulePath)
        {
            if (!string.IsNullOrEmpty(rulePath))
            {
                string p = rulePath;
                if (!Path.IsPathRooted(p)) p = Path.Combine(ExeDirectory, p);
                if (File.Exists(p) && IsPlayable(p)) return p;
            }

            if (!string.IsNullOrEmpty(bundledDefaultPath) && File.Exists(bundledDefaultPath))
                return bundledDefaultPath;

            return SystemChime();
        }

        public static bool IsPlayable(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".wav" || ext == ".mp3";
        }

        /// <summary>
        /// A message to show at save time, or null when the path is fine.
        /// §8.3: .wav paths longer than 127 characters will not play on Windows.
        /// </summary>
        public static string ValidateForSave(string rulePath)
        {
            if (string.IsNullOrEmpty(rulePath)) return null;

            string p = rulePath;
            if (!Path.IsPathRooted(p)) p = Path.Combine(ExeDirectory, p);

            if (!File.Exists(p))
                return "Sound file not found:\n" + p + "\n\nIt will fall back to the bundled default.";

            if (Path.GetExtension(p).ToLowerInvariant() == ".wav" && p.Length > 127)
                return "WAV paths longer than 127 characters will not play on Windows.\n" +
                       "Convert it to .mp3 or move it somewhere with a shorter path.\n\n" + p;

            return null;
        }
    }

    /// <summary>
    /// Plays WAV (and decoded MP3) through winmm waveOut with per-sound volume.
    ///
    /// Why not SoundPlayer: it cannot set volume per sound (§8.3 requires per-sound volume) and it
    /// cuts off the previous sound. Why not a NuGet audio library: zero external dependencies.
    /// waveOut ships with Windows and is stable.
    ///
    /// §8.3 warning honoured: there is NO "stop everything and wait" call anywhere on the play
    /// path. The Rust original was bitten by rodio's Player::clear() blocking the audio worker and
    /// swallowing subsequent sounds.
    /// </summary>
    public sealed class AudioEngine : IDisposable
    {
        private sealed class CachedSound
        {
            public PcmSound Pcm;
            public long SourceSize;
            public DateTime SourceWriteTime;
        }

        private readonly Dictionary<string, CachedSound> _cache = new Dictionary<string, CachedSound>(StringComparer.OrdinalIgnoreCase);
        private readonly List<WaveChannel> _active = new List<WaveChannel>();
        private readonly object _sync = new object();
        private int _disposed;

        /// <summary>Small stagger so two identical chimes do not start sample-aligned.</summary>
        private const int OverlapStaggerMs = 12;
        private const int MaxVoices = 12;

        public string LastError { get; private set; }

        public void Shutdown()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            List<WaveChannel> snapshot;
            lock (_sync)
            {
                snapshot = new List<WaveChannel>(_active);
                _active.Clear();
            }
            foreach (var c in snapshot)
            {
                try { c.Stop(); } catch { }
            }
        }

        public void Dispose() { Shutdown(); }

        /// <summary>Play a wav/mp3 at 0..100 volume. Never throws.</summary>
        public void Play(string path, int volume)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                PcmSound pcm = LoadPcm(path);
                if (pcm == null)
                {
                    LastError = "could not decode " + path;
                    return;
                }
                PlayPcm(pcm, AppConfig.Clamp(volume, 0, 100));
            }
            catch (Exception ex)
            {
                LastError = path + ": " + ex.Message;
            }
        }

        private void PlayPcm(PcmSound pcm, int volume)
        {
            bool stagger;
            lock (_sync)
            {
                if (_disposed != 0) return;
                ReapLocked();
                stagger = _active.Count > 0;
            }

            // Stagger OUTSIDE the lock: two identical chimes started on the same sample cancel each
            // other out and read as quieter than one. The caller is the dedicated audio thread, so
            // a 12 ms pause here delays nothing else.
            if (stagger)
            {
                try { Thread.Sleep(OverlapStaggerMs); } catch { }
            }

            var ch = new WaveChannel(pcm, volume);

            lock (_sync)
            {
                if (_disposed != 0) { ch.DisposeData(); return; }
                ReapLocked();
                while (_active.Count >= MaxVoices)
                {
                    try { _active[0].Stop(); } catch { }
                    _active.RemoveAt(0);
                }
                _active.Add(ch);
            }

            try { ch.Start(); }
            catch (Exception ex) { LastError = ex.Message; lock (_sync) { _active.Remove(ch); } ch.DisposeData(); }
        }

        private int _reapCounter;

        private void ReapLocked()
        {
            _reapCounter++;
            if (_active.Count == 0) return;
            // Reaping probes waveOutGetPosition, so do it every few plays rather than on each one.
            if (_reapCounter % 4 != 0 && _active.Count < MaxVoices) return;

            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (!_active[i].IsPlaying)
                {
                    try { _active[i].Stop(); } catch { }
                    _active.RemoveAt(i);
                }
            }
        }

        private PcmSound LoadPcm(string path)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return null;

            lock (_sync)
            {
                CachedSound hit;
                if (_cache.TryGetValue(path, out hit) &&
                    hit.SourceSize == fi.Length && hit.SourceWriteTime == fi.LastWriteTimeUtc)
                    return hit.Pcm;
            }

            PcmSound pcm;
            if (Path.GetExtension(path).ToLowerInvariant() == ".mp3")
            {
                pcm = Mp3Decoder.DecodeToPcm16(path);
            }
            else
            {
                pcm = WavFile.Read(path);
                if (pcm != null) pcm = pcm.ToPcm16();
            }
            if (pcm == null) return null;

            lock (_sync)
            {
                if (_cache.Count > 32) _cache.Clear();
                _cache[path] = new CachedSound
                {
                    Pcm = pcm,
                    SourceSize = fi.Length,
                    SourceWriteTime = fi.LastWriteTimeUtc
                };
            }
            return pcm;
        }
    }

    /// <summary>Minimal RIFF/WAVE reader.</summary>
    public static class WavFile
    {
        public static PcmSound Read(string path)
        {
            try
            {
                byte[] all = File.ReadAllBytes(path);
                if (all.Length < 44) return null;
                if (!(all[0] == 'R' && all[1] == 'I' && all[2] == 'F' && all[3] == 'F')) return null;
                if (!(all[8] == 'W' && all[9] == 'A' && all[10] == 'V' && all[11] == 'E')) return null;

                int pos = 12;
                int fmtTag = 0, channels = 0, bits = 0, rate = 0;
                byte[] data = null;

                while (pos + 8 <= all.Length)
                {
                    string id = new string(new[] { (char)all[pos], (char)all[pos + 1], (char)all[pos + 2], (char)all[pos + 3] });
                    int size = BitConverter.ToInt32(all, pos + 4);
                    int body = pos + 8;
                    if (size < 0 || body + size > all.Length) size = Math.Max(0, all.Length - body);

                    if (id == "fmt " && size >= 16)
                    {
                        fmtTag = BitConverter.ToUInt16(all, body);
                        channels = BitConverter.ToUInt16(all, body + 2);
                        rate = BitConverter.ToInt32(all, body + 4);
                        bits = BitConverter.ToUInt16(all, body + 14);
                        // WAVE_FORMAT_EXTENSIBLE: real format tag lives in the sub-format GUID.
                        if (fmtTag == 0xFFFE && size >= 26)
                        {
                            int sub = body + 24; // first 2 bytes of the SubFormat GUID
                            if (sub + 2 <= all.Length) fmtTag = BitConverter.ToUInt16(all, sub);
                        }
                    }
                    else if (id == "data")
                    {
                        data = new byte[size];
                        Buffer.BlockCopy(all, body, data, 0, size);
                    }

                    pos = body + size + (size & 1); // chunks are word-aligned
                }

                if (data == null || channels <= 0 || rate <= 0 || bits <= 0) return null;

                if (fmtTag == 3) bits = 32; // IEEE float
                else if (fmtTag != 1) return null; // not PCM/float: let the MP3 path handle it

                return new PcmSound { Data = data, SampleRate = rate, Channels = channels, BitsPerSample = bits };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Write 16-bit PCM to a canonical 44-byte-header WAV file.</summary>
        public static void Write(string path, PcmSound pcm)
        {
            int block = pcm.Channels * 2;
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = new BinaryWriter(fs))
            {
                int dataLen = pcm.Data.Length;
                w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                w.Write(36 + dataLen);
                w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
                w.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                w.Write(16);
                w.Write((short)1);
                w.Write((short)pcm.Channels);
                w.Write(pcm.SampleRate);
                w.Write(pcm.SampleRate * block);
                w.Write((short)block);
                w.Write((short)16);
                w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                w.Write(dataLen);
                w.Write(pcm.Data);
            }
        }
    }

    /// <summary>
    /// One playing voice: a waveOut device handle fed from its own copy of the PCM.
    /// Volume is a per-device waveOutSetVolume, so each sound has its own level (§8.3).
    /// </summary>
    public sealed class WaveChannel
    {
        private const int WAVE_MAPPER = -1;
        private const int CALLBACK_NULL = 0;
        private const int TIME_SAMPLES = 0x0002;

        private IntPtr _hwo = IntPtr.Zero;
        private IntPtr _headerPtr = IntPtr.Zero;
        private IntPtr _dataPtr = IntPtr.Zero;
        private bool _prepared;
        private uint _totalSamples;

        [StructLayout(LayoutKind.Sequential)]
        public struct WAVEFORMATEX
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

        // MMTIME is a {UINT wType; union {...}}; 12 bytes total (8-byte SMPTE member).
        [StructLayout(LayoutKind.Sequential)]
        private struct MMTIME
        {
            public uint wType;
            public uint value;
            public uint extra;
        }

        // Not readonly: passed by ref to waveOutOpen.
        private WaveChannel.WAVEFORMATEX _fmt;

        public WaveChannel(PcmSound pcm, int volume)
        {
            int block = pcm.Channels * 2;
            _fmt = new WAVEFORMATEX();
            _fmt.wFormatTag = 1;
            _fmt.nChannels = (ushort)pcm.Channels;
            _fmt.nSamplesPerSec = (uint)pcm.SampleRate;
            _fmt.wBitsPerSample = 16;
            _fmt.nBlockAlign = (ushort)block;
            _fmt.nAvgBytesPerSec = _fmt.nSamplesPerSec * (uint)block;
            _fmt.cbSize = 0;

            _volume = AppConfig.Clamp(volume, 0, 100);
            _dataPtr = Marshal.AllocHGlobal(pcm.Data.Length);
            Marshal.Copy(pcm.Data, 0, _dataPtr, pcm.Data.Length);
            _dataLen = pcm.Data.Length;
            _totalSamples = block > 0 ? (uint)(_dataLen / block) : 0;
        }

        private readonly int _volume;
        private readonly int _dataLen;

        public void Start()
        {
            int hr = waveOutOpen(out _hwo, WAVE_MAPPER, ref _fmt, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL);
            if (hr != 0)
            {
                _hwo = IntPtr.Zero;
                throw new InvalidOperationException("waveOutOpen failed (0x" + hr.ToString("X8") + ")");
            }

            uint v = (uint)Math.Round(_volume * 0xFFFF / 100.0);
            waveOutSetVolume(_hwo, (v << 16) | v);

            _headerPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WAVEHDR)));
            var hdr = new WAVEHDR();
            hdr.lpData = _dataPtr;
            hdr.dwBufferLength = (uint)_dataLen;
            Marshal.StructureToPtr(hdr, _headerPtr, false);

            hr = waveOutPrepareHeader(_hwo, _headerPtr, Marshal.SizeOf(typeof(WAVEHDR)));
            if (hr != 0) { Cleanup(); return; }
            _prepared = true;

            waveOutWrite(_hwo, _headerPtr, Marshal.SizeOf(typeof(WAVEHDR)));
        }

        public bool IsPlaying
        {
            get
            {
                if (_hwo == IntPtr.Zero) return false;
                var t = new MMTIME();
                t.wType = TIME_SAMPLES;
                if (waveOutGetPosition(_hwo, ref t, Marshal.SizeOf(typeof(MMTIME))) != 0) return false;
                return t.value < _totalSamples;
            }
        }

        public void Stop()
        {
            if (_hwo != IntPtr.Zero)
            {
                try
                {
                    waveOutReset(_hwo);
                    if (_prepared) waveOutUnprepareHeader(_hwo, _headerPtr, Marshal.SizeOf(typeof(WAVEHDR)));
                }
                catch { }
                _prepared = false;
            }
            Cleanup();
        }

        /// <summary>Free the owned PCM copy without ever having opened a device.</summary>
        public void DisposeData()
        {
            Cleanup();
        }

        private void Cleanup()
        {
            if (_hwo != IntPtr.Zero)
            {
                try { waveOutClose(_hwo); } catch { }
                _hwo = IntPtr.Zero;
            }
            if (_headerPtr != IntPtr.Zero)
            {
                try { Marshal.FreeHGlobal(_headerPtr); } catch { }
                _headerPtr = IntPtr.Zero;
            }
            if (_dataPtr != IntPtr.Zero)
            {
                try { Marshal.FreeHGlobal(_dataPtr); } catch { }
                _dataPtr = IntPtr.Zero;
            }
        }

        [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr hwo, int device, ref WAVEFORMATEX fmt, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr hwo, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr header, int size);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr hwo);
        [DllImport("winmm.dll")] private static extern int waveOutSetVolume(IntPtr hwo, uint volume);
        [DllImport("winmm.dll")] private static extern int waveOutGetPosition(IntPtr hwo, ref MMTIME time, int size);
    }
}
