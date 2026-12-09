using System.Globalization;
using System.Text;
using Uds.Can;
using Uds.Vendors;

namespace Uds.Zlg;

/// <summary>
/// Sends and receives CAN / CAN FD frames on a ZLG (周立功) device through zlgcan.dll.
/// The native API is blocking rather than callback based, so receiving runs on a background poller.
/// </summary>
public sealed class ZlgCanChannel : CanChannelBase, IVendorCanChannel
{
    private readonly ZlgDeviceType _deviceType;
    private readonly ZlgChannelOptions _options;
    private readonly int _receiveBatchSize;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private IntPtr _deviceHandle;
    private IntPtr _channelHandle;
    private CancellationTokenSource? _receiver;
    private Task? _receiverTask;
    private bool _useCanFd;
    private byte _channelIndex;
    private VendorChannelDescription? _description;

    public ZlgCanChannel(
        ZlgDeviceType deviceType,
        uint deviceIndex = 0,
        ZlgChannelOptions? options = null)
    {
        _deviceType = deviceType;
        DeviceIndex = deviceIndex;
        _options = options ?? ZlgChannelOptions.Default;
        _receiveBatchSize = Math.Max(1, _options.ReceiveBatchSize);
    }

    public CanVendor Vendor => CanVendor.Zlg;

    public VendorChannelDescription Description =>
        _description ?? throw new InvalidOperationException("The ZLG channel is not open.");

    /// <summary>Index of the physical device, as passed to <c>ZCAN_OpenDevice</c>.</summary>
    public uint DeviceIndex { get; }

    /// <summary>Channel index resolved by the last successful open.</summary>
    public byte ChannelIndex => _channelIndex;

    /// <summary>Reads hardware, firmware and serial information of the opened device.</summary>
    public ZlgDeviceInformation GetDeviceInformation()
    {
        EnsureOpen();

        var info = new ZlgNativeTypes.DeviceInfo
        {
            SerialNumber = new byte[20],
            HardwareType = new byte[40],
            Reserved = new byte[4],
        };

        var size = Marshal.SizeOf<ZlgNativeTypes.DeviceInfo>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, buffer, false);
            if (ZlgNative.ZCAN_GetDeviceInf(_deviceHandle, buffer) != 1)
            {
                throw ZlgCanException.CallFailed("ZCAN_GetDeviceInf", _deviceHandle);
            }

            info = Marshal.PtrToStructure<ZlgNativeTypes.DeviceInfo>(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return new ZlgDeviceInformation(
            info.HwVersion,
            info.FwVersion,
            info.DrVersion,
            info.InVersion,
            info.CanNumber,
            DecodeAnsi(info.SerialNumber),
            DecodeAnsi(info.HardwareType));
    }

    protected override Task OnOpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ZlgNative.EnsureLibraryAvailable();

        _useCanFd = configuration.SupportsCanFd;
        _channelIndex = configuration.ChannelIndex;

        _deviceHandle = ZlgNative.ZCAN_OpenDevice((uint)_deviceType, DeviceIndex, 0);
        if (_deviceHandle == IntPtr.Zero)
        {
            throw new ZlgCanException(
                $"ZCAN_OpenDevice failed for device type {(uint)_deviceType} ({_deviceType}), index {DeviceIndex}. "
                + "Check that the device is connected and that the device type matches the hardware.");
        }

        try
        {
            ConfigureBitRate(configuration);
            InitializeChannel();
            ApplyChannelSettings();

            if (ZlgNative.ZCAN_StartCAN(_channelHandle) != 1)
            {
                throw ZlgCanException.CallFailed("ZCAN_StartCAN", _channelHandle);
            }
        }
        catch
        {
            ReleaseHandles();
            throw;
        }

        _receiver = new CancellationTokenSource();
        _receiverTask = Task.Run(() => ReceiveLoopAsync(_receiver.Token), CancellationToken.None);

