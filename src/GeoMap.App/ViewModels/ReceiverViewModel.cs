using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoMap.App.Services;
using GeoMap.Core.Gnss;

namespace GeoMap.App.ViewModels;

/// <summary>Choosing the receiver among paired devices, connecting, and the raw NMEA log.</summary>
public sealed partial class ReceiverViewModel : ObservableObject
{
    private const int MaxLogLines = 60;
    private const string LastDeviceKey = "receiver.lastAddress";

    private readonly IBluetoothConnector _bluetooth;
    private readonly GnssService _gnss;
    private readonly ConcurrentQueue<string> _pending = new();
    private readonly LinkedList<string> _log = new();

    public ReceiverViewModel(IBluetoothConnector bluetooth, GnssService gnss, IDispatcher dispatcher)
    {
        _bluetooth = bluetooth;
        _gnss = gnss;

        _gnss.StateChanged += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateState);
        _gnss.SentenceReceived += (_, line) =>
        {
            CountSentence(line);
            if (!IsLogPaused)
                _pending.Enqueue(line);
        };

        // NMEA can come at 10 Hz with dozens of sentences per epoch: refresh the log twice a second, not per line.
        var timer = dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(500);
        timer.Tick += (_, _) => FlushLog();
        timer.Start();

        UpdateState();
    }

    public ObservableCollection<BluetoothDeviceInfo> Devices { get; } = [];

    [ObservableProperty] private string statusText = "";

    [RelayCommand]
    private Task NtripAsync() => Shell.Current.GoToAsync("ntrip");
    [ObservableProperty] private bool isConnected;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isLogPaused;
    [ObservableProperty] private string logText = "";

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (!_bluetooth.IsAvailable)
        {
            StatusText = "Устройството няма Bluetooth.";
            return;
        }

        if (!await _bluetooth.EnsurePermissionAsync())
        {
            StatusText = "Няма разрешение за Bluetooth.";
            return;
        }

        if (!_bluetooth.IsEnabled)
        {
            StatusText = "Bluetooth е изключен. Включете го и опитайте пак.";
            return;
        }

        // Last used receiver first, then devices that advertise SPP, then the rest by name.
        var last = Preferences.Default.Get<string?>(LastDeviceKey, null);
        var ordered = _bluetooth.GetPairedDevices()
            .OrderByDescending(d => d.Address == last)
            .ThenByDescending(d => d.HasSerialPort)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase);

        Devices.Clear();
        foreach (var d in ordered)
            Devices.Add(d);

        if (Devices.Count == 0)
            StatusText = "Няма сдвоени устройства. Сдвоете приемника от настройките на Android.";
        else
            UpdateState();
    }

    [RelayCommand]
    private async Task ConnectAsync(BluetoothDeviceInfo? device)
    {
        if (device is null || IsBusy)
            return;

        IsBusy = true;
        try
        {
            await _gnss.ConnectAsync(device);
            if (_gnss.State == ConnectionState.Connected)
                Preferences.Default.Set(LastDeviceKey, device.Address);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task DisconnectAsync() => _gnss.DisconnectAsync();

    private const string SetupModelKey = "receiver.setupModel";

    /// <summary>
    /// Makes the receiver send GGA, RMC and GST (the accuracy) at the chosen rate, so it works without u-center or
    /// UPrecise. Only message output and rate change; ports and baud rates are left alone.
    /// </summary>
    [RelayCommand]
    private async Task SetupAsync()
    {
        if (_gnss.Receiver is not { } receiver || IsBusy)
            return;

        var models = new (ReceiverModel Model, string Text)[]
        {
            (ReceiverModel.UbloxF9, "u-blox F9 (ZED-F9P, C099-F9P)"),
            (ReceiverModel.UbloxM8, "u-blox M8 (NEO-M8N)"),
            (ReceiverModel.Unicore, "Unicore UM980 / UM982"),
        };
        var guess = ReceiverSetup.GuessModel(_gnss.DeviceName)
                    ?? (Enum.TryParse<ReceiverModel>(Preferences.Default.Get(SetupModelKey, ""), out var last) ? last : (ReceiverModel?)null);
        var labels = models.Select(m => m.Model == guess ? m.Text + "  ✓" : m.Text).ToArray();
        var pickedModel = await Shell.Current.DisplayActionSheetAsync($"Тип на приемника „{_gnss.DeviceName}“", "Отказ", null, labels);
        var mi = Array.IndexOf(labels, pickedModel);
        if (mi < 0)
            return;
        var model = models[mi].Model;

        var rates = ReceiverSetup.Rates(model);
        var rateLabels = rates.Select(r => r switch
        {
            1 => "1 Hz (за запис на точки)",
            5 => "5 Hz (за трасиране)",
            _ => $"{r:0} Hz",
        }).ToArray();
        var pickedRate = await Shell.Current.DisplayActionSheetAsync("Честота на позициите", "Отказ", null, rateLabels);
        var ri = Array.IndexOf(rateLabels, pickedRate);
        if (ri < 0)
            return;

        var save = await Shell.Current.DisplayAlertAsync("Запазване",
            "Да запиша ли настройките в паметта на приемника, за да останат след изключване?", "Запиши", "Само до изключване");

        Preferences.Default.Set(SetupModelKey, model.ToString());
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
            }) + r.Step.Description + (r.Step.Optional && r.Outcome != SetupOutcome.Ok ? " (не е нужно)" : "")).ToList();
            if (results.Any(r => r.UsedFallback))
                lines.Add("Приемникът не прие запис във Flash; настройките са запазени в паметта с батерия.");
            if (failed.Count > 0)
                lines.Add(failed.All(r => r.Outcome == SetupOutcome.NoAnswer)
                    ? "Приемникът не отговори. Проверете типа и дали Bluetooth модулът предава команди към приемника."
                    : "Част от настройките не са приети.");
            else
                lines.Add("Точността (GST) ще се покаже до няколко секунди.");
            await Shell.Current.DisplayAlertAsync(failed.Count == 0 ? "Приемникът е настроен" : "Настройката не е пълна",
                string.Join("\n", lines), "OK");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Грешка", ex.Message, "OK");
        }
        finally
        {
            IsBusy = false;
            StatusText = status;
            UpdateState();
        }
    }

    [RelayCommand]
    private void ClearLog()
    {
        _pending.Clear();
        _log.Clear();
        LogText = "";
    }

    private void UpdateState()
    {
        IsConnected = _gnss.State == ConnectionState.Connected;
        StatusText = _gnss.State switch
        {
            ConnectionState.Connected => $"Свързан с {_gnss.DeviceName}",
            ConnectionState.Connecting => $"Свързване с {_gnss.DeviceName}…",
            _ when _gnss.LastError is { } error => error,
            _ => "Изберете приемник.",
        };
    }

    // Sentences per type over the last few seconds, to see at a glance what the receiver sends (is GST there?).
    private readonly Dictionary<string, int> _typeCounts = [];
    private DateTime _countStart = DateTime.UtcNow;

    [ObservableProperty] private string sentenceStats = "";

    private void CountSentence(string line)
    {
        var comma = line.IndexOf(',');
        if (comma < 4)
            return;
        // "$GNGGA" -> "GGA"; proprietary "$PUBX" / "$command" keep their name.
        var type = line[1] == 'P' || comma != 6 ? line[1..comma] : line[3..comma];
        lock (_typeCounts)
            _typeCounts[type] = _typeCounts.GetValueOrDefault(type) + 1;
    }

    private void UpdateSentenceStats()
    {
        var seconds = (DateTime.UtcNow - _countStart).TotalSeconds;
        if (seconds < 5)
            return;
        lock (_typeCounts)
        {
            static int Order(string t) => t switch { "GGA" => 0, "RMC" => 1, "GST" => 2, "GSA" => 3, "GSV" => 4, _ => 5 };
            SentenceStats = _typeCounts.Count == 0
                ? "Няма данни от приемника."
                : string.Join(" · ", _typeCounts.OrderBy(kv => Order(kv.Key)).ThenBy(kv => kv.Key)
                      .Select(kv => $"{kv.Key} {kv.Value / seconds:0.#}/s")) +
                  (_typeCounts.ContainsKey("GST") ? "" : "\nНяма GST: точността не се знае. Бутон „Настрой“ го включва.");
            _typeCounts.Clear();
            _countStart = DateTime.UtcNow;
        }
    }

    private void FlushLog()
    {
        UpdateSentenceStats();
        if (_pending.IsEmpty)
            return;

        while (_pending.TryDequeue(out var line))
        {
            _log.AddLast(line);
            if (_log.Count > MaxLogLines)
                _log.RemoveFirst();
        }

        LogText = string.Join('\n', _log);
    }
}
