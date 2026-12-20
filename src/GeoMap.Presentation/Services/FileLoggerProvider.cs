namespace GeoMap.Presentation.Services
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Writes the app's log to a file in its data folder, so a problem in the field can be shared afterwards. When the
    /// file passes <see cref="MaxBytes"/> it becomes the previous file and a new one starts: at most two files are kept.
    /// </summary>
    public sealed class FileLoggerProvider : ILoggerProvider
    {
        /// <summary>The size at which the file is rotated, bytes.</summary>
        private const long MaxBytes = 512 * 1024;

        private readonly object sync = new();

        /// <summary>Creates the provider and the folder for the file.</summary>
        /// <param name="path">The log file, e.g. ".../logs/geomap.log".</param>
        public FileLoggerProvider(string path)
        {
            FilePath = path;
            PreviousPath = Path.ChangeExtension(path, ".1.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }

        /// <summary>Gets the current log file.</summary>
        public string FilePath { get; }

        /// <summary>Gets the previous log file, kept after a rotation.</summary>
        public string PreviousPath { get; }

        /// <summary>Gets the lowest level that is written.</summary>
        public LogLevel MinimumLevel { get; init; } = LogLevel.Information;

        /// <summary>A logger for one category.</summary>
        /// <param name="categoryName">The category, usually the class's full name.</param>
        /// <returns>The logger.</returns>
        public ILogger CreateLogger(string categoryName)
        {
            return new FileLogger(this, categoryName);
        }

        /// <summary>Joins the previous and the current file into one text file for sharing.</summary>
        /// <param name="path">The file to write.</param>
        /// <param name="header">Lines to put first, e.g. the app version and the phone.</param>
        public void Export(string path, string header)
        {
            lock (sync)
            {
                using var output = new StreamWriter(path, append: false, Encoding.UTF8);
                output.Write(header);
                foreach (var file in new[] { PreviousPath, FilePath })
                {
                    if (File.Exists(file))
                    {
                        output.Write(File.ReadAllText(file, Encoding.UTF8));
                    }
                }
            }
        }

        /// <summary>Nothing to release: the file is opened only while writing.</summary>
        public void Dispose()
        {
        }

        /// <summary>Appends an entry to the file, rotating it first when it is full.</summary>
        /// <param name="level">The entry's level.</param>
        /// <param name="category">The category, usually the class's full name.</param>
        /// <param name="message">The message.</param>
        /// <param name="exception">The exception, if any.</param>
        internal void Write(LogLevel level, string category, string message, Exception? exception)
        {
            var entry = new StringBuilder()
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(LevelName(level))
                .Append(' ')
                .Append(category[(category.LastIndexOf('.') + 1)..])
                .Append(": ")
                .Append(message)
                .Append(Environment.NewLine);
            if (exception is not null)
            {
                entry.Append(exception).Append(Environment.NewLine);
            }

            lock (sync)
            {
                try
                {
                    var file = new FileInfo(FilePath);
                    if (file.Exists && file.Length > MaxBytes)
                    {
                        File.Move(FilePath, PreviousPath, overwrite: true);
                    }

                    File.AppendAllText(FilePath, entry.ToString(), Encoding.UTF8);
                }
                catch (IOException)
                {
                    // The log must never break the app: a full or busy storage only loses the entry.
                }
                catch (UnauthorizedAccessException)
                {
                    // As above.
                }
            }
        }

        /// <summary>The short name of a level, all of the same width.</summary>
        /// <param name="level">The level.</param>
        /// <returns>The name, e.g. "WARN".</returns>
        private static string LevelName(LogLevel level)
        {
            return level switch
            {
                LogLevel.Trace => "TRCE",
                LogLevel.Debug => "DBUG",
                LogLevel.Information => "INFO",
                LogLevel.Warning => "WARN",
                LogLevel.Error => "FAIL",
                LogLevel.Critical => "CRIT",
                _ => "NONE",
            };
        }
    }
}
