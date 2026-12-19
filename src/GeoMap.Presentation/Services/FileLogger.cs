namespace GeoMap.Presentation.Services
{
    using System;
    using Microsoft.Extensions.Logging;

    /// <summary>A logger of one category that writes through a <see cref="FileLoggerProvider"/>.</summary>
    /// <param name="provider">The provider that owns the file.</param>
    /// <param name="category">The category, usually the class's full name.</param>
    internal sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        /// <summary>Scopes are not written.</summary>
        /// <typeparam name="TState">The type of the scope's state.</typeparam>
        /// <param name="state">The scope's state.</param>
        /// <returns>Always null.</returns>
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        /// <summary>Whether entries of a level are written.</summary>
        /// <param name="logLevel">The level.</param>
        /// <returns>True from the provider's minimum level up.</returns>
        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None && logLevel >= provider.MinimumLevel;
        }

        /// <summary>Writes an entry when its level is enabled.</summary>
        /// <typeparam name="TState">The type of the entry's state.</typeparam>
        /// <param name="logLevel">The level.</param>
        /// <param name="eventId">Not written.</param>
        /// <param name="state">The entry's state.</param>
        /// <param name="exception">The exception, if any.</param>
        /// <param name="formatter">Makes the message from the state and the exception.</param>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            provider.Write(logLevel, category, formatter(state, exception), exception);
        }
    }
}