        _description = BuildDescription(configuration);
        return Task.CompletedTask;
    }

    private VendorChannelDescription BuildDescription(CanChannelConfiguration configuration)
    {
        var hardware = _deviceType.ToString();
        var serial = string.Empty;

        try
        {
            var info = GetDeviceInformation();
            if (!string.IsNullOrWhiteSpace(info.HardwareType))
            {
                hardware = info.HardwareType;
            }

            serial = info.SerialNumber;
        }
        catch (ZlgCanException)
        {
            // Identification is informational; a driver that does not answer must not break opening.
        }

        return new VendorChannelDescription
        {
            Vendor = CanVendor.Zlg,
            Hardware = hardware,
            SerialNumber = serial,
            ChannelIndex = configuration.ChannelIndex,
            ArbitrationBitRate = configuration.BitRate,
            DataBitRate = _useCanFd ? configuration.DataBitRate : 0,
        };
    }

    protected override async Task OnCloseAsync(CancellationToken cancellationToken)
    {
        if (_receiver is { } receiver)
        {
            await receiver.CancelAsync().ConfigureAwait(false);
        }

        if (_receiverTask is { } task)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _receiver?.Dispose();
        _receiver = null;
        _receiverTask = null;

        ReleaseHandles();
        CompleteIncoming();
    }

    protected override ValueTask OnSendAsync(CanFrame frame, CancellationToken cancellationToken) =>
        SendFrameAsync(frame, cancellationToken);

    private async ValueTask SendFrameAsync(CanFrame frame, CancellationToken cancellationToken)
    {
        if (frame.FrameType == CanFrameType.Error)
        {
            return;
        }

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_useCanFd)
            {
                TransmitFd(frame);
            }
            else
            {
                TransmitClassic(frame);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void TransmitClassic(CanFrame frame)
    {
        var data = frame.Data.Span;
        if (data.Length > 8)
        {
            throw new ZlgCanException(
                $"A classic CAN frame carries at most 8 bytes, got {data.Length}. Enable CAN FD for this channel.");
        }

        var payload = new byte[8];
        data.CopyTo(payload);

        var transmit = new ZlgNativeTypes.TransmitData
        {
            Frame = new ZlgNativeTypes.CanFrame
            {
                CanId = ZlgFrameConverter.EncodeCanId(frame),
                CanDlc = (byte)data.Length,
                Data = payload,
            },
            TransmitType = 0,
        };

        var size = Marshal.SizeOf<ZlgNativeTypes.TransmitData>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(transmit, buffer, false);
            var sent = ZlgNative.ZCAN_Transmit(_channelHandle, buffer, 1);
            if (sent != 1)
            {
                throw new ZlgCanException($"ZCAN_Transmit accepted {sent} of 1 frame.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void TransmitFd(CanFrame frame)
    {
        var data = frame.Data.Span;
        if (data.Length > 64)
        {
            throw new ZlgCanException($"A CAN FD frame carries at most 64 bytes, got {data.Length}.");
        }

        var payload = new byte[64];
        data.CopyTo(payload);

        var transmit = new ZlgNativeTypes.TransmitFdData
        {
            Frame = new ZlgNativeTypes.CanFdFrame
            {
                CanId = ZlgFrameConverter.EncodeCanId(frame),
                Len = (byte)data.Length,
                Flags = _options.EnableBitRateSwitch ? ZlgNativeTypes.CanFdBitRateSwitch : (byte)0,
                Data = payload,
            },
            TransmitType = 0,
        };

        var size = Marshal.SizeOf<ZlgNativeTypes.TransmitFdData>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(transmit, buffer, false);
            var sent = ZlgNative.ZCAN_TransmitFD(_channelHandle, buffer, 1);
            if (sent != 1)
            {
                throw new ZlgCanException($"ZCAN_TransmitFD accepted {sent} of 1 frame.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        var classicSize = Marshal.SizeOf<ZlgNativeTypes.ReceiveData>();
        var fdSize = Marshal.SizeOf<ZlgNativeTypes.ReceiveFdData>();

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var handled = _useCanFd
                    ? ReceiveFdFrames(fdSize)
                    : ReceiveClassicFrames(classicSize);

                if (!handled)
                {
                    await Task.Delay(_options.PollIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception error)
            {
                CompleteIncoming(error);
                return;
            }
        }
    }

    private bool ReceiveClassicFrames(int structureSize)
    {
        if (ZlgNative.ZCAN_GetReceiveNum(_channelHandle, ZlgNative.CanMessageType) == 0)
        {
            return false;
        }

        var buffer = Marshal.AllocHGlobal(structureSize * _receiveBatchSize);
        try
        {
            var received = ZlgNative.ZCAN_Receive(
                _channelHandle,
                buffer,
                (uint)_receiveBatchSize,
                _options.ReceiveWaitTimeMilliseconds);

            for (var index = 0; index < received; index++)
            {
                var item = Marshal.PtrToStructure<ZlgNativeTypes.ReceiveData>(buffer + (index * structureSize));
                if (item.Frame.Data is null)
                {
                    continue;
                }

                Publish(ToCanFrame(item.Frame, item.Timestamp));
            }

            return received > 0;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private bool ReceiveFdFrames(int structureSize)
    {
        if (ZlgNative.ZCAN_GetReceiveNum(_channelHandle, ZlgNative.CanFdMessageType) == 0)
        {
            return false;
        }

        var buffer = Marshal.AllocHGlobal(structureSize * _receiveBatchSize);
        try
        {
            var received = ZlgNative.ZCAN_ReceiveFD(
                _channelHandle,
                buffer,
                (uint)_receiveBatchSize,
                _options.ReceiveWaitTimeMilliseconds);

            for (var index = 0; index < received; index++)
            {
                var item = Marshal.PtrToStructure<ZlgNativeTypes.ReceiveFdData>(buffer + (index * structureSize));
                if (item.Frame.Data is null)
                {
                    continue;
                }

                Publish(ToCanFrame(item.Frame, item.Timestamp));
            }

            return received > 0;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static CanFrame ToCanFrame(ZlgNativeTypes.CanFrame native, ulong timestamp)
    {
        var length = Math.Min(native.CanDlc, (byte)8);
        var data = new byte[length];
        Array.Copy(native.Data, data, length);
        return CreateFrame(native.CanId, data, timestamp);
    }

    private static CanFrame ToCanFrame(ZlgNativeTypes.CanFdFrame native, ulong timestamp)
    {
        var length = Math.Min(native.Len, (byte)64);
        var data = new byte[length];
        Array.Copy(native.Data, data, length);
        return CreateFrame(native.CanId, data, timestamp);
    }

    private static CanFrame CreateFrame(uint canId, byte[] data, ulong timestamp)
    {
        var (identifier, idType, frameType) = ZlgFrameConverter.DecodeCanId(canId);
        return new CanFrame(identifier, data, idType, frameType, timestamp);
    }

    private void InitializeChannel()
    {
        var initConfig = new ZlgNativeTypes.ChannelInitConfig
        {
            CanType = _useCanFd ? ZlgNativeTypes.CanFdFrameType : ZlgNativeTypes.CanFrameType,
        };

        if (_useCanFd)
        {
            initConfig.CanFd = new ZlgNativeTypes.CanFd { AccMask = 0xFFFF_FFFF };
        }
        else
        {
            initConfig.Can = new ZlgNativeTypes.Zcan { AccMask = 0xFFFF_FFFF };
        }

        var size = Marshal.SizeOf<ZlgNativeTypes.ChannelInitConfig>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(initConfig, buffer, false);
            _channelHandle = ZlgNative.ZCAN_InitCAN(_deviceHandle, _channelIndex, buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        if (_channelHandle == IntPtr.Zero)
        {
            throw new ZlgCanException($"ZCAN_InitCAN failed for channel {_channelIndex} of device type {_deviceType}.");
        }
    }

    private void ConfigureBitRate(CanChannelConfiguration configuration)
    {
        if (_useCanFd)
        {
            SetChannelValue("canfd_abit_baud_rate", configuration.BitRate);
            SetChannelValue("canfd_dbit_baud_rate", configuration.DataBitRate);
            return;
        }

        SetChannelValue("baud_rate", configuration.BitRate);
    }

    private void ApplyChannelSettings()
    {
        if (_options.EnableTerminalResistor)
        {
            SetChannelValue("initenal_resistance", 1);
        }

        if (_useCanFd && _options.NonIsoCanFd)
        {
            SetChannelValue("canfd_standard", 0);
        }
    }

    private void SetChannelValue(string property, int value)
    {
        var path = $"{_channelIndex}/{property}";
        var payload = Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture));
        if (ZlgNative.ZCAN_SetValue(_deviceHandle, path, payload) != 1)
        {
            throw new ZlgCanException($"ZCAN_SetValue('{path}', {value}) was rejected by the driver.");
        }
    }

    private void EnsureOpen()
    {
        if (!IsOpen || _deviceHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException("The ZLG channel is not open.");
        }
    }

    private void ReleaseHandles()
    {
        if (_deviceHandle != IntPtr.Zero)
        {
            // A close failure means the driver already dropped the device; nothing left to release.
            _ = ZlgNative.ZCAN_CloseDevice(_deviceHandle);
        }

        _channelHandle = IntPtr.Zero;
        _deviceHandle = IntPtr.Zero;
    }

    private static string DecodeAnsi(byte[] value)
    {
        var end = Array.IndexOf(value, (byte)0);
        var length = end < 0 ? value.Length : end;
        return Encoding.ASCII.GetString(value, 0, length).Trim();
    }
}
