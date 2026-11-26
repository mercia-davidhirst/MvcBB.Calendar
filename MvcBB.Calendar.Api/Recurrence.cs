using MvcBB.Shared.Services;

namespace MvcBB.Calendar.Api
{
    /// <summary>
    /// Works out when an event happens. Pure rules over wall-clock times in
    /// the forum's time zone, so a weekly 8pm watch-along stays at 8pm when
    /// the clocks change. Each repeat is counted from the first occurrence
    /// (start + n intervals), never from the previous repeat, so a monthly
    /// event on the 31st falls on the 30th in a 30-day month and is back on
    /// the 31st the month after.
    /// </summary>
    public static class RecurrenceRules
    {
        /// <summary>The most occurrences one event yields for one query, so a daily event over a long range can't run away.</summary>
        public const int MaxPerEvent = 400;

        /// <summary>The start (forum time) of the <paramref name="n"/>th occurrence, counting the first as 0.</summary>
        public static DateTime NthStart(DateTime firstLocalStart, RecurrenceFrequency frequency, int interval, int n) => frequency switch
        {
            RecurrenceFrequency.Daily => firstLocalStart.AddDays((double)n * interval),
            RecurrenceFrequency.Weekly => firstLocalStart.AddDays(7.0 * n * interval),
            RecurrenceFrequency.Monthly => firstLocalStart.AddMonths(n * interval),
            RecurrenceFrequency.Yearly => firstLocalStart.AddYears(n * interval),
            _ => firstLocalStart
        };

        /// <summary>
        /// How long each occurrence lasts. An event with no end lasts no time
        /// at all, except an all-day one, which lasts the day.
        /// </summary>
        public static TimeSpan Duration(CalendarEvent e)
        {
            if (e.LocalEndsAt is DateTime end && end > e.LocalStartsAt) return end - e.LocalStartsAt;
            return e.IsAllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        }

        /// <summary>
        /// The start (forum time) of the occurrence beginning on
        /// <paramref name="date"/>, or null if the event doesn't start that day.
        /// </summary>
        public static DateTime? StartOn(CalendarEvent e, DateTime date)
        {
            var first = e.LocalStartsAt;
            var day = date.Date;
            if (day < first.Date) return null;
            if (e.RecurrenceUntil is DateTime until && e.Recurrence != RecurrenceFrequency.None && day > until.Date) return null;

            var interval = Math.Max(1, e.RecurrenceInterval);
            switch (e.Recurrence)
            {
                case RecurrenceFrequency.None:
                    return day == first.Date ? first : null;

                case RecurrenceFrequency.Daily:
                case RecurrenceFrequency.Weekly:
                {
                    var period = e.Recurrence == RecurrenceFrequency.Daily ? interval : 7 * interval;
                    var days = (day - first.Date).Days;
                    return days % period == 0 ? first.AddDays(days) : null;
                }

                case RecurrenceFrequency.Monthly:
                {
                    var months = (day.Year - first.Year) * 12 + day.Month - first.Month;
                    if (months % interval != 0) return null;
                    var start = first.AddMonths(months);
                    return start.Date == day ? start : null;
                }

                case RecurrenceFrequency.Yearly:
                {
                    var years = day.Year - first.Year;
                    if (years % interval != 0) return null;
                    var start = first.AddYears(years);
                    return start.Date == day ? start : null;
                }

                default:
                    return null;
            }
        }

        /// <summary>
        /// The starts (forum time) of every occurrence that overlaps
        /// [<paramref name="fromLocal"/>, <paramref name="toLocal"/>), earliest
        /// first. One with no length counts if it starts in the range.
        /// </summary>
        public static IEnumerable<DateTime> StartsBetween(CalendarEvent e, DateTime fromLocal, DateTime toLocal)
        {
            var duration = Duration(e);
            var first = e.LocalStartsAt;
            var interval = Math.Max(1, e.RecurrenceInterval);

            bool Overlaps(DateTime start) =>
                start < toLocal && (duration > TimeSpan.Zero ? start + duration > fromLocal : start >= fromLocal);

            if (e.Recurrence == RecurrenceFrequency.None)
            {
                if (Overlaps(first)) yield return first;
                yield break;
            }

            var until = e.RecurrenceUntil?.Date;
            var n = FirstCandidate(e, fromLocal - duration, interval);
            for (var yielded = 0; yielded < MaxPerEvent; n++)
            {
                var start = NthStart(first, e.Recurrence, interval, n);
                if (start >= toLocal) yield break;
                if (until.HasValue && start.Date > until.Value) yield break;
                if (Overlaps(start))
                {
                    yielded++;
                    yield return start;
                }
            }
        }

