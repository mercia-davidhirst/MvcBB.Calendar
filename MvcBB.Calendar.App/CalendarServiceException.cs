namespace MvcBB.Calendar.App
{
    /// <summary>User-facing error for this mod - mirrors MvcBB.App's own ServiceException,
    /// which this mod can't reference directly (mods only depend on MvcBB.ModKit and MvcBB.Shared).</summary>
    public class CalendarServiceException : Exception
    {
        public CalendarServiceException(string message, bool notFound = false, bool signInRequired = false) : base(message)
        {
            NotFound = notFound;
            SignInRequired = signInRequired;
        }

        /// <summary>The API said the event (or category) doesn't exist, or the day isn't one of its occurrences.</summary>
        public bool NotFound { get; }

        /// <summary>The viewer isn't signed in (or their session expired) and the calendar needs them to be.</summary>
        public bool SignInRequired { get; }
    }
}
