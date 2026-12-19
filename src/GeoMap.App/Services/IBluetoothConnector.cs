using GeoMap.Core.Gnss;

namespace GeoMap.App.Services;

/// <param name="HasSerialPort">The device advertised the Serial Port Profile (from Android's cached service list).</param>
public sealed record BluetoothDeviceInfo(string Name, string Address, bool HasSerialPort = false)
{
    public string Details => HasSerialPort ? $"{Address} · SPP" : Address;
}

/// <summary>Bluetooth Classic (SPP) access. The Android implementation is in Platforms/Android.</summary>
public interface IBluetoothConnector
{
    /// <summary>Asks for the Bluetooth permission if needed. Returns false if the user refused.</summary>
    Task<bool> EnsurePermissionAsync();

    bool IsAvailable { get; }
    bool IsEnabled { get; }

    /// <summary>Devices paired in the system Bluetooth settings.</summary>
    IReadOnlyList<BluetoothDeviceInfo> GetPairedDevices();

    /// <summary>Opens an SPP (RFCOMM) link to a paired device.</summary>
    Task<IGnssConnection> ConnectAsync(BluetoothDeviceInfo device, CancellationToken ct);
}
