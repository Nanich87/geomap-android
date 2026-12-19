namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Gnss;
    using GeoMap.Presentation.Services;

    /// <summary>Choosing the receiver among paired devices, connecting, and the raw NMEA log.</summary>
    public sealed partial class ReceiverViewModel : ObservableObject
    {
        private const int MaxLogLines = 60;
        private const string LastDeviceKey = "receiver.lastAddress";

        private const string SetupModelKey = "receiver.setupModel";

        private readonly IBluetoothConnector bluetooth;
        private readonly GnssService gnss;
        private readonly FileLoggerProvider logFile;
        private readonly ConcurrentQueue<string> pending = new();
        private readonly LinkedList<string> log = new();

        // Sentences per type over the last few seconds, to see at a glance what the receiver sends (is GST there?).
        private readonly Dictionary<string, int> typeCounts = [];
        private readonly IDialogService dialogs;
        private readonly INavigationService navigation;
        private readonly ISettings settings;
        private readonly IUiThread uiThread;
        private readonly IAppEnvironment environment;
        private readonly IShareService sharing;
        private DateTime countStart = DateTime.UtcNow;

        /// <summary>Creates the view model; it follows the link and batches the NMEA log twice a second.</summary>
        /// <param name="bluetooth">The Bluetooth access.</param>
        /// <param name="gnss">The receiver connection.</param>
        /// <param name="logFile">The app's log file, for sharing it.</param>
        /// <param name="dialogs">Shows messages and questions.</param>
        /// <param name="navigation">Opens the other pages.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        /// <param name="environment">Where the app keeps its files.</param>
        /// <param name="sharing">Hands files to other apps.</param>
        public ReceiverViewModel(IBluetoothConnector bluetooth, GnssService gnss, FileLoggerProvider logFile, IDialogService dialogs, INavigationService navigation, ISettings settings, IUiThread uiThread, IAppEnvironment environment, IShareService sharing)
        {
            this.sharing = sharing;
            this.dialogs = dialogs;
            this.navigation = navigation;
            this.settings = settings;
            this.uiThread = uiThread;
            this.environment = environment;
            this.bluetooth = bluetooth;
            this.gnss = gnss;
            this.logFile = logFile;

            this.gnss.StateChanged += (_, _) => uiThread.Post(UpdateState);
            this.gnss.SentenceReceived += (_, line) =>
            {
                CountSentence(line);
                if (!IsLogPaused)
                {
                    pending.Enqueue(line);
                }
            };

            // NMEA can come at 10 Hz with dozens of sentences per epoch: refresh the log twice a second, not per line.
            uiThread.CreateTimer(TimeSpan.FromMilliseconds(500), FlushLog).Start();

            UpdateState();
        }

        /// <summary>The connection state and the receiver's name.</summary>
        [ObservableProperty]
        public partial string StatusText { get; set; } = string.Empty;

        /// <summary>Whether a receiver is connected.</summary>
        [ObservableProperty]
        public partial bool IsConnected { get; set; }

        /// <summary>Whether the receiver is being set up.</summary>
        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        /// <summary>Whether the log stops taking new lines, so it can be read.</summary>
        [ObservableProperty]
        public partial bool IsLogPaused { get; set; }

        /// <summary>The last lines received from the receiver.</summary>
        [ObservableProperty]
        public partial string LogText { get; set; } = string.Empty;

        /// <summary>The sentences per second by type, and a warning when GST is missing.</summary>
        [ObservableProperty]
        public partial string SentenceStats { get; set; } = string.Empty;

        /// <summary>The paired Bluetooth devices.</summary>
        public ObservableCollection<BluetoothDeviceInfo> Devices { get; } = [];

        /// <summary>The order of sentence types in the statistics: the most important first.</summary>
        /// <param name="type">The sentence type, e.g. "GGA".</param>
        /// <returns>The sort key; unknown types come last.</returns>
        private static int SentenceOrder(string type)
        {
            return type switch
            {
                "GGA" => 0,
                "RMC" => 1,
                "GST" => 2,
                "GSA" => 3,
                "GSV" => 4,
                _ => 5,
            };
        }

        /// <summary>Opens the NTRIP page.</summary>
        [RelayCommand]
        private Task NtripAsync()
        {
            return navigation.GoToAsync("ntrip");
        }

        /// <summary>Asks for Bluetooth permission and lists the paired devices, the last used first.</summary>
        [RelayCommand]
        private async Task RefreshAsync()
        {
            if (!bluetooth.IsAvailable)
            {
                StatusText = "Устройството няма Bluetooth.";
                return;
            }

            if (!await bluetooth.EnsurePermissionAsync())
            {
                StatusText = "Няма разрешение за Bluetooth.";
                return;
            }

            if (!bluetooth.IsEnabled)
            {
                StatusText = "Bluetooth е изключен. Включете го и опитайте пак.";
                return;
            }

            // Last used receiver first, then devices that advertise SPP, then the rest by name.
            var last = settings.Get<string?>(LastDeviceKey, null);
            var ordered = bluetooth.GetPairedDevices()
                .OrderByDescending(d => d.Address == last)
                .ThenByDescending(d => d.HasSerialPort)
                .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase);

            Devices.Clear();
            foreach (var d in ordered)
            {
                Devices.Add(d);
            }

            if (Devices.Count == 0)
            {
                StatusText = "Няма сдвоени устройства. Сдвоете приемника от настройките на Android.";
            }
            else
            {
                UpdateState();
            }
        }

        /// <summary>Connects to a device and remembers it.</summary>
        /// <param name="device">The device.</param>
        [RelayCommand]
        private async Task ConnectAsync(BluetoothDeviceInfo? device)
        {
            if (device is null || IsBusy)
            {
                return;
            }

            IsBusy = true;
            try
            {
                await gnss.ConnectAsync(device);
                if (gnss.State == ConnectionState.Connected)
                {
                    settings.Set(LastDeviceKey, device.Address);
                }
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Disconnects from the receiver.</summary>
        [RelayCommand]
        private Task DisconnectAsync()
        {
            return gnss.DisconnectAsync();
        }

        /// <summary>
        /// Makes the receiver send GGA, RMC and GST (the accuracy) at the chosen rate, so it works without u-center or
        /// UPrecise. Only message output and rate change; ports and baud rates are left alone.
        /// </summary>
        [RelayCommand]
        private async Task SetupAsync()
        {
            if (gnss.Receiver is not GnssReceiver receiver || IsBusy)
            {
                return;
            }

            var models = new (ReceiverModel Model, string Text)[]
            {
                (ReceiverModel.UbloxF9, "u-blox F9 (ZED-F9P, C099-F9P)"),
                (ReceiverModel.UbloxM8, "u-blox M8 (NEO-M8N)"),
                (ReceiverModel.Unicore, "Unicore UM980 / UM982"),
            };
            var guess = ReceiverSetup.GuessModel(gnss.DeviceName)
                        ?? (Enum.TryParse<ReceiverModel>(settings.Get(SetupModelKey, string.Empty), out var last) ? last : (ReceiverModel?)null);
            var labels = models.Select(m => m.Model == guess ? m.Text + "  ✓" : m.Text).ToArray();
            var pickedModel = await dialogs.DisplayActionSheetAsync($"Тип на приемника „{gnss.DeviceName}“", "Отказ", null, labels);
            var mi = Array.IndexOf(labels, pickedModel);
            if (mi < 0)
            {
                return;
            }

            var model = models[mi].Model;

            var rates = ReceiverSetup.Rates(model);
            var rateLabels = rates.Select(r => r switch
            {
                1 => "1 Hz (за запис на точки)",
                5 => "5 Hz (за трасиране)",
                _ => $"{r:0} Hz",
            }).ToArray();
            var pickedRate = await dialogs.DisplayActionSheetAsync("Честота на позициите", "Отказ", null, rateLabels);
            var ri = Array.IndexOf(rateLabels, pickedRate);
            if (ri < 0)
            {
                return;
            }

            var save = await dialogs.DisplayAlertAsync(
                "Запазване",
                "Да запиша ли настройките в паметта на приемника, за да останат след изключване?",
                "Запиши",
                "Само до изключване");

            settings.Set(SetupModelKey, model.ToString());
            IsBusy = true;
            var status = StatusText;
            try
            {
                var progress = new Progress<string>(text => StatusText = "Настройка " + text);
                var results = await new ReceiverConfigurator(receiver).RunAsync(ReceiverSetup.Build(model, rates[ri], save), progress);

                var failed = results.Where(r => r.Outcome != SetupOutcome.Ok && !r.Step.Optional).ToList();
                var lines = results.Select(r => (r.Outcome switch
                {
                    SetupOutcome.Ok => "✓ ",
                    SetupOutcome.Refused => "✗ отказано: ",
                    _ => "? няма отговор: ",
                }) + r.Step.Description + (r.Step.Optional && r.Outcome != SetupOutcome.Ok ? " (не е нужно)" : string.Empty)).ToList();
                if (results.Any(r => r.UsedFallback))
                {
                    lines.Add("Приемникът не прие запис във Flash; настройките са запазени в паметта с батерия.");
                }

                if (failed.Count > 0)
                {
                    lines.Add(failed.All(r => r.Outcome == SetupOutcome.NoAnswer)
                        ? "Приемникът не отговори. Проверете типа и дали Bluetooth модулът предава команди към приемника."
                        : "Част от настройките не са приети.");
                }
                else
                {
                    lines.Add("Точността (GST) ще се покаже до няколко секунди.");
                }

                await dialogs.DisplayAlertAsync(
                    failed.Count == 0 ? "Приемникът е настроен" : "Настройката не е пълна",
                    string.Join(Environment.NewLine, lines),
                    "OK");
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync("Грешка", ex.Message, "OK");
            }
            finally
            {
                IsBusy = false;
                StatusText = status;
                UpdateState();
            }
        }

        /// <summary>Shares the app's log, with the app version and the phone at the top, to report a problem.</summary>
        /// <returns>A task that completes when the share sheet is shown.</returns>
        [RelayCommand]
        private async Task ShareAppLogAsync()
        {
            var path = Path.Combine(environment.CacheDirectory, "geomap-log.txt");
            var header = $"GeoMap {environment.AppVersion}{Environment.NewLine}"
                + $"{environment.DeviceDescription}{Environment.NewLine}"
                + $"Приемник: {gnss.DeviceName ?? "няма"}{Environment.NewLine}{Environment.NewLine}";
            logFile.Export(path, header);
            await sharing.ShareFileAsync(path, "Дневник на GeoMap", "text/plain");
        }

        /// <summary>Clears the NMEA log.</summary>
        [RelayCommand]
        private void ClearLog()
        {
            pending.Clear();
            log.Clear();
            LogText = string.Empty;
        }

        /// <summary>Shows the link state.</summary>
        private void UpdateState()
        {
            IsConnected = gnss.State == ConnectionState.Connected;
            StatusText = gnss.State switch
            {
                ConnectionState.Connected => $"Свързан с {gnss.DeviceName}",
                ConnectionState.Connecting => $"Свързване с {gnss.DeviceName}…",
                _ when gnss.LastError is string error => error,
                _ => "Изберете приемник.",
            };
        }

        /// <summary>Counts a sentence by its type ("$GNGGA" counts as GGA).</summary>
        /// <param name="line">The NMEA line.</param>
        private void CountSentence(string line)
        {
            var comma = line.IndexOf(',');
            if (comma < 4)
            {
                return;
            }

            // "$GNGGA" -> "GGA"; proprietary "$PUBX" / "$command" keep their name.
            var type = line[1] == 'P' || comma != 6 ? line[1..comma] : line[3..comma];
            lock (typeCounts)
            {
                typeCounts[type] = typeCounts.GetValueOrDefault(type) + 1;
            }
        }

        /// <summary>Every 5 seconds shows the sentences per second by type, and warns when GST is missing.</summary>
        private void UpdateSentenceStats()
        {
            var seconds = (DateTime.UtcNow - countStart).TotalSeconds;
            if (seconds < 5)
            {
                return;
            }

            lock (typeCounts)
            {
                SentenceStats = typeCounts.Count == 0
                    ? "Няма данни от приемника."
                    : string.Join(
                        " · ",
                        typeCounts.OrderBy(kv => SentenceOrder(kv.Key)).ThenBy(kv => kv.Key)
                              .Select(kv => $"{kv.Key} {kv.Value / seconds:0.#}/s")) +
                      (typeCounts.ContainsKey("GST") ? string.Empty : $"{Environment.NewLine}Няма GST: точността не се знае. Бутон „Настрой“ го включва.");
                typeCounts.Clear();
                countStart = DateTime.UtcNow;
            }
        }

        /// <summary>Moves the queued lines into the log (at most the last 60).</summary>
        private void FlushLog()
        {
            UpdateSentenceStats();
            if (pending.IsEmpty)
            {
                return;
            }

            while (pending.TryDequeue(out var line))
            {
                log.AddLast(line);
                if (log.Count > MaxLogLines)
                {
                    log.RemoveFirst();
                }
            }

            LogText = string.Join(Environment.NewLine, log);
        }
    }
}
