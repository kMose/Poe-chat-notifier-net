using System;
using System.Collections.Generic;
using System.Threading;

namespace PoeChatNotifier
{
    /// <summary>
    /// Owns the runtime: the watcher thread, the audio thread, and the shared state the UI reads.
    ///
    /// Threading model (build.md §2.1), deliberately three independent threads:
    ///   UI thread      — tray, window, list, match log
    ///   watcher thread — tails the file and calls the Notifier; keeps running while the window is hidden
    ///   audio thread   — owns playback; receives commands from a queue
    ///
    /// The Notifier lives on the watcher thread, never on the UI thread: the original's
    /// notifications went silent whenever its window was minimized (§11.4).
    /// </summary>
    public sealed class AppCore : IDisposable
    {
        public const int MaxEvents = 200;

        private readonly object _sync = new object();

        private AppConfig _config;
        private Notifier _notifier;
        private LogTailer _tailer;
        private Thread _watcherThread;
        private Thread _audioThread;
        private AudioEngine _audio;

        private readonly Queue<AudioCommand> _audioQueue = new Queue<AudioCommand>();
        private readonly object _audioSync = new object();
        private volatile bool _audioShutdown;

        private readonly List<MatchEvent> _events = new List<MatchEvent>();
        public long EventCount;

        public volatile bool Running;
        public volatile string StatusText = "Stopped";
        public volatile string LastError;

        public AppCore(AppConfig config)
        {
            _config = config;
            RebuildNotifier();
        }

        public AppConfig Config { get { return _config; } }

        /// <summary>Number of complete lines consumed since the last Start.</summary>
        public long LinesRead;
        /// <summary>Lines discarded because the game wrote a "LOG FILE OPENING" marker.</summary>
        public long ResetCount;

        public LogTailer Tailer { get { return _tailer; } }

        public Notifier Notifier
        {
            get
            {
                lock (_sync) { return _notifier; }
            }
        }

        /// <summary>Snapshot of the most recent match events, newest first.</summary>
        public List<MatchEvent> SnapshotEvents()
        {
            lock (_sync)
            {
                var copy = new List<MatchEvent>(_events);
                copy.Reverse();
                return copy;
            }
        }

        public void ClearEvents()
        {
            lock (_sync) { _events.Clear(); }
        }

        // ---------------- configuration ----------------

        /// <summary>
        /// Re-apply configuration after an edit. Safe to call while running: the watcher picks up
        /// the new snapshot on the next line.
        /// </summary>
        public void RebuildNotifier()
        {
            lock (_sync)
            {
                var n = new Notifier(
                    cmd => EnqueueAudio(cmd),
                    evt => RecordEvent(evt),
                    () => SoundPaths.DefaultSoundFile());

                n.Configure(_config.Rules, _config.MasterVolume, _config.GlobalCooldownMs, _config.MuteUntilUnix,
                            _config.CharacterNames);

                if (_notifier != null)
                {
                    // Carry the census across so the UI does not blank on every save.
                    Array.Copy(_notifier.ChannelCensus, n.ChannelCensus, Math.Min(n.ChannelCensus.Length, _notifier.ChannelCensus.Length));
                }
                _notifier = n;
            }
        }

        public void SetMute(long untilUnix)
        {
            _config.MuteUntilUnix = untilUnix;
            Notifier.SetMuteUntil(untilUnix);
        }

        private void RecordEvent(MatchEvent evt)
        {
            lock (_sync)
            {
                _events.Add(evt);
                EventCount++;
                // Bounded ring buffer (§13).
                while (_events.Count > MaxEvents) _events.RemoveAt(0);
            }
        }

        // ---------------- watching ----------------

        public bool Start()
        {
            if (Running) return true;

            string path = _config.ActiveLogPath();
            if (string.IsNullOrEmpty(path))
            {
                StatusText = "No log path set";
                return false;
            }

            _tailer = new LogTailer(path);
            // §12.1.2: seek to end so launching does not replay history as a burst of sounds.
            if (!_tailer.Open(true))
            {
                LastError = _tailer.LastError;
                StatusText = "Cannot open log: " + _tailer.LastError;
                return false;
            }

            StartAudioThread();

            LinesRead = 0;
            ResetCount = 0;
            Running = true;
            LastError = null;
            StatusText = "Watching";

            _watcherThread = new Thread(WatchLoop);
            _watcherThread.IsBackground = true;
            _watcherThread.Name = "log-watcher";
            _watcherThread.Start();
            return true;
        }

