using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PoeChatNotifier
{
    /// <summary>One notification rule (build.md §7.1).</summary>
    public sealed class Rule
    {
        public string Name = "New rule";
        public string Keywords = "";
        public Channel Channel = Channel.Guild;
        public bool MatchAll;
        public string FromPlayer = "";
        public string SoundPath = "";
        public int Volume = 100;
        public long CooldownMs = 1000;
        public bool Enabled = true;

        public Rule Clone()
        {
            var r = (Rule)MemberwiseClone();
            return r;
        }

        /// <summary>
        /// The seed rule created on first run and whenever the last rule is deleted.
        ///
        /// Deliberately a "match all" rule on guild chat rather than one keyed on a particular word:
        /// the point of the app is to not miss guild chat, so out of the box every guild message
        /// pings, and the user narrows it down from there if they want.
        /// </summary>
        public static Rule Seed()
        {
            return new Rule
            {
                Name = "Guild chat",
                Keywords = "",
                MatchAll = true,
                Channel = Channel.Guild,
                Volume = 100,
                CooldownMs = 1000,
                Enabled = true
            };
        }

        /// <summary>One readable summary for the list row, e.g. "help · guild · from Ben" (§10.2).</summary>
        public string Summary()
        {
            var sb = new StringBuilder();
            sb.Append(MatchAll ? "* (match all)" : (Keywords.Length == 0 ? "(no keywords)" : Keywords));
            sb.Append(" · ");
            sb.Append(ChannelToString(Channel));
            if (!string.IsNullOrEmpty(FromPlayer))
            {
                sb.Append(" · from ");
                sb.Append(FromPlayer);
            }
            return sb.ToString();
        }

        public static string ChannelToString(Channel c)
        {
            return c.ToString().ToLowerInvariant();
        }

        public static bool TryParseChannel(string s, out Channel c)
        {
            c = Channel.Any;
            if (s == null) return false;
            s = s.Trim().ToLowerInvariant();
            foreach (Channel v in new[] { Channel.Any, Channel.Guild, Channel.Party, Channel.Whisper,
                                          Channel.Trade, Channel.Global, Channel.Local, Channel.System, Channel.Other })
            {
                if (ChannelToString(v) == s) { c = v; return true; }
            }
            return false;
        }

        public bool AppliesTo(Channel c)
        {
            return Channel == Channel.Any ? c != Channel.Skip : Channel == c;
        }
    }

    /// <summary>
    /// Application configuration (build.md §9). Persisted as TOML: human-editable, no encoding
    /// pitfalls. There is no TOML library in .NET Framework, so <see cref="Toml"/> below is a
    /// deliberately small reader/writer for exactly the shapes this file uses.
    /// </summary>
    public sealed class AppConfig
    {
        // Global settings (§9.2)
        public string Game = "poe1";
        public string LogPathPoe1 = "";
        public string LogPathPoe2 = "";
        public int PollMs = 150;
        public int MasterVolume = 25;
        public long GlobalCooldownMs = 1000;
        public bool StartWatchingOnLaunch = true;
        public bool DebugLog;
        public bool MinimizeToTray = true;
        public long MuteUntilUnix;

        /// <summary>
        /// The player's own character name(s), comma-separated. Lines whose speaker is one of these
        /// are ignored entirely: no rule fires, no sound plays, and nothing is written to the match
        /// log. This is what stops a rule from notifying you about your own messages, e.g. a
        /// "match all" rule on the party channel firing every time you speak.
        ///
        /// Matching is case-insensitive and exact. A trailing "*" is honoured so people can list
        /// a character whose level-suffix they do not want to type.
        /// </summary>
        public string CharacterNames = "";

        /// <summary>
        /// Colour scheme id: "sand" (default), "slate", "night" or "ember". See <see cref="UiTheme"/>.
        /// Unknown values fall back to the default rather than failing to load.
        /// </summary>
        public string Theme = "sand";

        public List<Rule> Rules = new List<Rule>();

        /// <summary>Path the config was loaded from / will be saved to.</summary>
        public string ConfigPath = "";

        public string ActiveLogPath()
        {
            string p = Game == "poe2" ? LogPathPoe2 : LogPathPoe1;
            if (!string.IsNullOrEmpty(p)) return p;
            // Fall back to the other game's path if only that one is set, so a single-path user
            // who flips the radio is not left watching nothing.
            return Game == "poe2" ? LogPathPoe1 : LogPathPoe2;
        }

        public void SetActiveLogPath(string path)
        {
            if (Game == "poe2") LogPathPoe2 = path; else LogPathPoe1 = path;
        }

        public static AppConfig Defaults()
        {
            var c = new AppConfig();
            c.Rules.Add(Rule.Seed());
            return c;
        }

        public static AppConfig Load(string path)
        {
            var cfg = new AppConfig();
            cfg.ConfigPath = path;

            string text;
            try
            {
                if (!File.Exists(path)) return cfg;
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch
            {
                return cfg;
            }

            var doc = Toml.Parse(text);

            cfg.Game = doc.GetString("game", cfg.Game);
            cfg.LogPathPoe1 = doc.GetString("log_path_poe1", cfg.LogPathPoe1);
            cfg.LogPathPoe2 = doc.GetString("log_path_poe2", cfg.LogPathPoe2);
            cfg.PollMs = Clamp((int)doc.GetLong("poll_ms", cfg.PollMs), 50, 2000);
            cfg.MasterVolume = Clamp((int)doc.GetLong("master_volume", cfg.MasterVolume), 0, 100);
            cfg.GlobalCooldownMs = Math.Max(0, doc.GetLong("global_cooldown_ms", cfg.GlobalCooldownMs));
            cfg.StartWatchingOnLaunch = doc.GetBool("start_watching_on_launch", cfg.StartWatchingOnLaunch);
            cfg.DebugLog = doc.GetBool("debug_log", cfg.DebugLog);
            cfg.MinimizeToTray = doc.GetBool("minimize_to_tray", cfg.MinimizeToTray);
            cfg.MuteUntilUnix = doc.GetLong("mute_until_unix", cfg.MuteUntilUnix);
            cfg.CharacterNames = doc.GetString("character_names", cfg.CharacterNames);
            cfg.Theme = doc.GetString("theme", cfg.Theme);

            foreach (var table in doc.Tables)
            {
                if (!string.Equals(table.Name, "rules", StringComparison.OrdinalIgnoreCase)) continue;

                var r = new Rule();
                // Only name/keywords/channel are required historically; everything else defaults,
                // so configs written before match_all/from_player existed still load (§9.3).
                r.Name = table.GetString("name", r.Name);
                r.Keywords = table.GetString("keywords", r.Keywords);
                string chs = table.GetString("channel", "guild");
                Channel ch;
                r.Channel = Rule.TryParseChannel(chs, out ch) ? ch : Channel.Guild;
                r.MatchAll = table.GetBool("match_all", false);
                r.FromPlayer = table.GetString("from_player", "");
                r.SoundPath = table.GetString("sound_path", "");
                r.Volume = Clamp((int)table.GetLong("volume", 100), 0, 100);
                r.CooldownMs = Math.Max(0, table.GetLong("cooldown_ms", 1000));
                r.Enabled = table.GetBool("enabled", true);

                cfg.Rules.Add(r);
            }

            return cfg;
        }

        /// <summary>Save to <see cref="ConfigPath"/>. Returns null on success, else an error message.</summary>
        public string Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(ConfigPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(ConfigPath, ToToml(), new UTF8Encoding(false));
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        public string ToToml()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# PoE Chat Notifier configuration");
            sb.AppendLine("# Human-editable. The app rewrites this file when settings change.");
            sb.AppendLine();
            sb.AppendFormat("game = \"{0}\"", Toml.Escape(Game)).AppendLine();
            sb.AppendFormat("log_path_poe1 = \"{0}\"", Toml.Escape(LogPathPoe1)).AppendLine();
            sb.AppendFormat("log_path_poe2 = \"{0}\"", Toml.Escape(LogPathPoe2)).AppendLine();
            sb.AppendFormat("poll_ms = {0}", PollMs.ToString(CultureInfo.InvariantCulture)).AppendLine();
            sb.AppendFormat("master_volume = {0}", MasterVolume.ToString(CultureInfo.InvariantCulture)).AppendLine();
            sb.AppendFormat("global_cooldown_ms = {0}", GlobalCooldownMs.ToString(CultureInfo.InvariantCulture)).AppendLine();
            sb.AppendFormat("start_watching_on_launch = {0}", StartWatchingOnLaunch ? "true" : "false").AppendLine();
            sb.AppendFormat("debug_log = {0}", DebugLog ? "true" : "false").AppendLine();
            sb.AppendFormat("minimize_to_tray = {0}", MinimizeToTray ? "true" : "false").AppendLine();
            sb.AppendFormat("mute_until_unix = {0}", MuteUntilUnix.ToString(CultureInfo.InvariantCulture)).AppendLine();
            sb.AppendFormat("character_names = \"{0}\"", Toml.Escape(CharacterNames)).AppendLine();
            sb.AppendFormat("theme = \"{0}\"", Toml.Escape(Theme)).AppendLine();

            foreach (var r in Rules)
            {
                sb.AppendLine();
                sb.AppendLine("[[rules]]");
                sb.AppendFormat("name = \"{0}\"", Toml.Escape(r.Name)).AppendLine();
                sb.AppendFormat("keywords = \"{0}\"", Toml.Escape(r.Keywords)).AppendLine();
                sb.AppendFormat("channel = \"{0}\"", Rule.ChannelToString(r.Channel)).AppendLine();
                sb.AppendFormat("match_all = {0}", r.MatchAll ? "true" : "false").AppendLine();
                sb.AppendFormat("from_player = \"{0}\"", Toml.Escape(r.FromPlayer)).AppendLine();
                sb.AppendFormat("sound_path = \"{0}\"", Toml.Escape(r.SoundPath)).AppendLine();
                sb.AppendFormat("volume = {0}", r.Volume.ToString(CultureInfo.InvariantCulture)).AppendLine();
                sb.AppendFormat("cooldown_ms = {0}", r.CooldownMs.ToString(CultureInfo.InvariantCulture)).AppendLine();
                sb.AppendFormat("enabled = {0}", r.Enabled ? "true" : "false").AppendLine();
            }

            return sb.ToString();
        }

        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }

    /// <summary>
    /// A minimal TOML reader/writer covering the shapes this config uses: root key/value pairs,
    /// [[array-of-tables]] entries, strings with basic escapes, integers, booleans.
    /// Not a general TOML implementation, and deliberately so.
    /// </summary>
    public static class Toml
    {
        public sealed class Table
        {
            public string Name = "";
            public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public string GetString(string key, string def)
            {
                string v;
                return Values.TryGetValue(key, out v) ? v : def;
            }

            public long GetLong(string key, long def)
            {
                string v;
                if (!Values.TryGetValue(key, out v)) return def;
                long n;
                return long.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : def;
            }

            public bool GetBool(string key, bool def)
            {
                string v;
                if (!Values.TryGetValue(key, out v)) return def;
                v = v.Trim();
                if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) return false;
                long n;
                if (long.TryParse(v, out n)) return n != 0;
                return def;
            }
        }

        public sealed class Document
        {
            public readonly Table Root = new Table();
            public readonly List<Table> Tables = new List<Table>();

            public string GetString(string k, string d) { return Root.GetString(k, d); }
            public long GetLong(string k, long d) { return Root.GetLong(k, d); }
            public bool GetBool(string k, bool d) { return Root.GetBool(k, d); }
        }

        public static Document Parse(string text)
        {
            var doc = new Document();
            Table current = doc.Root;

            using (var reader = new StringReader(text ?? ""))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string s = line.Trim();
                    if (s.Length == 0) continue;
                    if (s[0] == '#') continue;

                    if (s.StartsWith("[[", StringComparison.Ordinal))
                    {
                        int close = s.IndexOf("]]", StringComparison.Ordinal);
                        if (close < 0) continue;
                        var t = new Table();
                        t.Name = s.Substring(2, close - 2).Trim();
                        doc.Tables.Add(t);
                        current = t;
                        continue;
                    }

                    if (s[0] == '[')
                    {
                        // Single [table] sections are not used by this file; skip them.
                        current = doc.Root;
                        continue;
                    }

                    int eq = IndexOfUnquoted(s, '=');
                    if (eq <= 0) continue;
                    string key = s.Substring(0, eq).Trim();
                    string rest = s.Substring(eq + 1).Trim();
                    current.Values[key] = ParseValue(rest);
                }
            }
            return doc;
        }

        private static int IndexOfUnquoted(string s, char target)
        {
            bool inStr = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (inStr)
                {
                    if (c == '\\') { i++; continue; }
                    if (c == '"') inStr = false;
                }
                else
                {
                    if (c == '"') inStr = true;
                    else if (c == target) return i;
                }
            }
            return -1;
        }

        private static string ParseValue(string rest)
        {
            if (rest.Length == 0) return "";

            if (rest[0] == '"')
            {
                var sb = new StringBuilder();
                int i = 1;
                for (; i < rest.Length; i++)
                {
                    char c = rest[i];
                    if (c == '\\' && i + 1 < rest.Length)
                    {
                        char n = rest[++i];
                        switch (n)
                        {
                            case 'n': sb.Append('\n'); break;
                            case 't': sb.Append('\t'); break;
                            case 'r': sb.Append('\r'); break;
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case 'u':
                                if (i + 4 < rest.Length)
                                {
                                    int code;
                                    if (int.TryParse(rest.Substring(i + 1, 4), NumberStyles.HexNumber,
                                                     CultureInfo.InvariantCulture, out code))
                                    {
                                        sb.Append((char)code);
                                        i += 4;
                                    }
                                }
                                break;
                            default: sb.Append(n); break;
                        }
                    }
                    else if (c == '"')
                    {
                        break;
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                // Strip a trailing comment after the closing quote.
                return sb.ToString();
            }

            // Bare token: strip a trailing comment.
            int hash = rest.IndexOf('#');
            if (hash >= 0) rest = rest.Substring(0, hash);
            return rest.Trim();
        }

        public static string Escape(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }
}
