using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PoeChatNotifier
{
    /// <summary>Channel taxonomy (build.md §4). Order matters: it is the dropdown order.</summary>
    public enum Channel
    {
        Any = 0,
        Guild,
        Party,
        Whisper,
        Trade,
        Global,
        Local,
        System,
        Other,
        Skip
    }

    /// <summary>One parsed chat line.</summary>
    public sealed class ChatLine
    {
        public Channel Channel;
        /// <summary>Sender name; empty when the client omits names (privacy) or the line is system.</summary>
        public string Name = "";
        /// <summary>Message body; for system lines, the text after ": ".</summary>
        public string Message = "";
        /// <summary>Guild tag when the client rendered one, e.g. "HU" in a whisper or "&lt;GUILD&gt;" in guild chat.</summary>
        public string GuildTag = "";
        /// <summary>Whisper direction word as it appeared (localized), e.g. "From", "От кого". Empty otherwise.</summary>
        public string Direction = "";
        /// <summary>Timestamp as it appeared in the log (local time), or empty for skipped lines.</summary>
        public string Timestamp = "";
        /// <summary>The raw line, for logging and debugging.</summary>
        public string Raw = "";

        public override string ToString()
        {
            return Channel.ToString().ToLowerInvariant() + " " + (Name.Length > 0 ? Name + ": " : "") + Message;
        }
    }

    /// <summary>
    /// Parses one raw log line into a <see cref="ChatLine"/>.
    /// This is the most correctness-critical class in the app; see build.md §3 for the contract.
    /// </summary>
    public static class LineParser
    {
        // Envelope: YYYY/MM/DD HH:MM:SS <uptime_ms> <short_token> [LEVEL Client <pid>] <payload>
        // The two middle tokens are opaque and MUST NOT be width-constrained (§3.1): token widths
        // range from 2 to 8 hex chars.
        private static readonly Regex Envelope = new Regex(
            @"^(\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2}) \d+ [0-9a-fA-F]+ \[(\w+) Client (\d+)\] (.*)$",
            RegexOptions.CultureInvariant);

        // Chat message: [sigil][<GuildTag> ][name]: message
        // Group 3 is [^:]+ on purpose: real names contain CJK, †, ñ, spaces, brackets, dots (§3.3).
        private static readonly Regex Chat = new Regex(
            @"^([#$%&])?(?:<(.+?)> )?([^:]+): (.*)$",
            RegexOptions.CultureInvariant);

        // Whisper: "@" + direction (localized, possibly two words, possibly followed by a <tag>) +
        // the sender name up to the first colon. Anchoring greedily from the left keeps the name
        // as the last colon-free token; a lazy "\S+" would swallow the second direction word (§3.4).
        private static readonly Regex Whisper = new Regex(
            @"^@(.*) ([^:]+): (.*)$",
            RegexOptions.CultureInvariant);

        // Trailing guild tag on the whisper head, e.g. "кому <$$HU$$>".
        private static readonly Regex TrailingTag = new Regex(
            @"^(.*) <([^>]+)>$", RegexOptions.CultureInvariant);

        public const string LogFileOpening = "***** LOG FILE OPENING *****";

        /// <summary>Parse a single raw line (no line terminator).</summary>
        public static ChatLine Parse(string raw)
        {
            var line = new ChatLine();
            line.Raw = raw ?? "";

            string s = raw ?? "";

            // §3.7: filter the marker before parsing — it has no timestamp, so it never matches.
            if (s.IndexOf(LogFileOpening, StringComparison.Ordinal) >= 0)
            {
                line.Channel = Channel.Skip;
                return line;
            }

            Match env = Envelope.Match(s);
            if (!env.Success)
            {
                // A line without an envelope is "other": counted, never matched.
                line.Channel = Channel.Other;
                line.Message = s;
                return line;
            }

            line.Timestamp = env.Groups[1].Value;
            string payload = env.Groups[4].Value;

            // §3.6 — THE trap: a leading ": " means SYSTEM. Never local chat. Otherwise
            // "NeverAloneItIn has joined the area." reads as a player named NeverAloneItIn.
            if (payload.StartsWith(": ", StringComparison.Ordinal))
            {
                line.Channel = Channel.System;
                line.Message = payload.Substring(2);
                return line;
            }

            // §3.4 — whispers are structurally different: the direction word is localized and
            // may be one or two words, and a guild tag may follow it.
            if (payload.StartsWith("@", StringComparison.Ordinal))
            {
                Match w = Whisper.Match(payload);
                if (w.Success)
                {
                    string head = w.Groups[1].Value;   // e.g. "From", "От кого", "Кому кого <$$HU$$>"
                    string name = w.Groups[2].Value;
                    string msg = w.Groups[3].Value;

                    string dir = head;
                    string tag = "";
                    Match t = TrailingTag.Match(head);
                    if (t.Success)
                    {
                        dir = t.Groups[1].Value;
                        tag = t.Groups[2].Value;
                    }

                    line.Channel = Channel.Whisper;
                    line.Direction = dir.Trim();
                    line.GuildTag = tag;
                    line.Name = name.Trim();
                    line.Message = msg;
                    return line;
                }
                // Malformed whisper: fall through to "other" (counted, never matched).
                line.Channel = Channel.Other;
                line.Message = payload;
                return line;
            }

            Match c = Chat.Match(payload);
            if (c.Success)
            {
                string sigil = c.Groups[1].Value;
                string tag = c.Groups[2].Value;
                string name = c.Groups[3].Value;
                string msg = c.Groups[4].Value;

                // Guard: a bare "name: text" payload with no sigil is LOCAL CHAT ONLY IF it really
                // looks like a speaker. A real Client.txt contains ~25,000 engine lines shaped
                // exactly like "Tile hash: 2960360181" or "[Art/...rig.ast] Bone: phys_skinned_X
                // has no vertex influences"; a naive pattern reads the first as play from "Tile
                // hash". Those must be "other", not "local".
                //
                // Critically, NPC dialogue ("Piety: Ignorance brought you here, sister.") parses
                // identically and IS local chat, so the filter must key on the speaker shape and
                // message shape, not on capitalization.
                if (sigil.Length == 0 && !LooksLikePlayerOrNpc(name))
                {
                    line.Channel = Channel.Other;
                    line.Message = payload;
                    return line;
                }

                line.Name = name.Trim();
                line.GuildTag = tag;
                line.Message = msg;

                switch (sigil)
                {
                    case "#": line.Channel = Channel.Global; break;
                    case "$": line.Channel = Channel.Trade; break;
                    case "%": line.Channel = Channel.Party; break;
                    case "&": line.Channel = Channel.Guild; break;
                    default: line.Channel = Channel.Local; break;
                }
                return line;
            }

            line.Channel = Channel.Other;
            line.Message = payload;
            return line;
        }

        /// <summary>
        /// True when the text before the colon can plausibly be a chat speaker (a player or an NPC).
        ///
        /// Deliberately conservative in the OTHER direction: misclassifying engine noise as local
        /// is worse than the reverse, because local rules ("Trade accepted", NPC barks) are a real
        /// use case and would otherwise fire on every log line.
        /// </summary>
        private static bool LooksLikePlayerOrNpc(string preColon)
        {
            string s = preColon.Trim();
            if (s.Length == 0)
            {
                return false;
            }

            // PoE names never contain brackets; engine tags always do ([JOB], [D3D12], [Art/...]).
            if (s.IndexOf('[') >= 0 || s.IndexOf(']') >= 0 || s.IndexOf('(') >= 0 || s.IndexOf(')') >= 0)
            {
                return false;
            }
            if (s.IndexOf('/') >= 0 || s.IndexOf('\\') >= 0)
            {
                return false;
            }

            char first = s[0];
            bool firstUpper = char.IsUpper(first);
            bool nonAscii = first > 127;
            bool shortLowerName = s.Length <= 12 && IsAllLowerAscii(s);

            // A speaker always starts with a capital, an NPC short name (ty, veil, stus) or a
            // non-ASCII glyph. Anything else (all-lowercase dotted engine keys) is not chat.
            if (!firstUpper && !nonAscii && !shortLowerName)
            {
                return false;
            }

            // Multi-word engine keys are written in ALL CAPS ("ALTERNATE TREE JEWEL").
            if (s.IndexOf(' ') >= 0 && s.Length > 1 && IsAllUpperAscii(s))
            {
                return false;
            }

            // Engine noun phrases put a lowercase word last ("Tile hash", "Doodad hash",
            // "Successfully allocated passive skill id"). A real name is a single token that starts
            // with a capital, or a multi-token name whose last token is ALSO capitalised
            // ("General Marceus Lioneye", "Mora of Umbra").
            if (s.IndexOf(' ') >= 0)
            {
                int lastSpace = s.LastIndexOf(' ');
                char lastFirst = s[lastSpace + 1];
                bool lastCapital = char.IsUpper(lastFirst) || lastFirst > 127 || lastFirst == '\'';
                if (!lastCapital)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsAllUpperAscii(string s)
        {
            bool anyLetter = false;
            foreach (char c in s)
            {
                if (c >= 'a' && c <= 'z') return false;
                if (c >= 'A' && c <= 'Z') anyLetter = true;
            }
            return anyLetter;
        }

        private static bool IsAllLowerAscii(string s)
        {
            foreach (char c in s)
            {
                if (c >= 'A' && c <= 'Z') return false;
                if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '_') return false;
            }
            return true;
        }

        /// <summary>Parse a list of raw lines. Convenience for tests and fixtures.</summary>
        public static List<ChatLine> ParseAll(IEnumerable<string> lines)
        {
            var r = new List<ChatLine>();
            foreach (string l in lines) r.Add(Parse(l));
            return r;
        }
    }
}
