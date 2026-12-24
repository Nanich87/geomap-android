namespace GeoMap.App.Droid
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Android.Hardware.Usb;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Usb;
    using GeoMap.Presentation.Resources;

    /// <summary>
    /// A USB-to-serial device opened as a receiver connection: the chip's serial line is set up (baud rate, 8N1, DTR and
    /// RTS on), then data goes through the bulk endpoints. The setup sequences follow the Linux drivers.
    /// </summary>
    public sealed class UsbSerialPort : IGnssConnection
    {
        /// <summary>Timeout of a control request, ms.</summary>
        private const int ControlTimeout = 1000;

        /// <summary>A read waits this long for data before checking that the device is still there, ms.</summary>
        private const int ReadTimeout = 200;

        /// <summary>Timeout of a write, ms.</summary>
        private const int WriteTimeout = 2000;

        // Request types: class or vendor requests to the interface or the device, in or out.
        private const int ClassOut = 0x21;
        private const int VendorOut = 0x40;
        private const int VendorIn = 0xC0;
        private const int VendorInterfaceOut = 0x41;

        private readonly UsbManager manager;
        private readonly UsbDevice device;
        private readonly UsbDeviceConnection connection;
        private readonly UsbSerialChip chip;
        private readonly List<UsbInterface> claimed = [];
        private readonly Lock readSync = new();
        private readonly Lock writeSync = new();
        private UsbEndpoint? readEndpoint;
        private UsbEndpoint? writeEndpoint;
        private byte[] readBuffer = [];
        private byte[] pending = [];
        private int pendingStart;
        private int pendingCount;
        private int dataInterface;
        private bool ftdiStatusBytes;
        private volatile bool closed;

        /// <summary>Keeps the opened device; <see cref="Open"/> sets it up.</summary>
        /// <param name="manager">The USB manager, to see whether the device is still plugged in.</param>
        /// <param name="device">The device.</param>
        /// <param name="connection">The opened device.</param>
        /// <param name="chip">The device's USB-to-serial chip.</param>
        /// <param name="name">The receiver's name.</param>
        private UsbSerialPort(UsbManager manager, UsbDevice device, UsbDeviceConnection connection, UsbSerialChip chip, string name)
        {
            this.manager = manager;
            this.device = device;
            this.connection = connection;
            this.chip = chip;
            Name = name;
            var stream = new PortStream(this);
            Input = stream;
            Output = stream;
        }

        /// <inheritdoc />
        public string Name { get; }

        /// <inheritdoc />
        public Stream Input { get; }

        /// <inheritdoc />
        public Stream Output { get; }

        /// <summary>Opens the device and sets up its serial line; the app must already have the permission.</summary>
        /// <param name="manager">The USB manager.</param>
        /// <param name="device">The device.</param>
        /// <param name="chip">The device's USB-to-serial chip.</param>
        /// <param name="name">The receiver's name.</param>
        /// <param name="baudRate">The baud rate; CDC devices may ignore it.</param>
        /// <returns>The open port.</returns>
        public static UsbSerialPort Open(UsbManager manager, UsbDevice device, UsbSerialChip chip, string name, int baudRate)
        {
            var connection = manager.OpenDevice(device)
                ?? throw new IOException(string.Format(CultureInfo.CurrentCulture, Strings.UsbOpenFailed, name));
            var port = new UsbSerialPort(manager, device, connection, chip, name);
            try
            {
                port.SetUp(baudRate);
                return port;
            }
            catch (Exception)
            {
                port.Close();
                throw;
            }
        }

        /// <summary>Stops reading and writing, lets the device go and closes it.</summary>
        /// <returns>A completed task.</returns>
        public ValueTask DisposeAsync()
        {
            Close();
            return ValueTask.CompletedTask;
        }

        /// <summary>The first bulk endpoint of an interface in one direction.</summary>
        /// <param name="intf">The interface.</param>
        /// <param name="direction">In or out.</param>
        /// <returns>The endpoint, or null.</returns>
        private static UsbEndpoint? FindBulk(UsbInterface intf, UsbAddressing direction)
        {
            for (var i = 0; i < intf.EndpointCount; i++)
            {
                var e = intf.GetEndpoint(i);
                if (e is not null && e.Type == UsbAddressing.XferBulk && e.Direction == direction)
                {
                    return e;
                }
            }

            return null;
        }

        /// <summary>Sets up the chip's serial line.</summary>
        /// <param name="baud">The baud rate.</param>
        private void SetUp(int baud)
        {
            switch (chip)
            {
                case UsbSerialChip.CdcAcm:
                {
                    SetUpCdc(baud);
                    break;
                }

                case UsbSerialChip.Prolific:
                {
                    SetUpProlific(baud);
                    break;
                }

                case UsbSerialChip.SiliconLabs:
                {
                    SetUpSiliconLabs(baud);
                    break;
                }

                case UsbSerialChip.Ch34x:
                {
                    SetUpCh34x(baud);
                    break;
                }

                case UsbSerialChip.Ftdi:
                {
                    SetUpFtdi(baud);
                    break;
                }

                default:
                {
                    throw new NotSupportedException(chip.ToString());
                }
            }

            var packet = Math.Max(readEndpoint!.MaxPacketSize, 64);
            readBuffer = new byte[packet * 16];
            pending = new byte[readBuffer.Length];
        }

        /// <summary>
        /// CDC-ACM: the data interface carries the bytes; line coding and DTR/RTS go to the communication interface.
        /// Some native USB receivers refuse the line requests: they do not need them, so a refusal is not an error.
        /// </summary>
        /// <param name="baud">The baud rate.</param>
        private void SetUpCdc(int baud)
        {
            UsbInterface? control = null;
            UsbInterface? data = null;
            UsbInterface? anyBulk = null;
            for (var i = 0; i < device.InterfaceCount; i++)
            {
                var intf = device.GetInterface(i)!;
                if (intf.InterfaceClass == UsbClass.Comm && control is null)
                {
                    control = intf;
                }
                else if (intf.InterfaceClass == UsbClass.CdcData && data is null)
                {
                    data = intf;
                }

                if (anyBulk is null && FindBulk(intf, UsbAddressing.In) is not null && FindBulk(intf, UsbAddressing.Out) is not null)
                {
                    anyBulk = intf;
                }
            }

            data ??= anyBulk;
            if (data is null)
            {
                throw new IOException(string.Format(CultureInfo.CurrentCulture, Strings.UsbNoSerialPort, Name));
            }

            if (control is not null)
            {
                Claim(control);
            }

            ClaimData(data);
            var index = control?.Id ?? data.Id;
            TryControl(ClassOut, 0x20, 0, index, UsbSerialBaud.LineCoding(baud));
            TryControl(ClassOut, 0x22, 0x03, index, null);
        }

        /// <summary>PL2303: the generation decides the start sequence and how the buffers are reset.</summary>
        /// <param name="baud">The baud rate.</param>
        private void SetUpProlific(int baud)
        {
            ClaimData(device.GetInterface(0)!);
            var raw = connection.GetRawDescriptors() ?? [];
            if (raw.Length < 14)
            {
                throw new IOException(string.Format(CultureInfo.CurrentCulture, Strings.UsbOpenFailed, Name));
            }

            var type = UsbSerialChips.DetectProlific(
                raw[4],
                raw[7],
                raw[2] | (raw[3] << 8),
                raw[12] | (raw[13] << 8),
                () => TryControlIn(VendorIn, 0x01, 0x8080, 0, 1) is not null);

            if (type != ProlificType.Hxn)
            {
                // The vendor start sequence of the Linux driver: reads and writes with no documented meaning.
                TryControlIn(VendorIn, 0x01, 0x8484, 0, 1);
                Control(VendorOut, 0x01, 0x0404, 0, null);
                TryControlIn(VendorIn, 0x01, 0x8484, 0, 1);
                TryControlIn(VendorIn, 0x01, 0x8383, 0, 1);
                TryControlIn(VendorIn, 0x01, 0x8484, 0, 1);
                Control(VendorOut, 0x01, 0x0404, 1, null);
                TryControlIn(VendorIn, 0x01, 0x8484, 0, 1);
                TryControlIn(VendorIn, 0x01, 0x8383, 0, 1);
                Control(VendorOut, 0x01, 0, 1, null);
                Control(VendorOut, 0x01, 1, 0, null);
                Control(VendorOut, 0x01, 2, type == ProlificType.Legacy ? 0x24 : 0x44, null);
            }

            Control(ClassOut, 0x20, 0, 0, UsbSerialBaud.LineCoding(baud));
            Control(ClassOut, 0x22, 0x03, 0, null);

            if (type == ProlificType.Hxn)
            {
                // No flow control (register 0x0A), then reset both pipes (register 0x07).
                if (TryControlIn(VendorIn, 0x81, 0x0A, 0, 1) is byte[] flow)
                {
                    TryControl(VendorOut, 0x80, 0x0A, (flow[0] & ~0x1C) | 0x1C, null);
                }

                TryControl(VendorOut, 0x80, 0x07, 0x03, null);
            }
            else if (type == ProlificType.Hx)
            {
                TryControl(VendorOut, 0x01, 8, 0, null);
                TryControl(VendorOut, 0x01, 9, 0, null);
            }
        }

        /// <summary>CP210x: enable the interface, then the rate, 8N1 and DTR/RTS.</summary>
        /// <param name="baud">The baud rate.</param>
        private void SetUpSiliconLabs(int baud)
        {
            var intf = device.GetInterface(0)!;
            ClaimData(intf);
            Control(VendorInterfaceOut, 0x00, 0x0001, intf.Id, null);
            Control(VendorInterfaceOut, 0x1E, 0, intf.Id, UsbSerialBaud.SiliconLabs(baud));
            Control(VendorInterfaceOut, 0x03, 0x0800, intf.Id, null);
            Control(VendorInterfaceOut, 0x07, 0x0303, intf.Id, null);
        }

        /// <summary>CH340/CH341: the start sequence of the Linux driver with the rate written twice, 8N1, DTR/RTS on.</summary>
        /// <param name="baud">The baud rate.</param>
        private void SetUpCh34x(int baud)
        {
            ClaimData(device.GetInterface(0)!);
            TryControlIn(VendorIn, 0x5F, 0, 0, 2);
            Control(VendorOut, 0xA1, 0, 0, null);
            SetCh34xBaud(baud);
            TryControlIn(VendorIn, 0x95, 0x2518, 0, 2);
            Control(VendorOut, 0x9A, 0x2518, 0xC3, null);
            TryControlIn(VendorIn, 0x95, 0x0706, 0, 2);
            Control(VendorOut, 0xA1, 0x501F, 0xD90A, null);
            SetCh34xBaud(baud);

            // The modem lines are active low: clear the DTR (0x20) and RTS (0x40) bits to switch them on.
            Control(VendorOut, 0xA4, ~0x60 & 0xFFFF, 0, null);
        }

        /// <summary>Writes the CH34x rate registers.</summary>
        /// <param name="baud">The baud rate.</param>
        private void SetCh34xBaud(int baud)
        {
            var (r1312, r0f2c) = UsbSerialBaud.Ch34x(baud);
            Control(VendorOut, 0x9A, 0x1312, r1312, null);
            Control(VendorOut, 0x9A, 0x0F2C, r0f2c, null);
        }

        /// <summary>FTDI: reset, DTR/RTS on, no flow control, the rate and 8N1. Every packet read starts with 2 status bytes.</summary>
        /// <param name="baud">The baud rate.</param>
        private void SetUpFtdi(int baud)
        {
            var intf = device.GetInterface(0)!;
            ClaimData(intf);
            var raw = connection.GetRawDescriptors() ?? [];
            var bcdDevice = raw.Length >= 14 ? raw[12] | (raw[13] << 8) : 0;
            var hiSpeed = bcdDevice is 0x700 or 0x800 or 0x900;
            var multiPort = hiSpeed || bcdDevice == 0x500 || device.InterfaceCount > 1;
            var port = multiPort ? intf.Id + 1 : 0;

            Control(VendorOut, 0, 0, port, null);
            Control(VendorOut, 1, 0x0303, port, null);
            Control(VendorOut, 2, 0, port, null);
            var (value, index) = UsbSerialBaud.Ftdi(baud, hiSpeed);
            Control(VendorOut, 3, value, multiPort ? (index << 8) | port : index, null);
            Control(VendorOut, 4, 0x0008, port, null);

            // A short latency timer: NMEA arrives in small pieces, and 16 ms is the chip's default.
            TryControl(VendorOut, 9, 4, port, null);
            ftdiStatusBytes = true;
        }

        /// <summary>Claims an interface, so the system's own driver lets it go.</summary>
        /// <param name="intf">The interface.</param>
        private void Claim(UsbInterface intf)
        {
            if (!connection.ClaimInterface(intf, true))
            {
                throw new IOException(string.Format(CultureInfo.CurrentCulture, Strings.UsbOpenFailed, Name));
            }

            claimed.Add(intf);
        }

        /// <summary>Claims the interface that carries the data and takes its bulk endpoints.</summary>
        /// <param name="intf">The interface.</param>
        private void ClaimData(UsbInterface intf)
        {
            Claim(intf);
            dataInterface = intf.Id;
            readEndpoint = FindBulk(intf, UsbAddressing.In);
            writeEndpoint = FindBulk(intf, UsbAddressing.Out);
            if (readEndpoint is null || writeEndpoint is null)
            {
                throw new IOException(string.Format(CultureInfo.CurrentCulture, Strings.UsbNoSerialPort, Name));
            }
        }

        /// <summary>A control request that must succeed.</summary>
        /// <param name="type">The request type.</param>
        /// <param name="request">The request.</param>
        /// <param name="value">Its value.</param>
        /// <param name="index">Its index.</param>
        /// <param name="data">The bytes to send, if any.</param>
        private void Control(int type, int request, int value, int index, byte[]? data)
        {
            if (!TryControl(type, request, value, index, data))
            {
                throw new IOException(string.Format(CultureInfo.CurrentCulture, Strings.UsbSetupFailed, Name));
            }
        }

        /// <summary>A control request whose refusal does not matter.</summary>
        /// <param name="type">The request type.</param>
        /// <param name="request">The request.</param>
        /// <param name="value">Its value.</param>
        /// <param name="index">Its index.</param>
        /// <param name="data">The bytes to send, if any.</param>
        /// <returns>Whether the device accepted it.</returns>
        private bool TryControl(int type, int request, int value, int index, byte[]? data)
        {
            return connection.ControlTransfer((UsbAddressing)type, request, value, index, data, data?.Length ?? 0, ControlTimeout) >= 0;
        }

        /// <summary>A control request that reads; null when the device refused it.</summary>
        /// <param name="type">The request type.</param>
        /// <param name="request">The request.</param>
        /// <param name="value">Its value.</param>
        /// <param name="index">Its index.</param>
        /// <param name="length">How many bytes to read.</param>
        /// <returns>The bytes, or null.</returns>
        private byte[]? TryControlIn(int type, int request, int value, int index, int length)
        {
            var buffer = new byte[length];
            return connection.ControlTransfer((UsbAddressing)type, request, value, index, buffer, length, ControlTimeout) >= 0 ? buffer : null;
        }

        /// <summary>
        /// Reads what the receiver sent, waiting until something comes; 0 when the port is closed or the device was
        /// unplugged, which ends the receiver's reading.
        /// </summary>
        /// <param name="destination">Where to put the bytes.</param>
        /// <returns>How many bytes were read.</returns>
        private int Read(Span<byte> destination)
        {
            while (true)
            {
                lock (readSync)
                {
                    if (pendingCount > 0)
                    {
                        var n = Math.Min(pendingCount, destination.Length);
                        pending.AsSpan(pendingStart, n).CopyTo(destination);
                        pendingStart += n;
                        pendingCount -= n;
                        return n;
                    }

                    if (closed)
                    {
                        return 0;
                    }

                    var read = connection.BulkTransfer(readEndpoint, readBuffer, 0, readBuffer.Length, ReadTimeout);
                    if (read > 0)
                    {
                        Keep(read);
                    }
                    else if (read < 0 && manager.DeviceList?.ContainsKey(device.DeviceName!) != true)
                    {
                        // Unplugged: a timeout also gives −1, so look whether the device is still there.
                        closed = true;
                        return 0;
                    }
                }
            }
        }

        /// <summary>Moves the bytes just read into the pending buffer, without the FTDI status bytes.</summary>
        /// <param name="read">How many bytes the transfer gave.</param>
        private void Keep(int read)
        {
            pendingStart = 0;
            pendingCount = 0;
            if (!ftdiStatusBytes)
            {
                Array.Copy(readBuffer, pending, read);
                pendingCount = read;
                return;
            }

            var packet = readEndpoint!.MaxPacketSize;
            for (var offset = 0; offset < read; offset += packet)
            {
                var length = Math.Min(packet, read - offset) - 2;
                if (length > 0)
                {
                    Array.Copy(readBuffer, offset + 2, pending, pendingCount, length);
                    pendingCount += length;
                }
            }
        }

        /// <summary>Sends bytes to the receiver: corrections and commands.</summary>
        /// <param name="data">The bytes.</param>
        private void Write(ReadOnlySpan<byte> data)
        {
            lock (writeSync)
            {
                if (closed)
                {
                    throw new IOException(Strings.UsbWriteFailed);
                }

                var buffer = data.ToArray();
                var offset = 0;
                while (offset < buffer.Length)
                {
                    var n = connection.BulkTransfer(writeEndpoint, buffer, offset, Math.Min(buffer.Length - offset, 16384), WriteTimeout);
                    if (n <= 0)
                    {
                        throw new IOException(Strings.UsbWriteFailed);
                    }

                    offset += n;
                }
            }
        }

        /// <summary>Waits for a read or write in progress, then lets the interfaces go and closes the device.</summary>
        private void Close()
        {
            closed = true;
            lock (readSync)
            {
                lock (writeSync)
                {
                    if (chip == UsbSerialChip.SiliconLabs && claimed.Count > 0)
                    {
                        TryControl(VendorInterfaceOut, 0x00, 0, dataInterface, null);
                    }

                    foreach (var intf in claimed)
                    {
                        connection.ReleaseInterface(intf);
                    }

                    claimed.Clear();
                    connection.Close();
                }
            }
        }

        /// <summary>The port as one stream for both directions, which is what the receiver reads and writes.</summary>
        /// <param name="port">The port.</param>
        private sealed class PortStream(UsbSerialPort port) : Stream
        {
            /// <inheritdoc />
            public override bool CanRead => true;

            /// <inheritdoc />
            public override bool CanSeek => false;

            /// <inheritdoc />
            public override bool CanWrite => true;

            /// <inheritdoc />
            public override long Length => throw new NotSupportedException();

            /// <inheritdoc />
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            /// <inheritdoc />
            public override int Read(byte[] buffer, int offset, int count)
            {
                return port.Read(buffer.AsSpan(offset, count));
            }

            /// <inheritdoc />
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                // The read blocks for at most ReadTimeout at a time and ends when the port is closed.
                return new ValueTask<int>(Task.Run(() => port.Read(buffer.Span), cancellationToken));
            }

            /// <inheritdoc />
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                return Task.Run(() => port.Read(buffer.AsSpan(offset, count)), cancellationToken);
            }

            /// <inheritdoc />
            public override void Write(byte[] buffer, int offset, int count)
            {
                port.Write(buffer.AsSpan(offset, count));
            }

            /// <inheritdoc />
            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                return new ValueTask(Task.Run(() => port.Write(buffer.Span), cancellationToken));
            }

            /// <inheritdoc />
            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                return Task.Run(() => port.Write(buffer.AsSpan(offset, count)), cancellationToken);
            }

            /// <inheritdoc />
            public override void Flush()
            {
            }

            /// <inheritdoc />
            public override long Seek(long offset, SeekOrigin origin)
            {
                throw new NotSupportedException();
            }

            /// <inheritdoc />
            public override void SetLength(long value)
            {
                throw new NotSupportedException();
            }
        }
    }
}
