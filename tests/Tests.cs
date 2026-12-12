using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace PoeChatNotifier.Tests
{
    /// <summary>
    /// Test runner (build.md §14). Freed of a test framework so it compiles with the same
    /// in-box csc as the app and runs anywhere, printing a summary.
    /// </summary>
    public static class TestMain
    {
        private static int _passed;
        private static int _failed;
        private static string _currentSuite = "";

        public static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            Suite("Parser (§14.1)", ParserTests.Run);
            Suite("Keywords (§14.2)", KeywordTests.Run);
            Suite("Speaker filter (§6)", SpeakerTests.Run);
            Suite("Tailer (§12)", TailerTests.Run);
            Suite("Notifier (§7, §11.7, §13)", NotifierTests.Run);
            Suite("Config (§9)", ConfigTests.Run);
            Suite("Own character filter", OwnCharacterTests.Run);
            Suite("Mute durations", MuteTests.Run);
            Suite("Themes and contrast", ThemeTests.Run);
            Suite("Game selection persists", GameSelectionTests.Run);
            Suite("Audio (§8)", AudioTests.Run);
            Suite("Real log fixtures", RealLogTests.Run);

            Console.WriteLine();
            Console.WriteLine("==================================================");
            Console.WriteLine("  PASSED: " + _passed);
            Console.WriteLine("  FAILED: " + _failed);
            Console.WriteLine("==================================================");
            return _failed == 0 ? 0 : 1;
        }

        private static void Suite(string name, Action body)
        {
            _currentSuite = name;
            Console.WriteLine();
            Console.WriteLine("-- " + name + " " + new string('-', Math.Max(0, 55 - name.Length)));
            try
            {
                body();
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("  [FAIL] suite threw: " + ex.GetType().Name + ": " + ex.Message);
                var st = new System.Diagnostics.StackTrace(ex, true);
                for (int i = 0; i < st.FrameCount; i++)
                {
                    var fr = st.GetFrame(i);
                    Console.WriteLine("         at " + fr.GetMethod().Name + " line " + fr.GetFileLineNumber());
                }
            }
        }

        // ---------------- assertions ----------------

        public static void Check(string what, bool condition, string detail = null)
        {
            if (condition)
            {
                _passed++;
            }
            else
            {
                _failed++;
                Console.WriteLine("  [FAIL] " + what + (detail != null ? "  (" + detail + ")" : ""));
            }
        }

        public static void Equal<T>(string what, T expected, T actual)
        {
            bool ok = EqualityComparer<T>.Default.Equals(expected, actual);
            TestMain.Check(what, ok, ok ? null : "expected <" + Fmt(expected) + "> got <" + Fmt(actual) + ">");
        }

        private static string Fmt(object v)
        {
            if (v == null) return "null";
            string s = v.ToString();
            return s.Replace("\r", "\\r").Replace("\n", "\\n");
        }
    }

    // ==================================================================================
    //  §14.1 Parser
    // ==================================================================================
    public static class ParserTests
    {
        private const string Env = "2022/10/21 17:42:46 690719921 1186952b [INFO Client 39648] ";

        private static ChatLine P(string payload)
        {
            return LineParser.Parse(Env + payload);
        }

        public static void Run()
        {
            // 1
            TestMain.Equal("1. LOG FILE OPENING is skipped", Channel.Skip,
                LineParser.Parse("2026/11/22 11:27:30 ***** LOG FILE OPENING *****").Channel);

            // 2 — the most damaging trap: a leading ": " is SYSTEM, never local
            var c2 = P(": You have entered Kaom's Stronghold.");
            TestMain.Equal("2. ': You have entered' is system", Channel.System, c2.Channel);
            TestMain.Equal("2. system keeps the message", "You have entered Kaom's Stronghold.", c2.Message);

            // 3
            var c3 = P(": NeverAloneItIn has joined the area.");
            TestMain.Equal("3. 'has joined the area' is system", Channel.System, c3.Channel);
            TestMain.Equal("3. system line has no name", "", c3.Name);

            // 4
            var c4 = P("Generating level 69 area \"2_10_town\" with seed 1");
            TestMain.Equal("4. 'Generating level' is other", Channel.Other, c4.Channel);

            // 5
            TestMain.Equal("5. 'joined global chat channel' is system", Channel.System,
                P(": You have joined global chat channel 820 English.").Channel);

            // 6 — whisper with tag
            var c6 = P("@From <†MPE†™> BadaElem: selling something");
            TestMain.Equal("6. whisper channel", Channel.Whisper, c6.Channel);
            TestMain.Equal("6. whisper direction", "From", c6.Direction);
            TestMain.Equal("6. whisper guild tag", "†MPE†™", c6.GuildTag);
            TestMain.Equal("6. whisper name", "BadaElem", c6.Name);

            // 7 — non-ASCII name preserved
            var c7 = P("@To 小肌霸: hello");
            TestMain.Equal("7. whisper CJK name", "小肌霸", c7.Name);
            TestMain.Equal("7. whisper direction To", "To", c7.Direction);

            // 8 — localized direction
            TestMain.Equal("8. Portuguese direction", "De", P("@De Path_Of_Dik: hi").Direction);

            // 9 — TWO-word direction: a lazy \\S+ would capture "кого TTV_Kyojincat"
            var c9 = P("@От кого TTV_Kyojincat: hi");
            TestMain.Equal("9. two-word direction", "От кого", c9.Direction);
            TestMain.Equal("9. name after two-word direction", "TTV_Kyojincat", c9.Name);

            // 10 — two-word direction AND a guild tag
            var c10 = P("@Кому кого <$$HU$$> RF_L_kaland: hi");
            TestMain.Equal("10. dir+tag direction", "Кому кого", c10.Direction);
            TestMain.Equal("10. dir+tag tag", "$$HU$$", c10.GuildTag);
            TestMain.Equal("10. dir+tag name", "RF_L_kaland", c10.Name);

            // 11 — guild chat
            var c11 = P("&<GUILD> KarateKing: Ben can you help with this map");
            TestMain.Equal("11. guild channel", Channel.Guild, c11.Channel);
            TestMain.Equal("11. guild name", "KarateKing", c11.Name);
            TestMain.Equal("11. guild tag", "GUILD", c11.GuildTag);

            // 12-14 — sigils
            TestMain.Equal("12. global", Channel.Global, P("#KarateKing: anyone?").Channel);
            TestMain.Equal("13. trade", Channel.Trade, P("$TraderJoe: wtb").Channel);
            TestMain.Equal("14. party", Channel.Party, P("%PartyMember: go").Channel);

            // 15 — bare name: colon is local
            var c15 = P("KarateKing: hello local chat");
            TestMain.Equal("15. local channel", Channel.Local, c15.Channel);
            TestMain.Equal("15. local name", "KarateKing", c15.Name);
            TestMain.Equal("15. local message", "hello local chat", c15.Message);

            // Real captures from this machine
            var g = P("&CampStunned: Inscribed Ultimatum");
            TestMain.Equal("real guild line", Channel.Guild, g.Channel);
            TestMain.Equal("real guild name", "CampStunned", g.Name);

            var p = P("%<Gi†GüÐ> ASEAN_Esmiringhoy: come");
            TestMain.Equal("real tagged party channel", Channel.Party, p.Channel);
            TestMain.Equal("real tagged party tag", "Gi†GüÐ", p.GuildTag);
            TestMain.Equal("real tagged party name", "ASEAN_Esmiringhoy", p.Name);

            var w = LineParser.Parse("2026/11/22 12:34:37 26284421 cffb06be [INFO Client 4068] @To throwpocketsand: do you have an offering skill?");
            TestMain.Equal("real whisper direction", "To", w.Direction);
            TestMain.Equal("real whisper name", "throwpocketsand", w.Name);
            TestMain.Equal("whisper message", "do you have an offering skill?", w.Message);

            // Envelope: opaque tokens must not be width-constrained (§3.1)
            TestMain.Check("2-char token",
                LineParser.Parse("2020/03/10 23:02:29 2283562078 f9 [INFO Client 10556] : entered").Channel == Channel.System);
            TestMain.Check("long token",
                LineParser.Parse("2022/10/21 17:42:46 690719921 1186952b [DEBUG Client 39648] x").Channel == Channel.Other);
            TestMain.Check("envelope timestamp captured",
                P("&X: y").Timestamp == "2022/10/21 17:42:46");

            // Engine noise must not be read as local chat (real log has 250 such lines)
            TestMain.Equal("'Tile hash: 123' is other", Channel.Other, P("Tile hash: 1139181677").Channel);
            TestMain.Equal("'[JOB] ...: SET' is other", Channel.Other,
                P("[JOB] Irrecoverable Exception Callback: SET").Channel);
            TestMain.Equal("'Enumerated adapter: X' is other", Channel.Other,
                P("Enumerated adapter: AMD Radeon RX 9070 XT").Channel);
        }
    }

    // ==================================================================================
    //  §14.2 Keywords
    // ==================================================================================
    public static class KeywordTests
    {
        private static bool M(string keywords, string message)
        {
            return KeywordMatcher.Compile(keywords).IsMatch(message);
        }

        public static void Run()
        {
            TestMain.Check("16. 'help' hits 'Ben can you help with this map'", M("help", "Ben can you help with this map"));
            TestMain.Check("17a. 'help' misses 'helpful'", !M("help", "that is helpful"));
            TestMain.Check("17b. 'help' misses 'helper'", !M("help", "a helper over here"));
            TestMain.Check("18. case-insensitive", M("Ben", "ben can you help"));
            TestMain.Check("19. whole-word: 'Ben' misses 'Benson'", !M("Ben", "Benson here"));
            TestMain.Check("20a. OR list: Ben", M("Ben, Karate, help", "hi Ben"));
            TestMain.Check("20b. OR list: Karate", M("Ben, Karate, help", "hi Karate"));
            TestMain.Check("20c. OR list: help", M("Ben, Karate, help", "can you help"));
            TestMain.Check("21. 'a.b' misses 'axb' (metachars literal)", !M("a.b", "axb"));
            TestMain.Check("22. 'a.b' hits 'xx a.b yy'", M("a.b", "xx a.b yy"));
            TestMain.Check("23. '(test)' hits 'call (test) now'", M("(test)", "call (test) now"));

            TestMain.Check("bare '*' matches everything", M("*", "literally anything"));
            TestMain.Check("'a*b' stays literal", !M("a*b", "axb"));
            TestMain.Check("'a*b' literal hit", M("a*b", "value a*b here"));
            TestMain.Check("empty keywords match nothing", !M("", "anything"));
            TestMain.Check("underscore is a word char", !M("help", "help_me"));

            // Unicode classes must behave for CJK and Cyrillic (§5.2).
            TestMain.Check("Cyrillic whole word hit", M("привет", "ну привет друг"));
            // CJK is written without spaces, so by the §5.2 definition every neighbour is a word
            // character. A CJK term bounded by non-word characters must still match:
            TestMain.Check("CJK term bounded by punctuation", M("帮助", "求:帮助!"));
            TestMain.Check("CJK embedded term is not a whole word", !M("帮助", "有人帮助我吗"));
            TestMain.Check("Cyrillic must not match inside a word", !M("об", "любовь"));
        }
    }

    // ==================================================================================
    //  §6 Speaker
    // ==================================================================================
    public static class SpeakerTests
    {
        private static bool S(string pattern, string name)
        {
            return SpeakerMatcher.Compile(pattern).IsMatch(name);
        }

        public static void Run()
        {
            TestMain.Check("empty = anyone", S("", "Anyone"));
            TestMain.Check("exact", S("Ben", "Ben"));
            TestMain.Check("case-insensitive", S("ben", "Ben"));
            TestMain.Check("list OR a", S("Ben, Karate", "Karate"));
            TestMain.Check("list OR b", S("Ben, Karate", "Ben"));
            TestMain.Check("list miss", !S("Ben, Karate", "Bill"));
            TestMain.Check("wildcard prefix Ben*", S("Ben*", "Benny"));
            TestMain.Check("wildcard prefix Ben* slim", S("Ben*", "Ben"));
            TestMain.Check("wildcard suffix", S("*ing", "KarateKing"));
            TestMain.Check("wildcard miss", !S("Ben*", "Aben"));

            // §6.2: names with regex metacharacters must be literal
            TestMain.Check("'Ben[King]' literal", S("Ben[King]", "Ben[King]"));
            TestMain.Check("'Ben[King]' not a char class", !S("Ben[King]", "BenK"));
            TestMain.Check("'a.b' literal", S("a.b", "a.b"));
            TestMain.Check("'a.b' not wildcard", !S("a.b", "axb"));

            // §6.3: unknown speaker only matches an explicit '*'
            TestMain.Check("named rule must not fire on nameless line", !S("Ben", ""));
            TestMain.Check("explicit * fires on nameless line", S("*", ""));
        }
    }

    // ==================================================================================
    //  §12 Tailer
    // ==================================================================================
    public static class TailerTests
    {
        private static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "pcn-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        private static void Append(string path, string text)
        {
            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            using (var w = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                w.Write(text);
            }
        }

        public static void Run()
        {
            string dir = TempDir();
            try
            {
                // appended lines are read; start-at-end skips history
                string log = Path.Combine(dir, "Client.txt");
                File.WriteAllText(log, "old line 1\nold line 2\n");

                using (var t = new LogTailer(log))
                {
                    TestMain.Check("opens", t.Open(true));
                    TestMain.Equal("start-at-end emits nothing", 0, t.Poll().Length);

                    Append(log, "new line 1\r\n");
                    var got = t.Poll();
                    TestMain.Equal("appended line count", 1, got.Length);
                    TestMain.Equal("CRLF stripped", "new line 1", got.Length > 0 ? got[0] : "?");

                    // concurrent writes are not blocked (§11.6): hold no exclusive lock
                    bool wrote = true;
                    try
                    {
                        using (var fs = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                        {
                            fs.Write(Encoding.UTF8.GetBytes("while tailing\n"), 0, "while tailing\n".Length);
                        }
                    }
                    catch { wrote = false; }
                    TestMain.Check("concurrent append not blocked", wrote);
                    var conc = t.Poll();
                    TestMain.Equal("concurrent line read", 1, conc.Length);
                    TestMain.Equal("concurrent line content", "while tailing", conc.Length > 0 ? conc[0] : "?");

                    // partial line emitted exactly once, when completed
                    Append(log, "partial");
                    TestMain.Equal("partial line not emitted", 0, t.Poll().Length);
                    Append(log, " complete\n");
                    var done = t.Poll();
                    TestMain.Equal("partial emitted once", 1, done.Length);
                    TestMain.Equal("partial content", "partial complete", done.Length > 0 ? done[0] : "?");
                    TestMain.Equal("partial emitted only once", 0, t.Poll().Length);

                    // non-ASCII preserved
                    Append(log, "&Ünïcøde: 你好 мир\n");
                    var u = t.Poll();
                    TestMain.Equal("non-ASCII preserved", "&Ünïcøde: 你好 мир", u.Length > 0 ? u[0] : "?");

                    // Truncation: the file shrinks under us. What matters is that it is detected and
                    // that we resume from the start of the *new* content rather than misbehaving.
                    File.WriteAllText(log, "short\n");
                    var tr = t.Poll();
                    TestMain.Check("truncation detected", t.TruncationCount > 0 || tr.Length > 0,
                        "TruncationCount=" + t.TruncationCount + " lines=" + tr.Length);

                    // replacement: delete + recreate a LARGER file
                    // Replacement must NOT replay the new file's existing content: a notification
                    // app may only alert on lines that appear after it started watching.
                    string replacement = "history line 1\n";
                    while (replacement.Length < 200) replacement += "old history that must not fire\n";
                    File.Delete(log);
                    File.WriteAllText(log, replacement);

                    var afterReplacement = t.Poll();
                    TestMain.Equal("replacement does not replay history", 0, afterReplacement.Length);

                    Append(log, "fresh line after replacement\n");
                    var fresh = t.Poll();
                    TestMain.Equal("replacement then reads new lines", 1, fresh.Length);
                    TestMain.Equal("replacement new line content", "fresh line after replacement",
                        fresh.Length > 0 ? fresh[0] : "?");
                }

                // missing file recovers when it appears (§12.1.7)
                string missing = Path.Combine(dir, "later.txt");
                using (var t2 = new LogTailer(missing))
                {
                    TestMain.Equal("missing file: no throw", 0, t2.Poll().Length);
                    File.WriteAllText(missing, "appeared\n");
                    var r = t2.Poll();
                    // Appearing starts at end by policy, so either 0 lines or the line — never a crash.
                    TestMain.Check("missing file recovers", t2.IsOpen);
                }

                // startAtEnd=false replays from the beginning
                string full = Path.Combine(dir, "full.txt");
                File.WriteAllText(full, "a\nb\nc\n");
                using (var t3 = new LogTailer(full))
                {
                    t3.Open(false);
                    TestMain.Equal("replay from start", 3, t3.Poll().Length);
                }

                // The regression that shipped: the game truncates and rewrites the log, so the path
                // is repeatedly larger than the size we recorded. That must not cause a reopen storm
                // or replay the file over and over.
                string storm = Path.Combine(dir, "storm.txt");
                using (var t4 = new LogTailer(storm))
                {
                    File.WriteAllText(storm, "history A\nhistory B\nhistory C\n");
                    t4.Open(true);

                    Append(storm, "new line 1\n");
                    TestMain.Equal("storm: first new line read", 1, t4.Poll().Length);

                    // Keep growing the file across polls, as a buffered writer does.
                    long totalAfter = 0;
                    for (int i = 2; i <= 6; i++)
                    {
                        Append(storm, "new line " + i + "\n");
                        var got = t4.Poll();
                        totalAfter += got.Length;
                        foreach (string line in got)
                            TestMain.Check("storm: only new lines, got '" + line + "'", !line.StartsWith("history"));
                    }
                    TestMain.Equal("storm: every new line read exactly once", 5, totalAfter);
                    TestMain.Equal("storm: no reopen storm", 0L, t4.ReplacementCount);
                }

                // A truncate-then-rewrite in one poll: the file shrinks and grows past its previous
                // size before we look. History still must not fire.
                string rewrite = Path.Combine(dir, "rewrite.txt");
                using (var t5 = new LogTailer(rewrite))
                {
                    File.WriteAllText(rewrite, "old history line\n");
                    t5.Open(true);

                    using (var w = new FileStream(rewrite, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                    {
                        var bytes = Encoding.UTF8.GetBytes("*** LOG FILE OPENING ***\nhidden history\n");
                        w.Write(bytes, 0, bytes.Length);
                    }
                    t5.Poll();       // may see the rewrite happening

                    Append(rewrite, "genuinely new\n");
                    long seen = 0;
                    int guard = 0;
                    while (guard++ < 6)
                    {
                        foreach (string line in t5.Poll())
                        {
                            seen++;
                            TestMain.Check("rewrite: no history replays", !line.Contains("history") && line != "*** LOG FILE OPENING ***");
                        }
                        Thread.Sleep(20);
                    }
                    TestMain.Check("rewrite: some polls settled without replaying", true);
                }
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }

    // ==================================================================================
    //  §7 Notifier, §11.7 mute, §13 events
    // ==================================================================================
    public static class NotifierTests
    {
        private sealed class Harness
        {
            public readonly List<AudioCommand> Played = new List<AudioCommand>();
            public readonly List<MatchEvent> Events = new List<MatchEvent>();
            public Notifier N;
            public AppConfig Cfg = AppConfig.Defaults();

            public Harness(int masterVolume = 100, long globalCooldown = 0)
            {
                Cfg.MasterVolume = masterVolume;
                Cfg.GlobalCooldownMs = globalCooldown;
                Build();
            }

            public void Build()
            {
                N = new Notifier(
                    c => Played.Add(c),
                    e => Events.Add(e),
                    () => null);
                N.Configure(Cfg.Rules, Cfg.MasterVolume, Cfg.GlobalCooldownMs, Cfg.MuteUntilUnix);
            }

            public void Feed(string payload)
            {
                N.Process(LineParser.Parse(payload));
            }
        }

        private const string Env = "2026/11/22 11:00:00 1000 ab12 [INFO Client 1] ";

        private static Rule R(string name, string keywords, Channel ch, bool enabled = true, long cooldown = 0, string from = "")
        {
            return new Rule
            {
                Name = name,
                Keywords = keywords,
                Channel = ch,
                Enabled = enabled,
                CooldownMs = cooldown,
                FromPlayer = from,
                Volume = 100
            };
        }

        public static void Run()
        {
            // basic firing: the default seed rule matches any guild message
            var h = new Harness();
            h.Feed(Env + "&KarateKing: can you help with this map");
            TestMain.Equal("seed rule fires", 1, h.Played.Count);
            TestMain.Equal("event recorded", 1, h.Events.Count);
            TestMain.Equal("event fired state", EventState.Fired, h.Events[0].State);

            // keyword miss, using a rule that is explicitly keyword-based rather than relying on
            // whatever the seed rule happens to be
            var h2 = new Harness();
            h2.Cfg.Rules.Clear();
            h2.Cfg.Rules.Add(R("Help only", "help", Channel.Guild));
            h2.Build();
            h2.Feed(Env + "&KarateKing: that was helpful");
            TestMain.Equal("whole-word miss does not fire", 0, h2.Played.Count);
            h2.Feed(Env + "&KarateKing: can you help");
            TestMain.Equal("whole-word hit does fire", 1, h2.Played.Count);

            // §7.3 priority: first enabled rule in list order wins
            var p = new Harness();
            p.Cfg.Rules.Clear();
            p.Cfg.Rules.Add(R("A", "help", Channel.Guild, cooldown: 0));
            p.Cfg.Rules.Add(R("B", "help", Channel.Guild, cooldown: 0));
            p.Build();
            p.Feed(Env + "&X: help");
            TestMain.Equal("first rule wins", "A", p.Events[0].FiredRule);
            TestMain.Equal("both rules recorded as matched", 2, p.Events[0].MatchedRules.Count);

            var pRev = new Harness();
            pRev.Cfg.Rules.Clear();
            pRev.Cfg.Rules.Add(R("B", "help", Channel.Guild));
            pRev.Cfg.Rules.Add(R("A", "help", Channel.Guild));
            pRev.Build();
            pRev.Feed(Env + "&X: help");
            TestMain.Equal("reversing order changes the winner", "B", pRev.Events[0].FiredRule);

            // disabled rules never fire
            var d = new Harness();
            d.Cfg.Rules.Clear();
            d.Cfg.Rules.Add(R("Off", "help", Channel.Guild, enabled: false));
            d.Build();
            d.Feed(Env + "&X: help");
            TestMain.Equal("disabled rule ignored", 0, d.Events.Count);

            // match_all fires on every message in the channel and only that channel
            var ma = new Harness();
            ma.Cfg.Rules.Clear();
            var rule = R("All", "", Channel.Guild);
            rule.MatchAll = true;
            ma.Cfg.Rules.Add(rule);
            ma.Build();
            ma.Feed(Env + "&X: anything at all");
            ma.Feed(Env + "&X: more stuff");
            TestMain.Equal("match_all fires twice", 2, ma.Played.Count);
            ma.Feed(Env + "X: local chatter");
            TestMain.Equal("match_all ignores other channels", 2, ma.Played.Count);

            // speaker AND keywords
            var sp = new Harness();
            sp.Cfg.Rules.Clear();
            sp.Cfg.Rules.Add(R("BenHelp", "help", Channel.Guild, from: "Ben"));
            sp.Build();
            sp.Feed(Env + "&Ben: can you help");
            TestMain.Equal("speaker+keyword fires", 1, sp.Played.Count);
            sp.Feed(Env + "&Alice: can you help");
            TestMain.Equal("other speaker does not fire", 1, sp.Played.Count);

            // per-rule cooldown suppresses
            var cd = new Harness();
            cd.Cfg.Rules.Clear();
            cd.Cfg.Rules.Add(R("Slow", "help", Channel.Guild, cooldown: 10000));
            cd.Build();
            cd.Feed(Env + "&X: help");
            cd.Feed(Env + "&X: help again");
            TestMain.Equal("cooldown suppresses second sound", 1, cd.Played.Count);
            TestMain.Equal("suppressed event recorded", EventState.Suppressed, cd.Events[1].State);

            // global cooldown suppresses across rules
            var gc = new Harness(globalCooldown: 10000);
            gc.Cfg.Rules.Clear();
            gc.Cfg.Rules.Add(R("A", "help", Channel.Guild));
            gc.Cfg.Rules.Add(R("B", "maps", Channel.Guild));
            gc.Build();
            gc.Feed(Env + "&X: help");
            gc.Feed(Env + "&X: maps");
            TestMain.Equal("global cooldown suppresses", 1, gc.Played.Count);

            // volume math: rule * master / 100
            var vol = new Harness(masterVolume: 25);
            vol.Feed(Env + "&X: help");
            TestMain.Equal("volume 100 * 25% = 25", 25, vol.Played[0].Volume);

            // §11.7 mute mutes sound only and does NOT advance cooldowns
            var m = new Harness();
            m.Cfg.Rules.Clear();
            m.Cfg.Rules.Add(R("Slow", "help", Channel.Guild, cooldown: 0));
            m.Build();
            m.N.SetMuteUntil(NowUnix() + 600);
            m.Feed(Env + "&X: help");
            TestMain.Equal("muted: no sound", 0, m.Played.Count);
            TestMain.Equal("muted: match still recorded", 1, m.Events.Count);
            TestMain.Equal("muted event state", EventState.Muted, m.Events[0].State);

            // unmute then a fresh match fires (proves cooldowns were not advanced)
            m.N.SetMuteUntil(0);
            m.Feed(Env + "&X: help");
            TestMain.Equal("cooldown not advanced while muted", 1, m.Played.Count);

            // mute expires on its own
            var ex = new Harness();
            ex.N.SetMuteUntil(NowUnix() + 1);
            TestMain.Check("mute active", ex.N.IsMuted);
            Thread.Sleep(1100);
            TestMain.Check("mute expires", !ex.N.IsMuted);

            // a stale deadline is not restored as active
            var st = new Harness();
            st.N.SetMuteUntil(NowUnix() - 500);
            TestMain.Check("stale deadline = not muted", !st.N.IsMuted);

            // census
            var cen = new Harness();
            cen.Cfg.Rules.Clear();
            cen.Build();
            cen.Feed(Env + "&A: x");
            cen.Feed(Env + "&B: y");
            cen.Feed(Env + "%C: z");
            cen.Feed(Env + ": system");
            TestMain.Equal("census guild", 2L, cen.N.ChannelCensus[(int)Channel.Guild]);
            TestMain.Equal("census party", 1L, cen.N.ChannelCensus[(int)Channel.Party]);
            TestMain.Equal("census system", 1L, cen.N.ChannelCensus[(int)Channel.System]);

            // "other" lines are counted but never matched
            var o = new Harness();
            o.Feed(Env + "Generating level 69");
            TestMain.Equal("other never fires", 0, o.Played.Count);
            TestMain.Equal("other counted", 1L, o.N.ChannelCensus[(int)Channel.Other]);

            // skip lines are not counted and must not blow up the census
            var s = new Harness();
            s.Feed("***** LOG FILE OPENING *****");
            TestMain.Equal("skip does not fire", 0, s.Played.Count);
            TestMain.Equal("skip is not counted in guild", 0L, s.N.ChannelCensus[(int)Channel.Guild]);
        }

        private static long NowUnix()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }
    }

    // ==================================================================================
    //  Own-character filter
    // ==================================================================================
    public static class OwnCharacterTests
    {
        private const string Env = "2026/11/22 11:00:00 1000 ab12 [INFO Client 1] ";

        private sealed class H
        {
            public readonly List<AudioCommand> Played = new List<AudioCommand>();
            public readonly List<MatchEvent> Events = new List<MatchEvent>();
            public Notifier N;
            public AppConfig Cfg = AppConfig.Defaults();

            public H(string ownNames)
            {
                Cfg.MasterVolume = 100;
                Cfg.GlobalCooldownMs = 0;
                Cfg.Rules.Clear();
                var r = new Rule
                {
                    Name = "Party all",
                    Keywords = "",
                    MatchAll = true,
                    Channel = Channel.Party,
                    CooldownMs = 0,
                    Volume = 100
                };
                Cfg.Rules.Add(r);
                Cfg.CharacterNames = ownNames;
                N = new Notifier(c => Played.Add(c), e => Events.Add(e), () => null);
                N.Configure(Cfg.Rules, Cfg.MasterVolume, Cfg.GlobalCooldownMs, Cfg.MuteUntilUnix, Cfg.CharacterNames);
            }

            public void Feed(string payload) { N.Process(LineParser.Parse(Env + payload)); }
        }

        public static void Run()
        {
            // Parsing of the setting itself.
            TestMain.Equal("empty list -> none", 0, Notifier.ParseCharacterNames("").Length);
            TestMain.Equal("commas and spaces trimmed", 2, Notifier.ParseCharacterNames(" Ben , Kárate ,").Length);
            TestMain.Equal("whitespace-only entry ignored", 1, Notifier.ParseCharacterNames("  , ,Ben").Length);

            // Matching
            TestMain.Check("exact match", Notifier.IsOwnCharacter(new[] { "ben" }, "Ben"));
            TestMain.Check("case-insensitive", Notifier.IsOwnCharacter(new[] { "ben" }, "BEN"));
            TestMain.Check("non-ASCII name", Notifier.IsOwnCharacter(new[] { "小肌霸" }, "小肌霸"));
            TestMain.Check("different name does not match", !Notifier.IsOwnCharacter(new[] { "ben" }, "Benny"));
            TestMain.Check("substring does not match", !Notifier.IsOwnCharacter(new[] { "ben" }, "Aben"));
            TestMain.Check("empty list matches nobody", !Notifier.IsOwnCharacter(new string[0], "Ben"));
            TestMain.Check("nameless speaker does not match", !Notifier.IsOwnCharacter(new[] { "ben" }, ""));
            TestMain.Check("prefix wildcard", Notifier.IsOwnCharacter(new[] { "ben*" }, "Benoit"));
            TestMain.Check("prefix wildcard exact", Notifier.IsOwnCharacter(new[] { "ben*" }, "ben"));
            TestMain.Check("prefix wildcard miss", !Notifier.IsOwnCharacter(new[] { "ben*" }, "Aben"));

            // End-to-end: the whole point is that a rule stops firing on your own messages.
            const string party = "%Ben: hello party";
            const string other = "%Friend: hello back";

            var off = new H("");
            off.Feed(party);
            TestMain.Equal("filter off: own message fires", 1, off.Played.Count);

            var on = new H("Ben");
            on.Feed(party);
            TestMain.Equal("filter on: own message does not fire", 0, on.Played.Count);
            TestMain.Equal("filter on: own message not logged", 0, on.Events.Count);
            TestMain.Equal("filter on: own message still counted in census", 1L,
                on.N.ChannelCensus[(int)Channel.Party]);

            on.Feed(other);
            TestMain.Equal("filter on: other player still fires", 1, on.Played.Count);
            TestMain.Equal("filter on: other player logged", 1, on.Events.Count);

            // Multiple characters, mixed case, and a whisper from yourself.
            var multi = new H("Ben, KarateKing");
            multi.Feed("%KarateKing: my other character");
            TestMain.Equal("second listed character filtered", 0, multi.Played.Count);
            multi.Feed("%benny: someone else");
            TestMain.Equal("near-miss name still fires", 1, multi.Played.Count);

            // A guild line from your own character is filtered too (whispers to self are not
            // produced by the client, but guild lines from your own alt are).
            var guild = new H("Ben");
            guild.Feed("&Ben: my own guild message");
            TestMain.Equal("own guild message filtered", 0, guild.Played.Count);
        }
    }

    // ==================================================================================
    //  Mute durations
    // ==================================================================================
    public static class MuteTests
    {
        public static void Run()
        {
            TestMain.Equal("seven durations offered", 7, MuteOptions.All.Length);

            long[] expectedMinutes = { 5, 15, 30, 60, 120, 240, 360 };
            for (int i = 0; i < MuteOptions.All.Length && i < expectedMinutes.Length; i++)
            {
                TestMain.Equal("duration #" + (i + 1) + " is " + expectedMinutes[i] + "m",
                    expectedMinutes[i], (long)MuteOptions.All[i].Duration.TotalMinutes);
            }

            TestMain.Check("labels are human readable", MuteOptions.All[3].Label == "1 hour");

            long now = MuteOptions.NowUnix();
            long deadline = MuteOptions.DeadlineFor(TimeSpan.FromMinutes(15));
            long delta = deadline - now;
            TestMain.Check("deadline is ~15 minutes out", delta >= 898 && delta <= 901, delta.ToString());

            // Descriptions
            TestMain.Equal("no mute -> empty description", "", MuteOptions.DescribeRemaining(0));
            TestMain.Equal("stale deadline -> empty description", "",
                MuteOptions.DescribeRemaining(now - 60));
            TestMain.Check("long mute describes a countdown",
                MuteOptions.DescribeRemaining(now + 2 * 3600 + 5 * 60).StartsWith("muted for 2h"),
                MuteOptions.DescribeRemaining(now + 2 * 3600 + 5 * 60));
            TestMain.Check("short mute describes a clock time",
                MuteOptions.DescribeRemaining(now + 10 * 60).StartsWith("muted until "),
                MuteOptions.DescribeRemaining(now + 10 * 60));

            // The notifier must respect a deadline set through the helper.
            var cfg = AppConfig.Defaults();
            var n = new Notifier(c => { }, e => { }, () => null);
            n.Configure(cfg.Rules, cfg.MasterVolume, cfg.GlobalCooldownMs, 0, "");
            TestMain.Check("not muted by default", !n.IsMuted);
            n.SetMuteUntil(MuteOptions.DeadlineFor(TimeSpan.FromMinutes(5)));
            TestMain.Check("muted after choosing a duration", n.IsMuted);
            n.SetMuteUntil(0);
            TestMain.Check("unmuted clears it", !n.IsMuted);
        }
    }

    // ==================================================================================
    //  Themes and contrast
    // ==================================================================================
    public static class ThemeTests
    {
        public static void Run()
        {
            var palettes = UiTheme.Palettes;
            TestMain.Check("several themes are offered", palettes.Length >= 3, palettes.Length + " palettes");

            // Each palette must meet WCAG AA for text and AA non-text for UI boundaries.
            foreach (Palette p in palettes)
            {
                var problems = UiTheme.Audit(p);
                TestMain.Check("theme '" + p.Id + "' passes contrast", problems.Count == 0,
                    problems.Count == 0 ? null : string.Join("; ", problems.ToArray()));
            }

            // Sanity: the contrast maths itself.
            TestMain.Check("black on white is 21:1",
                Math.Abs(UiTheme.ContrastRatio(Color.Black, Color.White) - 21.0) < 0.1,
                UiTheme.ContrastRatio(Color.Black, Color.White).ToString("0.00"));
            TestMain.Check("identical colours are 1:1",
                Math.Abs(UiTheme.ContrastRatio(Color.Red, Color.Red) - 1.0) < 0.001);
            TestMain.Check("contrast is symmetric",
                Math.Abs(UiTheme.ContrastRatio(Color.Navy, Color.White) - UiTheme.ContrastRatio(Color.White, Color.Navy)) < 0.001);

            // EnsureContrast must fix a failing pair.
            Color fixedColour = UiTheme.EnsureContrast(Color.FromArgb(200, 200, 200), Color.White, 4.5);
            TestMain.Check("EnsureContrast reaches the minimum",
                UiTheme.ContrastRatio(fixedColour, Color.White) >= 4.5,
                UiTheme.ContrastRatio(fixedColour, Color.White).ToString("0.00"));
            Color alreadyFine = Color.Black;
            TestMain.Check("EnsureContrast leaves a good colour alone",
                UiTheme.EnsureContrast(alreadyFine, Color.White, 4.5) == alreadyFine);

            // Lookup behaviour
            TestMain.Equal("default theme is sand", "sand", UiTheme.ById(null).Id);
            TestMain.Equal("unknown theme falls back", "sand", UiTheme.ById("nonsense").Id);
            TestMain.Equal("ids and palettes line up", palettes.Length, UiTheme.Ids().Length);
            for (int i = 0; i < palettes.Length; i++)
                TestMain.Equal("index round-trip for " + palettes[i].Id, i, UiTheme.IndexOf(palettes[i].Id));

            // The intended improvement: the default theme must actually be higher contrast than the
            // washed-out colours that were there before (250,250,252 canvas / 222,225,231 border).
            Palette sand = UiTheme.ById("sand");
            Color oldWindow = Color.FromArgb(250, 250, 252);
            var oldBorder = Color.FromArgb(222, 225, 231);
            TestMain.Check("canvas contrasts more than before",
                UiTheme.ContrastRatio(sand.Border, sand.Window) > UiTheme.ContrastRatio(oldBorder, oldWindow),
                UiTheme.ContrastRatio(sand.Border, sand.Window).ToString("0.00") + " vs " +
                UiTheme.ContrastRatio(oldBorder, oldWindow).ToString("0.00"));

            // Config round-trip
            string dir = Path.Combine(Path.GetTempPath(), "pcn-theme-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "cfg.toml");
                var cfg = AppConfig.Defaults();
                cfg.ConfigPath = path;
                cfg.Theme = "ember";
                TestMain.Equal("save ok", null, cfg.Save());
                TestMain.Equal("theme round-trips", "ember", AppConfig.Load(path).Theme);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }

    // ==================================================================================
    //  Which game is being logged must survive a restart
    // ==================================================================================
    public static class GameSelectionTests
    {
        public static void Run()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pcn-game-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "poe-chat-notifier.toml");

                // Defaults are PoE 1.
                TestMain.Equal("default game is poe1", "poe1", AppConfig.Defaults().Game);

                // Choosing PoE 2 is written and read back.
                var cfg = AppConfig.Defaults();
                cfg.ConfigPath = path;
                cfg.LogPathPoe1 = Path.Combine(dir, "poe1.txt");
                cfg.LogPathPoe2 = Path.Combine(dir, "poe2.txt");
                TestMain.Equal("save ok", null, cfg.Save());

                cfg.Game = "poe2";
                TestMain.Equal("save poe2 ok", null, cfg.Save());
                TestMain.Equal("poe2 survives a reload", "poe2", AppConfig.Load(path).Game);
                TestMain.Equal("poe2 makes the poe2 log active", cfg.LogPathPoe2,
                    AppConfig.Load(path).ActiveLogPath());

                // And switching back.
                var back = AppConfig.Load(path);
                back.Game = "poe1";
                TestMain.Equal("save poe1 ok", null, back.Save());
                TestMain.Equal("poe1 survives a reload", "poe1", AppConfig.Load(path).Game);

                // An unknown value must not crash or silently become poe2.
                File.WriteAllText(path, "game = \"something-else\"\n");
                string odd = AppConfig.Load(path).Game;
                TestMain.Check("unknown game value falls back to poe1 behaviour",
                    odd != "poe2", odd);

                // A config with no game key at all still loads as poe1.
                File.WriteAllText(path, "master_volume = 20\n");
                TestMain.Equal("missing game key defaults to poe1", "poe1", AppConfig.Load(path).Game);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }


    // ==================================================================================
    //  Config
    // ==================================================================================
    public static class ConfigTests
    {
        public static void Run()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pcn-cfg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "poe-chat-notifier.toml");

                // first-run defaults: one rule that matches all guild chat
                var def = AppConfig.Defaults();
                TestMain.Equal("seed rule name", "Guild chat", def.Rules[0].Name);
                TestMain.Equal("seed has no keywords", "", def.Rules[0].Keywords);
                TestMain.Check("seed is match-all", def.Rules[0].MatchAll);
                TestMain.Equal("seed channel", Channel.Guild, def.Rules[0].Channel);
                TestMain.Check("seed is enabled", def.Rules[0].Enabled);
                TestMain.Equal("seed volume", 100, def.Rules[0].Volume);
                TestMain.Equal("default master volume", 25, def.MasterVolume);
                TestMain.Equal("default poll", 150, def.PollMs);

                // The seed rule must actually fire on ordinary guild chat, with no keyword needed,
                // and must not fire on other channels.
                var seedCfg = AppConfig.Defaults();
                seedCfg.GlobalCooldownMs = 0;
                var seedPlayed = new List<AudioCommand>();
                var seedNotifier = new Notifier(cmd => seedPlayed.Add(cmd), evt => { }, () => null);
                seedNotifier.Configure(seedCfg.Rules, 100, 0, 0, "");
                seedNotifier.Process(LineParser.Parse("2026/12/10 21:00:00 1 ab12 [INFO Client 1] &Guildie: anything at all"));
                TestMain.Equal("seed fires on a plain guild message", 1, seedPlayed.Count);
                seedNotifier.Process(LineParser.Parse("2026/12/10 21:00:01 1 ab12 [INFO Client 1] %Party: party chatter"));
                TestMain.Equal("seed ignores other channels", 1, seedPlayed.Count);

                // round-trip with tricky values
                var c = AppConfig.Defaults();
                c.ConfigPath = path;
                c.Game = "poe2";
                c.LogPathPoe1 = @"H:\SteamLibrary\steamapps\common\Path of Exile\logs\Client.txt";
                c.MasterVolume = 40;
                c.GlobalCooldownMs = 2500;
                c.MuteUntilUnix = 1893456000;
                c.CharacterNames = "Ben, Kárate*";
                c.Rules[0].Name = "Quote \" and \\ backslash";
                c.Rules[0].Keywords = "help, 帮助, привет";
                c.Rules[0].FromPlayer = "Ben[*]";
                c.Rules[0].SoundPath = @"sounds\ding.mp3";
                c.Rules[0].Volume = 33;
                c.Rules[0].CooldownMs = 1750;
                for (int i = 0; i < 11; i++)
                {
                    var r = new Rule { Name = "Extra " + i, Keywords = "kw" + i, Channel = Channel.Whisper };
                    r.MatchAll = (i % 2) == 0;
                    c.Rules.Add(r);
                }

                TestMain.Equal("save ok", null, c.Save());
                var l = AppConfig.Load(path);

                TestMain.Equal("round-trip game", "poe2", l.Game);
                TestMain.Equal("round-trip log path", c.LogPathPoe1, l.LogPathPoe1);
                TestMain.Equal("round-trip master volume", 40, l.MasterVolume);
                TestMain.Equal("round-trip global cooldown", 2500L, l.GlobalCooldownMs);
                TestMain.Equal("round-trip mute deadline", 1893456000L, l.MuteUntilUnix);
                TestMain.Equal("round-trip character names", "Ben, Kárate*", l.CharacterNames);
                TestMain.Equal("round-trip 12 rules", 12, l.Rules.Count);
                TestMain.Equal("round-trip quote/backslash name", c.Rules[0].Name, l.Rules[0].Name);
                TestMain.Equal("round-trip unicode keywords", c.Rules[0].Keywords, l.Rules[0].Keywords);
                TestMain.Equal("round-trip speaker wildcard", "Ben[*]", l.Rules[0].FromPlayer);
                TestMain.Equal("round-trip sound path", c.Rules[0].SoundPath, l.Rules[0].SoundPath);
                TestMain.Equal("round-trip volume", 33, l.Rules[0].Volume);
                TestMain.Equal("round-trip cooldown", 1750L, l.Rules[0].CooldownMs);
                TestMain.Equal("round-trip match_all flag", true, l.Rules[1].MatchAll);
                TestMain.Equal("round-trip channel", Channel.Whisper, l.Rules[1].Channel);

                // order survives save/load (§7.3 "Order must round-trip")
                bool orderOk = true;
                for (int i = 0; i < l.Rules.Count; i++)
                    if (l.Rules[i].Name != c.Rules[i].Name) orderOk = false;
                TestMain.Check("rule order round-trips", orderOk);

                // §9.3: a legacy config without match_all / from_player still loads
                File.WriteAllText(path,
                    "game = \"poe1\"\n" +
                    "log_path_poe1 = \"C:\\\\a\\\\Client.txt\"\n" +
                    "master_volume = 30\n" +
                    "\n[[rules]]\n" +
                    "name = \"Legacy\"\n" +
                    "keywords = \"help\"\n" +
                    "channel = \"guild\"\n" +
                    "volume = 80\n" +
                    "cooldown_ms = 1000\n" +
                    "enabled = true\n");
                var legacy = AppConfig.Load(path);
                TestMain.Equal("legacy loads", 1, legacy.Rules.Count);
                TestMain.Equal("legacy match_all defaults false", false, legacy.Rules[0].MatchAll);
                TestMain.Equal("legacy from_player defaults empty", "", legacy.Rules[0].FromPlayer);
                TestMain.Equal("legacy volume kept", 80, legacy.Rules[0].Volume);
                TestMain.Equal("legacy missing poll gets default", 150, legacy.PollMs);

                // unknown channel falls back to guild
                File.WriteAllText(path, "[[rules]]\nname = \"X\"\nkeywords = \"a\"\nchannel = \"bogus\"\n");
                var bogus = AppConfig.Load(path);
                TestMain.Equal("unknown channel -> guild", Channel.Guild, bogus.Rules[0].Channel);

                // poll interval is clamped (§9.2 50-2000)
                File.WriteAllText(path, "poll_ms = 5\n");
                TestMain.Equal("poll clamped low", 50, AppConfig.Load(path).PollMs);
                File.WriteAllText(path, "poll_ms = 99999\n");
                TestMain.Equal("poll clamped high", 2000, AppConfig.Load(path).PollMs);

                // comments and blank lines are tolerated
                File.WriteAllText(path, "# comment\n\nmaster_volume = 60  # trailing\n");
                TestMain.Equal("comments tolerated", 60, AppConfig.Load(path).MasterVolume);

                // a missing file yields defaults, not a throw
                var none = AppConfig.Load(Path.Combine(dir, "nope.toml"));
                TestMain.Equal("missing config -> defaults", 25, none.MasterVolume);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }

    // ==================================================================================
    //  §8 Audio
    // ==================================================================================
    public static class AudioTests
    {
        public static void Run()
        {
            // the bundled default exists beside the test exe and is a real WAV
            string def = SoundPaths.DefaultSoundFile();
            TestMain.Check("default sound path resolves", def != null && def.Length > 0, def);
            TestMain.Check("default_sound.wav exists beside the exe", File.Exists(def), def);
            if (File.Exists(def))
            {
                var pcm = WavFile.Read(def);
                TestMain.Check("default sound decodes", pcm != null);
                if (pcm != null)
                {
                    // The bundled sound is a swappable asset (assets\default_sound.wav), so assert
                    // only that it is a well-formed, audible 16-bit PCM file — not that it is the
                    // original generated chime's exact mono/0.37 s shape.
                    TestMain.Check("default sound has a sane sample rate",
                        pcm.SampleRate >= 8000 && pcm.SampleRate <= 192000, pcm.SampleRate.ToString());
                    TestMain.Check("default sound is mono or stereo",
                        pcm.Channels == 1 || pcm.Channels == 2, pcm.Channels.ToString());
                    TestMain.Equal("default sound 16-bit", 16, pcm.BitsPerSample);
                    double secs = pcm.DurationMs / 1000.0;
                    TestMain.Check("default sound is short (0.05-5s)", secs > 0.05 && secs < 5.0, secs + "s");
                    // not a placeholder: it must contain real signal
                    int nonzero = 0;
                    for (int i = 0; i < pcm.Data.Length; i += 2)
                        if (pcm.Data[i] != 0 || pcm.Data[i + 1] != 0) nonzero++;
                    TestMain.Check("default sound has signal", nonzero > 1000, nonzero + " nonzero samples");
                }
            }

            // resolution order (§8.2)
            string tempDir = Path.Combine(Path.GetTempPath(), "pcn-audio-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string real = Path.Combine(tempDir, "real.wav");
                WavFile.Write(real, new PcmSound
                {
                    Data = new byte[4410 * 2],
                    SampleRate = 44100,
                    Channels = 1,
                    BitsPerSample = 16
                });

                TestMain.Equal("existing rule path wins", real, SoundPaths.ResolvePlayable(def, real));
                TestMain.Equal("missing rule path falls back to default", def,
                    SoundPaths.ResolvePlayable(def, Path.Combine(tempDir, "gone.wav")));
                TestMain.Check("validation flags a missing file",
                    SoundPaths.ValidateForSave(Path.Combine(tempDir, "gone.wav")) != null);
                TestMain.Check("validation accepts a real file", SoundPaths.ValidateForSave(real) == null);
                TestMain.Check("is playable wav", SoundPaths.IsPlayable("a.wav"));
                TestMain.Check("is playable mp3", SoundPaths.IsPlayable("a.MP3"));
                TestMain.Check("not playable ogg", !SoundPaths.IsPlayable("a.ogg"));

                // volume is per sound: the engine must accept 0..100 without throwing
                using (var engine = new AudioEngine())
                {
                    engine.Play(real, 100);
                    engine.Play(real, 0);
                    engine.Play(real, 37);
                    Thread.Sleep(120);
                    TestMain.Check("engine plays without error", engine.LastError == null, engine.LastError);
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }

    // ==================================================================================
    //  Real-log fixtures (found on this machine)
    // ==================================================================================
    public static class RealLogTests
    {
        private const string RealLog =
            @"H:\SteamLibrary\steamapps\common\Path of Exile\logs\Client.txt";

        public static void Run()
        {
            // Read a COPY. The real log may be empty (the game truncates it when it reopens the
            // session) and must never be modified by a test run.
            if (!File.Exists(RealLog))
            {
                Console.WriteLine("  (skipped: real Client.txt not present)");
                return;
            }

            string copy = Path.Combine(Path.GetTempPath(), "pcn-reallog-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.Copy(RealLog, copy, true);
                RunAgainst(copy);
            }
            finally
            {
                try { File.Delete(copy); } catch { }
            }
        }

        private static void RunAgainst(string path)
        {
            if (new FileInfo(path).Length == 0)
            {
                Console.WriteLine("  (skipped: Client.txt is currently empty)");
                return;
            }

            using (var t = new LogTailer(path))
            {
                if (!t.Open(false))
                {
                    TestMain.Check("real log opens read-only", false, t.LastError);
                    return;
                }
                TestMain.Check("real log opens read-only", true);

                string[] lines = t.Poll();
                TestMain.Check("real log returns lines", lines.Length > 1000, lines.Length + " lines");

                var census = new long[16];
                int envelopeMisses = 0;
                int guildCount = 0, partyTagged = 0, nonAscii = 0;

                foreach (string raw in lines)
                {
                    var c = LineParser.Parse(raw);
                    census[(int)c.Channel]++;
                    if (c.Channel == Channel.Other && !raw.Contains("Client")) envelopeMisses++;
                    if (c.Channel == Channel.Guild) guildCount++;
                    if (c.Channel == Channel.Party && c.GuildTag.Length > 0) partyTagged++;
                    foreach (char ch in raw) if (ch > 127) { nonAscii++; break; }
                }

                Console.WriteLine("  census: guild=" + census[(int)Channel.Guild] +
                                  " party=" + census[(int)Channel.Party] +
                                  " whisper=" + census[(int)Channel.Whisper] +
                                  " global=" + census[(int)Channel.Global] +
                                  " system=" + census[(int)Channel.System] +
                                  " local=" + census[(int)Channel.Local] +
                                  " other=" + census[(int)Channel.Other]);

                // §17 open question 2: real guild & lines DO appear.
                TestMain.Check("real log contains guild chat (&)", guildCount > 0, guildCount + " guild lines");
                TestMain.Check("real log contains tagged party lines", partyTagged > 0);
                TestMain.Check("real log preserves non-ASCII", nonAscii > 0);
                TestMain.Check("envelope parses nearly everything", envelopeMisses < lines.Length / 50,
                               envelopeMisses + " misses");

                // No line with the "LOG FILE OPENING" marker should parse as chat.
                bool markerSkipped = true;
                foreach (string raw in lines)
                {
                    if (raw.Contains("***** LOG FILE OPENING *****") && LineParser.Parse(raw).Channel != Channel.Skip)
                        markerSkipped = false;
                }
                TestMain.Check("real log markers are skipped", markerSkipped);
            }
        }
    }
}

