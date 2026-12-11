using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PoeChatNotifier
{
    /// <summary>
    /// Whole-word, case-insensitive keyword matching (build.md §5).
    ///
    /// Implemented without regex so that .NET Framework's engine and any Unicode oddity cannot
    /// change the rules: a keyword hits only when the characters immediately before and after it
    /// are not word characters (letter, digit, or underscore). This is the manual-boundary scheme
    /// the Rust original had to use precisely because its `regex` crate has no look-around (§5.2),
    /// so this implementation is behaviourally identical to it by construction rather than by
    /// relying on .NET look-behind semantics for CJK/Cyrillic.
    /// </summary>
    public sealed class KeywordMatcher
    {
        /// <summary>Bare "*" is a catch-all. Anything else is literal text.</summary>
        public bool MatchAll { get; private set; }

        private readonly string[] _keywords; // already lower-cased, non-empty

        private KeywordMatcher(bool matchAll, string[] keywords)
        {
            MatchAll = matchAll;
            _keywords = keywords;
        }

        public static KeywordMatcher Compile(string keywords)
        {
            // §5.3: '*' must be recognised BEFORE any escaping/processing, and only a *bare* '*'
            // is a wildcard. "a*b" stays a literal keyword.
            var list = new List<string>();
            bool matchAll = false;

            if (!string.IsNullOrEmpty(keywords))
            {
                string[] parts = keywords.Split(',');
                foreach (string rawPart in parts)
                {
                    string k = rawPart.Trim();
                    if (k.Length == 0) continue;
                    if (k == "*")
                    {
                        matchAll = true;
                        continue;
                    }
                    list.Add(k.ToLowerInvariant());
                }
            }

            return new KeywordMatcher(matchAll, list.ToArray());
        }

        public int KeywordCount { get { return _keywords.Length; } }

        public bool IsEmpty { get { return !MatchAll && _keywords.Length == 0; } }

        public bool IsMatch(string message)
        {
            if (MatchAll) return true;
            if (_keywords.Length == 0) return false;
            if (string.IsNullOrEmpty(message)) return false;

            string text = message.ToLowerInvariant();

            for (int i = 0; i < _keywords.Length; i++)
            {
                string kw = _keywords[i];
                int from = 0;
                while (true)
                {
                    int at = text.IndexOf(kw, from, StringComparison.Ordinal);
                    if (at < 0) break;
                    int end = at + kw.Length;
                    bool beforeOk = at == 0 || !IsWordChar(text[at - 1]);
                    bool afterOk = end >= text.Length || !IsWordChar(text[end]);
                    if (beforeOk && afterOk) return true;
                    from = at + 1;
                }
            }
            return false;
        }

        /// <summary>Word char = Unicode letter or digit, or '_' (§5.2).</summary>
        public static bool IsWordChar(char c)
        {
            if (c == '_') return true;
            if (char.IsLetterOrDigit(c)) return true;
            // Letters outside the BMP (e.g. rare CJK ideographs) arrive as surrogate pairs;
            // treat any surrogate as part of a word so we never split a real character.
            return char.IsSurrogate(c);
        }
    }

    /// <summary>
    /// Speaker filter ("From player", build.md §6).
    ///
    /// Deliberately NOT a regex: PoE names legally contain '[', ']', '.', '(' — a regex would read
    /// "Ben[King]" as a character class and silently match nothing (§6.2). Only '*' is special.
    /// </summary>
    public sealed class SpeakerMatcher
    {
        /// <summary>Empty pattern = anyone.</summary>
        public bool IsAnyone { get; private set; }

        private readonly string[] _patterns; // lower-cased
        private readonly bool _wantsNameless;

        private SpeakerMatcher(bool anyone, string[] patterns, bool wantsNameless)
        {
            IsAnyone = anyone;
            _patterns = patterns;
            _wantsNameless = wantsNameless;
        }

        public static SpeakerMatcher Compile(string fromPlayer)
        {
            var pats = new List<string>();
            bool nameless = false;

            if (!string.IsNullOrEmpty(fromPlayer))
            {
                foreach (string part in fromPlayer.Split(','))
                {
                    string p = part.Trim();
                    if (p.Length == 0) continue;
                    // An explicit "*" catch-all also matches lines where the client omitted the name
                    // for privacy (§6.3).
                    if (p == "*") nameless = true;
                    pats.Add(p.ToLowerInvariant());
                }
            }

            return new SpeakerMatcher(pats.Count == 0, pats.ToArray(), nameless);
        }

        /// <summary>
        /// §6.3: when the log omits the speaker name, a rule naming specific players must NOT fire.
        /// Only an explicit "*" catch-all should.
        /// </summary>
        public bool IsMatch(string name)
        {
            if (IsAnyone) return true;
            if (string.IsNullOrEmpty(name)) return _wantsNameless;

            string n = name.ToLowerInvariant();
            for (int i = 0; i < _patterns.Length; i++)
            {
                if (GlobMatchWildcardOnly(_patterns[i], n)) return true;
            }
            return false;
        }

        /// <summary>
        /// Glob where only '*' is special: it matches any run of characters (including none).
        /// Every other character, including '.', '[', ']', '(', ')', is literal.
        /// </summary>
        public static bool GlobMatchWildcardOnly(string pattern, string text)
        {
            int p = 0, t = 0;
            int starP = -1, starT = 0;

            while (t < text.Length)
            {
                if (p < pattern.Length && pattern[p] == '*')
                {
                    starP = p++;
                    starT = t;
                }
                else if (p < pattern.Length && pattern[p] == text[t])
                {
                    p++;
                    t++;
                }
                else if (starP >= 0)
                {
                    p = starP + 1;
                    t = ++starT;
                }
                else
                {
                    return false;
                }
            }
            while (p < pattern.Length && pattern[p] == '*') p++;
            return p == pattern.Length;
        }
    }
}
