namespace GeoMap.Presentation.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading.Tasks;
    using GeoMap.Presentation.Services;

    /// <summary>The platform services in memory, with a temporary data folder, for testing view models and services.</summary>
    public sealed class FakePlatform : IDisposable, ISettings, ISecretStore, IAppEnvironment, IUiThread, IDialogService,
        INavigationService, IShareService, IHaptics
    {
        private readonly Dictionary<string, object?> values = [];
        private readonly Dictionary<string, string> secrets = [];

        /// <summary>Creates the platform with an empty temporary data folder.</summary>
        public FakePlatform()
        {
            AppDataDirectory = Path.Combine(Path.GetTempPath(), "geomap-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(AppDataDirectory);
        }

        /// <inheritdoc />
        public string AppDataDirectory { get; }

        /// <inheritdoc />
        public string CacheDirectory => AppDataDirectory;

        /// <inheritdoc />
        public string AppVersion => "1.0 (1)";

        /// <inheritdoc />
        public string DeviceDescription => "Test device";

        /// <inheritdoc />
        public bool IsOnline { get; set; } = true;

        /// <summary>Gets the answers the next dialogs give, first in first out.</summary>
        public Queue<object?> Answers { get; } = [];

        /// <summary>Gets the dialogs shown, as "title: message".</summary>
        public List<string> Dialogs { get; } = [];

        /// <summary>Gets the routes navigated to.</summary>
        public List<string> Routes { get; } = [];

        /// <summary>Gets the files shared.</summary>
        public List<string> Shared { get; } = [];

        /// <summary>Gets the number of confirming vibrations.</summary>
        public int Confirmations { get; private set; }

        /// <inheritdoc />
        public T Get<T>(string key, T defaultValue)
        {
            return values.TryGetValue(key, out var v) && v is T t ? t : defaultValue;
        }

        /// <inheritdoc />
        public void Set<T>(string key, T value)
        {
            values[key] = value;
        }

        /// <inheritdoc />
        public bool ContainsKey(string key)
        {
            return values.ContainsKey(key);
        }

        /// <inheritdoc />
        public void Remove(string key)
        {
            values.Remove(key);
        }

        /// <inheritdoc />
        Task<string?> ISecretStore.GetAsync(string key)
        {
            return Task.FromResult(secrets.TryGetValue(key, out var v) ? v : null);
        }

        /// <inheritdoc />
        Task ISecretStore.SetAsync(string key, string value)
        {
            secrets[key] = value;
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        bool ISecretStore.Remove(string key)
        {
            return secrets.Remove(key);
        }

        /// <inheritdoc />
        public void Post(Action action)
        {
            action();
        }

        /// <inheritdoc />
        public IUiTimer CreateTimer(TimeSpan interval, Action tick)
        {
            return new FakeTimer();
        }

        /// <inheritdoc />
        public Task DisplayAlertAsync(string title, string message, string cancel)
        {
            Dialogs.Add(title + ": " + message);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<bool> DisplayAlertAsync(string title, string message, string accept, string cancel)
        {
            Dialogs.Add(title + ": " + message);
            return Task.FromResult(Answers.Count > 0 && Answers.Dequeue() is true);
        }

        /// <inheritdoc />
        public Task<string?> DisplayActionSheetAsync(string title, string? cancel, string? destruction, params string[] buttons)
        {
            Dialogs.Add(title);
            return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() as string : null);
        }

        /// <inheritdoc />
        public Task<string?> DisplayPromptAsync(
            string title,
            string message,
            string accept = "OK",
            string cancel = "Cancel",
            string? placeholder = null,
            int maxLength = -1,
            PromptKeyboard keyboard = PromptKeyboard.Default,
            string initialValue = "")
        {
            Dialogs.Add(title + ": " + message);
            return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() as string : null);
        }

        /// <inheritdoc />
        public Task GoToAsync(string route)
        {
            Routes.Add(route);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task ShareFileAsync(string path, string title, string contentType)
        {
            Shared.Add(path);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public void Confirm()
        {
            Confirmations++;
        }

        /// <inheritdoc />
        public void Vibrate(TimeSpan duration)
        {
            Confirmations++;
        }

        /// <summary>Deletes the temporary data folder.</summary>
        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(AppDataDirectory, recursive: true);
        }

        /// <summary>A timer that never ticks.</summary>
        private sealed class FakeTimer : IUiTimer
        {
            /// <inheritdoc />
            public bool IsRunning { get; private set; }

            /// <inheritdoc />
            public void Start()
            {
                IsRunning = true;
            }

            /// <inheritdoc />
            public void Stop()
            {
                IsRunning = false;
            }
        }
    }
}
