namespace MvcBB.Calendar.App
{
    /// <summary>
    /// Caps how many events one member can add in a short window, so nobody
    /// floods the calendar. Kept in memory per App process (mods can't add the
    /// host's own rate-limiting middleware), so counts reset when MvcBB.App
    /// restarts.
    /// </summary>
    public class CalendarRateLimiter
    {
        public const int MaxEvents = 10;
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

        private readonly Dictionary<int, Queue<DateTime>> _attempts = new();
        private readonly object _lock = new();
        private readonly Func<DateTime> _clock;

        public CalendarRateLimiter() : this(() => DateTime.UtcNow) { }

        internal CalendarRateLimiter(Func<DateTime> clock)
        {
            _clock = clock;
        }

        /// <summary>Records an attempt, or returns false if the member is over the limit.</summary>
        public bool TryAcquire(int userId)
        {
            var now = _clock();
            lock (_lock)
            {
                if (!_attempts.TryGetValue(userId, out var attempts))
                {
                    attempts = new Queue<DateTime>();
                    _attempts[userId] = attempts;
                }

                while (attempts.Count > 0 && now - attempts.Peek() >= Window)
                    attempts.Dequeue();

                if (attempts.Count >= MaxEvents)
                    return false;

                attempts.Enqueue(now);

                // Drop members with no recent attempts so the map can't grow forever.
                if (_attempts.Count > 1000)
                {
                    foreach (var stale in _attempts.Where(kv => kv.Value.Count == 0 || now - kv.Value.Last() >= Window).Select(kv => kv.Key).ToList())
                        _attempts.Remove(stale);
                }

                return true;
            }
        }
    }
}
