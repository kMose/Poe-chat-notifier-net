using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace PoeChatNotifier
{
    public enum EventState
    {
        /// <summary>A sound played.</summary>
        Fired,
        /// <summary>Matched, but a sound was muted (not suppressed).</summary>
        Muted,
        /// <summary>Matched, but on cooldown.</summary>
        Suppressed
    }

    /// <summary>One row in the match log (build.md §13).</summary>
    public sealed class MatchEvent
    {
        public string Clock = "";
        public Channel Channel;
        public string Name = "";
        public string Message = "";
        public List<string> MatchedRules = new List<string>();
        public string FiredRule;
        public EventState State;

        public string MatchedRulesText()
        {
            if (MatchedRules.Count == 0) return "";
            if (MatchedRules.Count == 1) return MatchedRules[0];
            return MatchedRules[0] + " (+" + (MatchedRules.Count - 1) + ")";
        }
    }

    /// <summary>A command for the audio worker (§8.4).</summary>
    public sealed class AudioCommand
    {
        public string Path;
        public int Volume;
        public bool IsStop;
    }

    /// <summary>
    /// Applies rules to parsed lines and decides what plays.
    ///
    /// This must live off the UI thread: the original app's notifications went silent whenever its
    /// window was minimized because they were driven from the render loop (§11.4).
    /// </summary>
    public sealed class Notifier
    {
        private readonly object _sync = new object();
        private readonly Action<AudioCommand> _play;      // sinks a command onto the audio queue
        private readonly Action<MatchEvent> _onEvent;     // pushes an event to the UI
        private readonly Func<string> _defaultSoundPath;  // resolved lazily at play time (§8.2)

        private Rule[] _snapshot = new Rule[0];
        private int _masterVolume = 25;
        private long _globalCooldownMs = 1000;

        private long[] _ruleLastFire = new long[0];   // per-rule, index-aligned with _snapshot
        private bool[] _ruleHasFired = new bool[0];   // 0 ms is a legal fire time, so track it explicitly
        private long _lastGlobalFire;
        private bool _hasFiredAnything;

        private long _muteUntilUnix;

        /// <summary>Lower-cased own character names. Empty = the filter is off.</summary>
        private string[] _ownCharacters = new string[0];

        public readonly long[] ChannelCensus = new long[(int)Channel.Other + 1];
        public long LinesParsed { get; private set; }

        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public Notifier(Action<AudioCommand> playSink, Action<MatchEvent> eventSink, Func<string> defaultSoundPath)
        {
            _play = playSink;
            _onEvent = eventSink;
            _defaultSoundPath = defaultSoundPath;
        }

        public void Configure(IList<Rule> rules, int masterVolume, long globalCooldownMs, long muteUntilUnix)
        {
            Configure(rules, masterVolume, globalCooldownMs, muteUntilUnix, "");
        }

        public void Configure(IList<Rule> rules, int masterVolume, long globalCooldownMs, long muteUntilUnix,
                              string ownCharacterNames)
        {
            lock (_sync)
            {
                _snapshot = new List<Rule>(rules ?? new List<Rule>()).ToArray();
                Array.Resize(ref _ruleLastFire, _snapshot.Length);
                var hadFired = _ruleHasFired;
                _ruleHasFired = new bool[_snapshot.Length];
                Array.Copy(hadFired, _ruleHasFired, Math.Min(hadFired.Length, _ruleHasFired.Length));
                _masterVolume = AppConfig.Clamp(masterVolume, 0, 100);
                _globalCooldownMs = Math.Max(0, globalCooldownMs);
                _muteUntilUnix = muteUntilUnix;
                _ownCharacters = ParseCharacterNames(ownCharacterNames);
            }
        }

        /// <summary>Split a comma-separated character list into lower-cased names.</summary>
        public static string[] ParseCharacterNames(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return new string[0];

            var list = new List<string>();
            foreach (string part in raw.Split(','))
            {
                string name = part.Trim();
                if (name.Length > 0) list.Add(name.ToLowerInvariant());
            }
            return list.ToArray();
        }

        /// <summary>
        /// True when the line was authored by one of the player's own characters. Such lines are
        /// ignored completely (no match, no sound, no log entry) so that a rule cannot notify you
        /// about your own messages.
        ///
        /// Names are matched case-insensitively. A single trailing '*' is allowed as a prefix
        /// wildcard; '*' anywhere else is treated literally, because PoE names may contain one.
        /// </summary>
        public static bool IsOwnCharacter(string[] ownCharacters, string speaker)
        {
            if (ownCharacters == null || ownCharacters.Length == 0) return false;
            if (string.IsNullOrEmpty(speaker)) return false;

            string s = speaker.Trim().ToLowerInvariant();
            foreach (string candidate in ownCharacters)
            {
                if (candidate.EndsWith("*", StringComparison.Ordinal) && candidate.Length > 1)
                {
                    if (s.StartsWith(candidate.Substring(0, candidate.Length - 1), StringComparison.Ordinal))
                        return true;
                }
                else if (string.Equals(candidate, s, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        public bool IsOwnCharacter(string speaker)
        {
            lock (_sync) { return IsOwnCharacter(_ownCharacters, speaker); }
        }

        public bool IsMuted
        {
            get
            {
                lock (_sync)
                {
                    // Distinct states: a stale deadline is simply "not muted" (§14.3).
                    return _muteUntilUnix > 0 && NowUnix() < _muteUntilUnix;
                }
            }
        }

        public long MuteUntilUnix { get { lock (_sync) { return _muteUntilUnix; } } }

        public void SetMuteUntil(long unix)
        {
            lock (_sync) { _muteUntilUnix = unix; }
        }

        public void ResetCensus()
        {
            lock (_sync) { Array.Clear(ChannelCensus, 0, ChannelCensus.Length); }
        }

        /// <summary>Process one parsed line (§7.4).</summary>
        public void Process(ChatLine line)
        {
            if (line == null) return;

            MatchEvent evt;
            AudioCommand cmd = null;

            lock (_sync)
            {
                // 1. skip → stop. other → count, stop.
                if (line.Channel == Channel.Skip) return;

                // 2. census (all lines, including "other" — that is how a user confirms guild chat
                //    is actually present in their log, §13.1).
                int idx = (int)line.Channel;
                if (idx >= 0 && idx < ChannelCensus.Length) ChannelCensus[idx]++;
                LinesParsed++;

                if (line.Channel == Channel.Other) return;

                // 2b. Ignore lines authored by the player's own characters. Checked after the census
                //     (so the channel counts still include everything) but before any rule runs, so
                //     your own messages can never fire a sound or add a match-log entry.
                if (IsOwnCharacter(_ownCharacters, line.Name)) return;

                // 3. collect every enabled rule that applies to the channel and matches the speaker
                //    and keywords. A match_all rule ignores keywords but still respects the channel
                //    and the speaker filter.
                var candidates = new List<int>();
                for (int i = 0; i < _snapshot.Length; i++)
                {
                    Rule r = _snapshot[i];
                    if (!r.Enabled) continue;
                    if (!r.AppliesTo(line.Channel)) continue;

                    if (!r.MatchAll)
                    {
                        var km = CachedKeywordMatcher(r);
                        if (!km.IsMatch(line.Message)) continue;
                    }

                    var sm = CachedSpeakerMatcher(r);
                    if (!sm.IsMatch(line.Name)) continue;

                    candidates.Add(i);
                }

                // 4. nothing matched → stop.
                if (candidates.Count == 0) return;

                evt = new MatchEvent();
                evt.Clock = DateTime.Now.ToString("HH:mm:ss");
                evt.Channel = line.Channel;
                evt.Name = line.Name;
                evt.Message = line.Message;
                foreach (int i in candidates) evt.MatchedRules.Add(_snapshot[i].Name);

                // 5. first candidate (list order = priority, §7.3) that passes BOTH cooldowns.
                long now = _clock.ElapsedMilliseconds;
                int chosen = -1;
                for (int k = 0; k < candidates.Count; k++)
                {
                    int i = candidates[k];
                    // A rule that has never fired must always pass its own cooldown; otherwise a
                    // rule is silent for cooldown_ms after launch, and the very first match is lost.
                    bool globalOk = !_hasFiredAnything || now - _lastGlobalFire >= _globalCooldownMs;
                    bool ruleOk = !_ruleHasFired[i] || now - _ruleLastFire[i] >= _snapshot[i].CooldownMs;
                    if (globalOk && ruleOk) { chosen = i; break; }
                }

                if (chosen < 0)
                {
                    evt.State = EventState.Suppressed;
                }
                else if (_muteUntilUnix > 0 && NowUnix() < _muteUntilUnix)
                {
                    // §11.7: mute mutes the SOUND only. Matching, the log and the census keep
                    // working, and cooldowns are NOT advanced — otherwise the first unmuted match
                    // gets swallowed.
                    evt.State = EventState.Muted;
                }
                else
                {
                    Rule r = _snapshot[chosen];
                    evt.State = EventState.Fired;
                    evt.FiredRule = r.Name;

                    int eff = (int)Math.Round(r.Volume * _masterVolume / 100.0, MidpointRounding.AwayFromZero);
                    eff = AppConfig.Clamp(eff, 0, 100);

                    cmd = new AudioCommand();
                    cmd.Path = SoundPaths.ResolvePlayable(_defaultSoundPath(), r.SoundPath);
                    cmd.Volume = eff;

                    // 6. record both cooldown timestamps.
                    _ruleLastFire[chosen] = now;
                    _ruleHasFired[chosen] = true;
                    _lastGlobalFire = now;
                    _hasFiredAnything = true;
                }
            }

            // Sink calls outside the lock: the audio queue and the UI must never re-enter us.
            if (cmd != null) _play(cmd);
            _onEvent(evt);
        }

        private static long NowUnix()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        // Rule objects are immutable while a snapshot is live: the UI configures a fresh list.
        // Cache matchers on the Rule instance so we compile once per rule, never per line (§5.2).
        private readonly Dictionary<Rule, KeyValuePair<string, KeywordMatcher>> _kwCache =
            new Dictionary<Rule, KeyValuePair<string, KeywordMatcher>>();
        private readonly Dictionary<Rule, KeyValuePair<string, SpeakerMatcher>> _spCache =
            new Dictionary<Rule, KeyValuePair<string, SpeakerMatcher>>();

        private KeywordMatcher CachedKeywordMatcher(Rule r)
        {
            KeyValuePair<string, KeywordMatcher> hit;
            if (_kwCache.TryGetValue(r, out hit) && hit.Key == r.Keywords) return hit.Value;
            var m = KeywordMatcher.Compile(r.Keywords);
            _kwCache[r] = new KeyValuePair<string, KeywordMatcher>(r.Keywords, m);
            return m;
        }

        private SpeakerMatcher CachedSpeakerMatcher(Rule r)
        {
            KeyValuePair<string, SpeakerMatcher> hit;
            if (_spCache.TryGetValue(r, out hit) && hit.Key == r.FromPlayer) return hit.Value;
            var m = SpeakerMatcher.Compile(r.FromPlayer);
            _spCache[r] = new KeyValuePair<string, SpeakerMatcher>(r.FromPlayer, m);
            return m;
        }
    }
}