        /// <summary>
        /// An n whose occurrence starts no later than <paramref name="notAfter"/>
        /// (or 0), so expanding a range far from the first occurrence doesn't
        /// walk every repeat in between. Errs early; the caller skips the rest.
        /// </summary>
        private static int FirstCandidate(CalendarEvent e, DateTime notAfter, int interval)
        {
            var first = e.LocalStartsAt;
            if (notAfter <= first) return 0;
            var n = e.Recurrence switch
            {
                RecurrenceFrequency.Daily => (int)((notAfter - first).TotalDays / interval),
                RecurrenceFrequency.Weekly => (int)((notAfter - first).TotalDays / (7.0 * interval)),
                RecurrenceFrequency.Monthly => ((notAfter.Year - first.Year) * 12 + notAfter.Month - first.Month) / interval,
                RecurrenceFrequency.Yearly => (notAfter.Year - first.Year) / interval,
                _ => 0
            };
            return Math.Max(0, n - 1);
        }
    }

    /// <summary>
    /// Converts between stored UTC times and the forum's wall-clock time
    /// (core's DisplaySettings.TimeZoneId, via <see cref="ForumTimeZone"/>),
    /// and builds occurrences.
    /// </summary>
    public sealed class CalendarClock
    {
        private readonly Func<DateTime> _utcNow;

        public CalendarClock(TimeZoneInfo timeZone, Func<DateTime> utcNow)
        {
            TimeZone = timeZone;
            _utcNow = utcNow;
        }

        public TimeZoneInfo TimeZone { get; }

        public DateTime UtcNow => DateTime.SpecifyKind(_utcNow(), DateTimeKind.Utc);

        public DateTime LocalNow => ToLocal(UtcNow);

        public DateTime ToLocal(DateTime utc) => ForumTimeZone.ToForumTime(utc, TimeZone);

        public DateTime ToUtc(DateTime local) => ForumTimeZone.ToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZone);

        /// <summary>Fills in the event's forum-time fields from its UTC ones.</summary>
        public CalendarEvent Localise(CalendarEvent e)
        {
            e.StartsAt = DateTime.SpecifyKind(e.StartsAt, DateTimeKind.Utc);
            if (e.EndsAt.HasValue) e.EndsAt = DateTime.SpecifyKind(e.EndsAt.Value, DateTimeKind.Utc);
            e.LocalStartsAt = ToLocal(e.StartsAt);
            e.LocalEndsAt = e.EndsAt.HasValue ? ToLocal(e.EndsAt.Value) : null;
            if (e.RecurrenceUntil.HasValue) e.RecurrenceUntil = DateTime.SpecifyKind(e.RecurrenceUntil.Value.Date, DateTimeKind.Unspecified);
            return e;
        }

        /// <summary>The occurrence of a (localised) event starting at <paramref name="localStart"/>.</summary>
        public EventOccurrence Occurrence(CalendarEvent e, DateTime localStart)
        {
            DateTime? localEnd = e.LocalEndsAt.HasValue ? localStart + (e.LocalEndsAt.Value - e.LocalStartsAt) : null;
            return new EventOccurrence
            {
                Event = e,
                Date = DateTime.SpecifyKind(localStart.Date, DateTimeKind.Unspecified),
                LocalStartsAt = localStart,
                LocalEndsAt = localEnd,
                StartsAt = ToUtc(localStart),
                EndsAt = localEnd.HasValue ? ToUtc(localEnd.Value) : null
            };
        }

        /// <summary>
        /// When the occurrence counts as over: its end; with no end, the end
        /// of the day for an all-day event, otherwise its start.
        /// </summary>
        public static DateTime EffectiveEndUtc(EventOccurrence o) =>
            o.EndsAt ?? (o.Event.IsAllDay ? o.StartsAt.AddDays(1) : o.StartsAt);

        public bool HasEnded(EventOccurrence o) => EffectiveEndUtc(o) <= UtcNow;
    }
}
