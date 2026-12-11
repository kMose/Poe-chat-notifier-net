using System;
using System.Collections.Generic;

namespace PoeChatNotifier
{
    /// <summary>
    /// The fixed mute durations offered in the UI and the tray menu. Kept in one place so the tray
    /// submenu and the settings window cannot drift apart.
    /// </summary>
    public static class MuteOptions
    {
        public sealed class Option
        {
            public readonly string Label;
            public readonly TimeSpan Duration;

            public Option(string label, TimeSpan duration)
            {
                Label = label;
                Duration = duration;
            }
        }

        public static readonly Option[] All = new[]
        {
            new Option("5 minutes",  TimeSpan.FromMinutes(5)),
            new Option("15 minutes", TimeSpan.FromMinutes(15)),
            new Option("30 minutes", TimeSpan.FromMinutes(30)),
            new Option("1 hour",     TimeSpan.FromHours(1)),
            new Option("2 hours",    TimeSpan.FromHours(2)),
            new Option("4 hours",    TimeSpan.FromHours(4)),
            new Option("6 hours",    TimeSpan.FromHours(6))
        };

        public static long NowUnix()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        /// <summary>Unix deadline for muting for <paramref name="duration"/> from now.</summary>
        public static long DeadlineFor(TimeSpan duration)
        {
            return NowUnix() + (long)Math.Round(duration.TotalSeconds);
        }

        /// <summary>"until 14:35", or "for 2h 05m" when the deadline is far enough away.</summary>
        public static string DescribeRemaining(long muteUntilUnix)
        {
            if (muteUntilUnix <= 0) return "";

            DateTime deadline = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                .AddSeconds(muteUntilUnix)
                .ToLocalTime();
            TimeSpan left = deadline - DateTime.Now;

            if (left.TotalSeconds <= 0) return "";

            // Short mutes read best as a clock time; long ones read best as a countdown.
            if (left.TotalHours < 1)
                return "muted until " + deadline.ToString("HH:mm");

            int hours = (int)left.TotalHours;
            int mins = left.Minutes;
            return "muted for " + hours + "h" + (mins > 0 ? " " + mins.ToString("00") + "m" : "");
        }
    }
}
