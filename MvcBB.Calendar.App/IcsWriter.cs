using System.Globalization;
using System.Text;

namespace MvcBB.Calendar.App
{
    /// <summary>
    /// Writes one occurrence as an iCalendar (.ics) file, so a member can add
    /// it to their own calendar app. Timed events use UTC, which every app
    /// converts to the member's own zone; all-day events use plain dates.
    /// One occurrence rather than the whole series: a repeat rule in UTC would
    /// drift by an hour across clock changes in the member's app.
    /// </summary>
    public static class IcsWriter
    {
        public static string Write(EventOccurrenceDto o, string eventUrl, string siteHost, DateTime nowUtc)
        {
            var e = o.Event;
            var sb = new StringBuilder();
            Line(sb, "BEGIN:VCALENDAR");
            Line(sb, "VERSION:2.0");
            Line(sb, "PRODID:-//MvcBB//Calendar//EN");
            Line(sb, "CALSCALE:GREGORIAN");
            Line(sb, "METHOD:PUBLISH");
            Line(sb, "BEGIN:VEVENT");
            Line(sb, $"UID:calendar-{e.Id}-{o.DateKey}@{Escape(siteHost)}");
            Line(sb, "DTSTAMP:" + Utc(nowUtc));

            if (e.IsAllDay)
            {
                Line(sb, "DTSTART;VALUE=DATE:" + o.LocalStartsAt.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
                var lastDayExclusive = o.LocalEndsAt is DateTime end && end > o.LocalStartsAt ? end.Date : o.LocalStartsAt.Date.AddDays(1);
                if (lastDayExclusive <= o.LocalStartsAt.Date) lastDayExclusive = o.LocalStartsAt.Date.AddDays(1);
                Line(sb, "DTEND;VALUE=DATE:" + lastDayExclusive.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
            }
            else
            {
                Line(sb, "DTSTART:" + Utc(o.StartsAt));
                Line(sb, "DTEND:" + Utc(o.EndsAt ?? o.StartsAt));
            }

            Line(sb, "SUMMARY:" + Escape(e.Title));
            if (!string.IsNullOrWhiteSpace(e.Location)) Line(sb, "LOCATION:" + Escape(e.Location));
            var description = Teaser.Of(e.Description, 1000);
            Line(sb, "DESCRIPTION:" + Escape(string.IsNullOrEmpty(description) ? eventUrl : description + "\n\n" + eventUrl));
            Line(sb, "URL:" + Escape(eventUrl));
            if (!string.IsNullOrEmpty(e.CategoryName)) Line(sb, "CATEGORIES:" + Escape(e.CategoryName));
            Line(sb, "END:VEVENT");
            Line(sb, "END:VCALENDAR");
            return sb.ToString();
        }

        /// <summary>A file name made of safe characters only.</summary>
        public static string FileName(EventOccurrenceDto o)
        {
            var name = new string(o.Event.Title.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
            while (name.Contains("--", StringComparison.Ordinal)) name = name.Replace("--", "-", StringComparison.Ordinal);
            if (name.Length == 0) name = "event";
            if (name.Length > 60) name = name[..60].TrimEnd('-');
            return $"{name}-{o.DateKey}.ics";
        }

        private static string Utc(DateTime value) =>
            DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

        /// <summary>RFC 5545 text escaping.</summary>
        internal static string Escape(string value) =>
            value.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace(";", "\\;", StringComparison.Ordinal)
                .Replace(",", "\\,", StringComparison.Ordinal)
                .Replace("\r\n", "\\n", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal)
                .Replace("\r", string.Empty, StringComparison.Ordinal);

        /// <summary>Writes a content line, folded at 75 octets as RFC 5545 asks.</summary>
        private static void Line(StringBuilder sb, string line)
        {
            var bytes = 0;
            var first = true;
            var current = new StringBuilder();
            // By rune, so an emoji's two UTF-16 halves are never split across a fold.
            foreach (var ch in line.EnumerateRunes())
            {
                var size = ch.Utf8SequenceLength;
                var limit = first ? 75 : 74;
                if (bytes + size > limit)
                {
                    sb.Append(current).Append("\r\n ");
                    current.Clear();
                    bytes = 0;
                    first = false;
                }
                current.Append(ch.ToString());
                bytes += size;
            }
            sb.Append(current).Append("\r\n");
        }
    }
}