        public void Stop()
        {
            Running = false;
            var t = _watcherThread;
            _watcherThread = null;
            if (t != null)
            {
                try { t.Join(2000); } catch { }
            }
            if (_tailer != null)
            {
                _tailer.Dispose();
                _tailer = null;
            }
            StatusText = "Stopped";

            StopAudioThread();
        }

        public void Restart()
        {
            Stop();
            Start();
        }

        private void WatchLoop()
        {
            LogTailer tailer = _tailer;
            if (tailer == null) return;

            while (Running)
            {
                int pollMs;
                lock (_sync) { pollMs = _config.PollMs; }
                if (pollMs < 50) pollMs = 50;
                if (pollMs > 2000) pollMs = 2000;

                string[] lines;
                try
                {
                    lines = tailer.Poll();
                }
                catch (Exception ex)
                {
                    Log.Error("poll failed", ex);
                    LastError = ex.Message;
                    lines = new string[0];
                }

                if (lines.Length > 0)
                {
                    Notifier n;
                    lock (_sync) { n = _notifier; }
                    foreach (string raw in lines)
                    {
                        LinesRead++;
                        ChatLine parsed;
                        try
                        {
                            parsed = LineParser.Parse(raw);
                        }
                        catch (Exception ex)
                        {
                            Log.Error("parse failed", ex);
                            continue;
                        }

                        if (parsed.Channel == Channel.Skip)
                        {
                            ResetCount++;
                            continue;
                        }

                        // Debug tracing happens before rule evaluation, so it shows everything the
                        // tailer produced. Lines from your own characters are still traced, but the
                        // notifier drops them before any rule, sound or match-log entry.
                        Log.Debug(parsed.Channel.ToString().ToLowerInvariant() + " | " + parsed.Name + " | " + parsed.Message);

                        try
                        {
                            n.Process(parsed);
                        }
                        catch (Exception ex)
                        {
                            Log.Error("notify failed", ex);
                        }
                    }
                }

                if (tailer.LastError != null)
                {
                    LastError = tailer.LastError;
                    StatusText = "Watching (" + tailer.LastError + ")";
                }
                else if (Running)
                {
                    StatusText = "Watching";
                }

                Thread.Sleep(pollMs);
            }
        }

        // ---------------- audio thread ----------------

        private void StartAudioThread()
        {
            if (_audioThread != null) return;
            _audioShutdown = false;
            _audio = new AudioEngine();
            _audioThread = new Thread(AudioLoop);
            _audioThread.IsBackground = true;
            _audioThread.Name = "audio";
            _audioThread.Start();
        }

        private void StopAudioThread()
        {
            _audioShutdown = true;
            lock (_audioSync) { _audioQueue.Clear(); Monitor.PulseAll(_audioSync); }
            var t = _audioThread;
            _audioThread = null;
            if (t != null) { try { t.Join(1500); } catch { } }
            if (_audio != null) { _audio.Shutdown(); _audio = null; }
        }

        private void EnqueueAudio(AudioCommand cmd)
        {
            lock (_audioSync)
            {
                if (_audioShutdown) return;
                // Bounded: no rule may flood the queue.
                if (_audioQueue.Count > 8) _audioQueue.Dequeue();
                _audioQueue.Enqueue(cmd);
                Monitor.Pulse(_audioSync);
            }
        }

        private void AudioLoop()
        {
            while (true)
            {
                AudioCommand cmd = null;
                lock (_audioSync)
                {
                    while (_audioQueue.Count == 0 && !_audioShutdown) Monitor.Wait(_audioSync, 250);
                    if (_audioShutdown) return;
                    if (_audioQueue.Count > 0) cmd = _audioQueue.Dequeue();
                }
                if (cmd == null) continue;
                if (cmd.IsStop) continue;
                if (_audio != null) _audio.Play(cmd.Path, cmd.Volume);
            }
        }

        /// <summary>Play a sound right now, for the editor's "Test" button.</summary>
        public void PlayPreview(string rulePath, int volume)
        {
            StartAudioThread();
            int eff = AppConfig.Clamp((int)Math.Round(volume * _config.MasterVolume / 100.0, MidpointRounding.AwayFromZero), 0, 100);
            var cmd = new AudioCommand();
            cmd.Path = SoundPaths.ResolvePlayable(SoundPaths.DefaultSoundFile(), rulePath);
            cmd.Volume = eff;
            EnqueueAudio(cmd);
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
