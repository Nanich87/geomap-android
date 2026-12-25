namespace GeoMap.Presentation.ViewModels
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using GeoMap.Core.Gnss;
    using GeoMap.Presentation.Resources;
    using GeoMap.Presentation.Services;

    /// <summary>Choosing the receiver among USB, network (TCP) and paired Bluetooth devices, connecting, and the raw NMEA log.</summary>
    public sealed partial class ReceiverViewModel : ObservableObject
    {
        private const int MaxLogLines = 60;
        private const string LastDeviceKey = "receiver.lastAddress";

        private const string SetupModelKey = "receiver.setupModel";
        private const string UsbBaudKey = "receiver.usbBaud.";
        private const int DefaultUsbBaud = 115200;
        private const string TcpAddressKey = "receiver.tcpAddress";

        private readonly IBluetoothConnector bluetooth;
        private readonly IBuiltInGnss builtIn;
        private readonly IUsbSerial usb;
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
        /// <param name="builtIn">The phone's own GNSS chip.</param>
        /// <param name="usb">Receivers on a USB cable.</param>
        /// <param name="gnss">The receiver connection.</param>
        /// <param name="logFile">The app's log file, for sharing it.</param>
        /// <param name="dialogs">Shows messages and questions.</param>
        /// <param name="navigation">Opens the other pages.</param>
        /// <param name="settings">Keeps the settings between starts.</param>
        /// <param name="uiThread">Runs updates on the UI thread.</param>
        /// <param name="environment">Where the app keeps its files.</param>
        /// <param name="sharing">Hands files to other apps.</param>
        public ReceiverViewModel(IBluetoothConnector bluetooth, IBuiltInGnss builtIn, IUsbSerial usb, GnssService gnss, FileLoggerProvider logFile, IDialogService dialogs, INavigationService navigation, ISettings settings, IUiThread uiThread, IAppEnvironment environment, IShareService sharing)
        {
            this.sharing = sharing;
            this.dialogs = dialogs;
            this.navigation = navigation;
            this.settings = settings;
            this.uiThread = uiThread;
            this.environment = environment;
            this.bluetooth = bluetooth;
            this.builtIn = builtIn;
            this.usb = usb;
            this.gnss = gnss;
            this.logFile = logFile;

            var address = settings.Get(TcpAddressKey, string.Empty);
            TcpDetails = address.Length > 0 ? address : Strings.TcpReceiverHint;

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

        /// <summary>Whether the connected receiver can be set up: an external one, not the phone's own chip.</summary>
        [ObservableProperty]
        public partial bool CanSetUp { get; set; }

        /// <summary>Whether to offer the phone's own GNSS chip: the phone has one and nothing is connected.</summary>
        [ObservableProperty]
        public partial bool ShowBuiltIn { get; set; }

        /// <summary>Whether to list USB devices: some are plugged in and nothing is connected.</summary>
        [ObservableProperty]
        public partial bool ShowUsb { get; set; }

        /// <summary>The address of the network receiver used last, or a hint before the first one.</summary>
        [ObservableProperty]
        public partial string TcpDetails { get; set; } = string.Empty;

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

        /// <summary>The USB serial devices plugged into the phone.</summary>
        public ObservableCollection<UsbDeviceInfo> UsbDevices { get; } = [];

        /// <summary>Lists the plugged-in USB serial devices again; cheap, so the page does it each time it is shown.</summary>
        public void RefreshUsb()
        {
            UsbDevices.Clear();
            if (usb.IsAvailable)
            {
                foreach (var d in usb.GetDevices().OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    UsbDevices.Add(d);
                }
            }

            ShowUsb = !IsConnected && UsbDevices.Count > 0;
        }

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

        /// <summary>Opens the sky view.</summary>
        /// <returns>A task that completes when the page is open.</returns>
        [RelayCommand]
        private Task SatellitesAsync()
        {
            return navigation.GoToAsync("satellites");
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
            RefreshUsb();
            if (!bluetooth.IsAvailable)
            {
                StatusText = Strings.NoBluetoothOnDevice;
                return;
            }

            if (!await bluetooth.EnsurePermissionAsync())
            {
                StatusText = Strings.NoBluetoothPermission;
                return;
            }

            if (!bluetooth.IsEnabled)
            {
                StatusText = Strings.BluetoothOffTurnOn;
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
                StatusText = Strings.NoPairedDevices;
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

        /// <summary>
        /// Connects to a USB receiver: asks for access to the device and, for a USB-to-serial cable, the baud rate
        /// (the last one used with this device first).
        /// </summary>
        /// <param name="device">The device.</param>
        /// <returns>A task that completes when connected or failed.</returns>
        [RelayCommand]
        private async Task ConnectUsbAsync(UsbDeviceInfo? device)
        {
            if (device is null || IsBusy)
            {
                return;
            }

            var key = UsbBaudKey + string.Create(CultureInfo.InvariantCulture, $"{device.VendorId:X4}{device.ProductId:X4}");
            var baud = settings.Get(key, DefaultUsbBaud);
            if (device.NeedsBaudRate)
            {
                var rates = Core.Usb.UsbSerialBaud.Common.OrderByDescending(r => r == baud).ToArray();
                var labels = rates.Select(r => r == baud ? $"{r}  ✓" : r.ToString(CultureInfo.InvariantCulture)).ToArray();
                var picked = await dialogs.DisplayActionSheetAsync(string.Format(CultureInfo.CurrentCulture, Strings.UsbBaudRate, device.Name), Strings.Cancel, null, labels);
                var i = Array.IndexOf(labels, picked);
                if (i < 0)
                {
                    return;
                }

                baud = rates[i];
            }

            if (!await usb.EnsurePermissionAsync(device))
            {
                StatusText = string.Format(CultureInfo.CurrentCulture, Strings.NoUsbPermission, device.Name);
                return;
            }

            IsBusy = true;
            try
            {
                await gnss.ConnectAsync(device.Name, ct => usb.ConnectAsync(device, baud, ct));
                if (gnss.State == ConnectionState.Connected)
                {
                    settings.Set(key, baud);
                }
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Asks for the address of a receiver on the network (the last one filled in), connects to it and remembers it.</summary>
        /// <returns>A task that completes when connected or failed.</returns>
        [RelayCommand]
        private async Task ConnectTcpAsync()
        {
            if (IsBusy)
            {
                return;
            }

            var text = await dialogs.DisplayPromptAsync(
                Strings.TcpReceiver,
                Strings.TcpAddressPrompt,
                Strings.TcpConnect,
                Strings.Cancel,
                keyboard: PromptKeyboard.Url,
                initialValue: settings.Get(TcpAddressKey, string.Empty));
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            if (TcpEndpoint.Parse(text) is not TcpEndpoint endpoint)
            {
                await dialogs.DisplayAlertAsync(Strings.Error, string.Format(CultureInfo.CurrentCulture, Strings.TcpBadAddress, text.Trim()), "OK");
                return;
            }

            // Kept even if the connection fails: the receiver may only be off, and the address need not be typed again.
            var address = endpoint.ToString();
            settings.Set(TcpAddressKey, address);
            TcpDetails = address;

            IsBusy = true;
            try
            {
                await gnss.ConnectAsync(address, ct => TcpGnssConnection.ConnectAsync(endpoint, ct));
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Uses the phone's own GNSS chip as the receiver, after asking for the location permission.</summary>
        /// <returns>A task that completes when connected or failed.</returns>
        [RelayCommand]
        private async Task ConnectBuiltInAsync()
        {
            if (IsBusy)
            {
                return;
            }

            if (!await builtIn.EnsurePermissionAsync())
            {
                StatusText = Strings.NoLocationPermission;
                return;
            }

            if (!builtIn.IsEnabled)
            {
                StatusText = Strings.LocationOffTurnOn;
                return;
            }

            IsBusy = true;
            try
            {
                await gnss.ConnectBuiltInAsync();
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
            var pickedModel = await dialogs.DisplayActionSheetAsync(string.Format(CultureInfo.CurrentCulture, Strings.ReceiverType, gnss.DeviceName), Strings.Cancel, null, labels);
            var mi = Array.IndexOf(labels, pickedModel);
            if (mi < 0)
            {
                return;
            }

            var model = models[mi].Model;

            var rates = ReceiverSetup.Rates(model);
            var rateLabels = rates.Select(r => r switch
            {
                1 => Strings.Rate1Hz,
                5 => Strings.Rate5Hz,
                _ => $"{r:0} Hz",
            }).ToArray();
            var pickedRate = await dialogs.DisplayActionSheetAsync(Strings.PositionRate, Strings.Cancel, null, rateLabels);
            var ri = Array.IndexOf(rateLabels, pickedRate);
            if (ri < 0)
            {
                return;
            }

            var save = await dialogs.DisplayAlertAsync(
                Strings.Saving,
                Strings.SaveToReceiverQuestion,
                Strings.SaveToReceiver,
                Strings.UntilPowerOff);

            settings.Set(SetupModelKey, model.ToString());
            IsBusy = true;
            var status = StatusText;
            try
            {
                var progress = new Progress<string>(text => StatusText = Strings.SetupPrefix + text);
                var results = await new ReceiverConfigurator(receiver).RunAsync(ReceiverSetup.Build(model, rates[ri], save), progress);

                var failed = results.Where(r => r.Outcome != SetupOutcome.Ok && !r.Step.Optional).ToList();
                var lines = results.Select(r => (r.Outcome switch
                {
                    SetupOutcome.Ok => "✓ ",
                    SetupOutcome.Refused => Strings.RefusedPrefix,
                    _ => Strings.NoAnswerPrefix,
                }) + r.Step.Description + (r.Step.Optional && r.Outcome != SetupOutcome.Ok ? Strings.NotNeededSuffix : string.Empty)).ToList();
                if (results.Any(r => r.UsedFallback))
                {
                    lines.Add(Strings.FlashRefused);
                }

                if (failed.Count > 0)
                {
                    lines.Add(failed.All(r => r.Outcome == SetupOutcome.NoAnswer)
                        ? Strings.ReceiverDidNotAnswer
                        : Strings.SomeSettingsRefused);
                }
                else
                {
                    lines.Add(Strings.GstSoon);
                }

                await dialogs.DisplayAlertAsync(
                    failed.Count == 0 ? Strings.ReceiverConfigured : Strings.SetupIncomplete,
                    string.Join(Environment.NewLine, lines),
                    "OK");
            }
            catch (Exception ex)
            {
                await dialogs.DisplayAlertAsync(Strings.Error, ex.Message, "OK");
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
                + string.Format(CultureInfo.CurrentCulture, Strings.ReceiverLine, gnss.DeviceName ?? Strings.None, Environment.NewLine, Environment.NewLine);
            logFile.Export(path, header);
            await sharing.ShareFileAsync(path, Strings.GeoMapLog, "text/plain");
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
            CanSetUp = IsConnected && !gnss.IsBuiltIn;
            ShowBuiltIn = !IsConnected && builtIn.IsAvailable;
            ShowUsb = !IsConnected && UsbDevices.Count > 0;
            StatusText = gnss.State switch
            {
                ConnectionState.Connected => string.Format(CultureInfo.CurrentCulture, Strings.ConnectedTo, gnss.DeviceName),
                ConnectionState.Connecting => string.Format(CultureInfo.CurrentCulture, Strings.ConnectingTo, gnss.DeviceName),
                _ when gnss.LastError is string error => error,
                _ => Strings.ChooseReceiver,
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
                    ? Strings.NoReceiverData
                    : string.Join(
                        " · ",
                        typeCounts.OrderBy(kv => SentenceOrder(kv.Key)).ThenBy(kv => kv.Key)
                              .Select(kv => $"{kv.Key} {kv.Value / seconds:0.#}/s")) +
                      (typeCounts.ContainsKey("GST") ? string.Empty : string.Format(CultureInfo.CurrentCulture, Strings.NoGst, Environment.NewLine));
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
