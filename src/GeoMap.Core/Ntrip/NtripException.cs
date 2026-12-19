namespace GeoMap.Core.Ntrip
{
    using System;

    /// <summary>An error the user has to fix (wrong password, unknown mountpoint): retrying will not help.</summary>
    /// <param name="message">The message for the user.</param>
    /// <param name="fatal">Whether retrying cannot help.</param>
    public sealed class NtripException(string message, bool fatal) : Exception(message)
    {
        /// <summary>Whether retrying cannot help.</summary>
        public bool IsFatal { get; } = fatal;
    }
}
