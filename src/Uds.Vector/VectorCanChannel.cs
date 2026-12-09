using Microsoft.Win32.SafeHandles;
using Uds.Can;
using Uds.Vendors;

namespace Uds.Vector;

/// <summary>
/// Vector XL adapter. Reception is event driven: <c>xlSetNotification</c> hands back a Win32 event
/// handle which the driver signals whenever receive data is queued.
/// </summary>
public sealed class VectorCanChannel : CanChannelBase, IVendorCanChannel
{
    private readonly VectorChannelOptions _options;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private int _portHandle = -1;
    private ulong _accessMask;
    private ulong _permissionMask;
    private SafeWaitHandle? _notificationHandle;
    private RegisteredWaitHandle? _notificationRegistration;
    private ManualResetEvent? _receiveEvent;
    private CancellationTokenSource? _receiver;
    private bool _useCanFd;
    private bool _driverOpen;
    private VendorChannelDescription? _description;

    public VectorCanChannel(VectorChannelOptions? options = null)
    {
        _options = options ?? VectorChannelOptions.Default;
    }

    public CanVendor Vendor => CanVendor.Vector;

    public VendorChannelDescription Description =>
        _description ?? throw new InvalidOperationException("The Vector channel is not open.");

    /// <summary>Access mask resolved from the Vector Hardware Config or from the configured override.</summary>
    public ulong AccessMask => _accessMask;

    protected override Task OnOpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        XlNative.EnsureLibraryAvailable();
        _useCanFd = _options.UseCanFd ?? configuration.SupportsCanFd;

        XlNative.Throw(XlNative.xlOpenDriver(), "xlOpenDriver");
        _driverOpen = true;

        try
        {
            _accessMask = ResolveAccessMask(configuration);
            _permissionMask = _accessMask;

            var interfaceVersion = _useCanFd ? XlNativeTypes.InterfaceVersionV4 : XlNativeTypes.InterfaceVersion;
            var queueSize = ResolveQueueSize(configuration);

            XlNative.Throw(
                XlNative.xlOpenPort(
                    out _portHandle,
                    _options.ApplicationName,
                    _accessMask,
                    ref _permissionMask,
                    queueSize,
                    interfaceVersion,
                    XlNativeTypes.BusTypeCan),
                "xlOpenPort");

            if (_permissionMask == 0)
            {
                throw new XlException(
                    "xlOpenPort granted no init access; the channel is opened by another application",
                    XlStatus.ErrInitAccess);
            }

            ConfigureTiming(configuration);

            if (_options.ListenOnly)
            {
                XlNative.Throw(
                    XlNative.xlCanSetChannelMode(_portHandle, _permissionMask, 0, 1),
                    "xlCanSetChannelMode(listen only)");
            }

            XlNative.Throw(
                XlNative.xlActivateChannel(_portHandle, _permissionMask, XlNativeTypes.BusTypeCan, XlNativeTypes.ActivateNone),
                "xlActivateChannel");

            XlNative.Throw(XlNative.xlResetClock(_portHandle), "xlResetClock");

            _description = BuildDescription(configuration);
            StartEventDrivenReceiver();
        }
        catch
        {
            ReleaseHandles();
            throw;
        }

        return Task.CompletedTask;
    }

    protected override async Task OnCloseAsync(CancellationToken cancellationToken)
    {
        if (_receiver is { } receiver)
        {
            await receiver.CancelAsync().ConfigureAwait(false);
        }

        _notificationRegistration?.Unregister(null);
        _notificationRegistration = null;

        ReleaseHandles();
        CompleteIncoming();
    }

    protected override async ValueTask OnSendAsync(CanFrame frame, CancellationToken cancellationToken)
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
        if (data.Length > XlNativeTypes.MaxMessageLength)
        {
            throw new XlException(
                $"A classic CAN frame carries at most 8 bytes, got {data.Length}.",
                XlStatus.ErrWrongParameter);
        }

        var payload = new Byte8();
        frame.Data.Span.CopyTo(payload);

        var events = new XlNativeTypes.Event
        {
            Tag = XlNativeTypes.TagTransmitMessage,
            TagData = new XlNativeTypes.TagData
            {
                Message = new XlNativeTypes.CanMessage
                {
                    Id = EncodeId(frame),
                    Flags = frame.FrameType == CanFrameType.Remote ? XlNativeTypes.CanMessageFlagRemoteFrame : (ushort)0,
                    Dlc = (byte)data.Length,
                    Data = payload,
                },
            },
        };

        var count = 1u;
        var size = Marshal.SizeOf<XlNativeTypes.Event>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(events, buffer, false);
            XlNative.Throw(
                XlNative.xlCanTransmit(_portHandle, _accessMask, ref count, buffer),
                "xlCanTransmit");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void TransmitFd(CanFrame frame)
    {
        var data = frame.Data.Span;
        if (data.Length > XlNativeTypes.MaxCanFdDataLength)
        {
            throw new XlException(
                $"A CAN FD frame carries at most 64 bytes, got {data.Length}.",
                XlStatus.ErrWrongParameter);
        }

        var payload = new Byte64();
        frame.Data.Span.CopyTo(payload);

        var flags = XlNativeTypes.CanTxMsgFlagEdl;
        if (_options.EnableBitRateSwitch)
        {
            flags |= XlNativeTypes.CanTxMsgFlagBrs;
        }

        if (frame.FrameType == CanFrameType.Remote)
        {
            flags |= XlNativeTypes.CanTxMsgFlagRtr;
        }

        var events = new XlNativeTypes.CanTxEvent
        {
            Tag = XlNativeTypes.CanEventTagRxOk,
            CanMessage = new XlNativeTypes.CanTxMessage
            {
                CanId = EncodeId(frame),
                MsgFlags = flags,
                Dlc = LengthToDlc(data.Length),
                Data = payload,
            },
        };

        var sent = 0u;
        var size = Marshal.SizeOf<XlNativeTypes.CanTxEvent>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(events, buffer, false);
            XlNative.Throw(
                XlNative.xlCanTransmitEx(_portHandle, _accessMask, 1, ref sent, buffer),
                "xlCanTransmitEx");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void StartEventDrivenReceiver()
    {
        XlNative.Throw(
            XlNative.xlSetNotification(_portHandle, out var handle, 1),
            "xlSetNotification");

        // The driver owns the event and signals it on every queued receive event, exactly as the
        // vendor demo does (it wraps the handle into a SafeWaitHandle and blocks on it).
        _receiveEvent = new ManualResetEvent(false)
        {
            SafeWaitHandle = new SafeWaitHandle(new IntPtr(handle), ownsHandle: false),
        };

        _receiver = new CancellationTokenSource();

        _notificationRegistration = ThreadPool.RegisterWaitForSingleObject(
            _receiveEvent,
            (_, timedOut) =>
            {
                if (!timedOut)
                {
                    DrainQueue();
                }
            },
            null,
            100,
            executeOnlyOnce: false);
    }

    private void DrainQueue()
    {
        while (!(_receiver?.IsCancellationRequested ?? true))
        {
            try
            {
                if (!(_useCanFd ? TryReceiveFd() : TryReceiveClassic()))
                {
                    return;
                }
            }
            catch (Exception error)
            {
                CompleteIncoming(error);
                return;
            }
        }
    }

    private bool TryReceiveClassic()
    {
        var size = Marshal.SizeOf<XlNativeTypes.Event>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(default(XlNativeTypes.Event), buffer, false);

            var count = 1u;
            var status = XlNative.xlReceive(_portHandle, ref count, buffer);
            if (status == XlStatus.ErrQueueIsEmpty)
            {
                return false;
            }

            XlNative.Throw(status, "xlReceive");
            if (count == 0)
            {
                return false;
            }

            var received = Marshal.PtrToStructure<XlNativeTypes.Event>(buffer);
            if (received.Tag != XlNativeTypes.TagReceiveMessage)
            {
                // Chip state, sync pulses and timer events are not bus frames.
                return true;
            }

            var message = received.TagData.Message;
            var length = Math.Min((int)message.Dlc, XlNativeTypes.MaxMessageLength);
            var data = new byte[length];
            for (var index = 0; index < length; index++)
            {
                data[index] = message.Data[index];
            }

            Publish(new CanFrame(
                message.Id & ~XlNativeTypes.CanExtMessageId,
                data,
                (message.Id & XlNativeTypes.CanExtMessageId) != 0 ? CanIdType.Extended : CanIdType.Standard,
                (message.Flags & XlNativeTypes.CanMessageFlagErrorFrame) != 0
                    ? CanFrameType.Error
                    : (message.Flags & XlNativeTypes.CanMessageFlagRemoteFrame) != 0
                        ? CanFrameType.Remote
                        : CanFrameType.Data,
                received.TimeStamp / 1000UL));

            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private bool TryReceiveFd()
    {
        var size = Marshal.SizeOf<XlNativeTypes.CanEvent>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(default(XlNativeTypes.CanEvent), buffer, false);

            var status = XlNative.xlCanReceive(_portHandle, buffer);
            if (status == XlStatus.ErrQueueIsEmpty)
            {
                return false;
            }

            XlNative.Throw(status, "xlCanReceive");

            var received = Marshal.PtrToStructure<XlNativeTypes.CanEvent>(buffer);
            if (received.Tag != XlNativeTypes.CanEventTagRxOk)
            {
                return true;
            }

            var message = received.TagData.RxMessage;
            var length = Math.Min(DlcToLength(message.Dlc), XlNativeTypes.MaxCanFdDataLength);
            var data = new byte[length];
            for (var index = 0; index < length; index++)
            {
                data[index] = message.Data[index];
            }

            Publish(new CanFrame(
                message.CanId & ~XlNativeTypes.CanExtMessageId,
                data,
                (message.CanId & XlNativeTypes.CanExtMessageId) != 0 ? CanIdType.Extended : CanIdType.Standard,
                (message.MsgFlags & XlNativeTypes.CanTxMsgFlagRtr) != 0 ? CanFrameType.Remote : CanFrameType.Data,
                received.TimeStampSync / 1000UL));

            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private ulong ResolveAccessMask(CanChannelConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (_options.AccessMask is { } configured && configured != 0)
        {
            return configured;
        }

        if (TryReadConfiguredMask(out var mask, out var status))
        {
            return mask;
        }

        if (!_options.AllowHardwareConfigPopup)
        {
            throw new XlException(
                $"No channel is assigned to application '{_options.ApplicationName}' in Vector Hardware Config. "
                + "Assign a channel there, or set VectorChannelOptions.AccessMask explicitly for headless use.",
                status);
        }

        // Create the application entry, let the user assign a channel, then read the assignment back.
        // xlSetApplConfig with hardwareType/index/channel 0 creates the entry in "not assigned" state.
        _ = XlNative.xlSetApplConfig(_options.ApplicationName, 0, 0, 0, 0, XlNativeTypes.BusTypeCan);

        XlNative.Throw(
            XlNative.xlPopupHwConfig(null, _options.HardwareConfigWaitMilliseconds),
            "xlPopupHwConfig");

        if (TryReadConfiguredMask(out var assigned, out _))
        {
            return assigned;
        }

        throw new XlException(
            $"Application '{_options.ApplicationName}' is still unassigned after the Vector Hardware Config dialog. "
            + "Assign a CAN channel to it, or set VectorChannelOptions.AccessMask explicitly.",
            XlStatus.ErrWrongParameter);
    }

    private bool TryReadConfiguredMask(out ulong mask, out XlStatus status)
    {
        mask = 0;

        status = XlNative.xlGetApplConfig(
            _options.ApplicationName,
            0,
            out var hardwareType,
            out var hardwareIndex,
            out var channelIndex,
            XlNativeTypes.BusTypeCan);

        if (status != XlStatus.Success)
        {
            return false;
        }

        mask = XlNative.xlGetChannelMask(hardwareType, (int)hardwareIndex, (int)channelIndex);
        return mask != 0;
    }

    private uint ResolveQueueSize(CanChannelConfiguration configuration)
    {
        // CAN FD queues are sized in bytes and must be a power of two; classic CAN queues count events.
        var requested = _options.ReceiveQueueSize;
        if (_useCanFd)
        {
            return Math.Max(8192u, (uint)Math.Pow(2, Math.Ceiling(Math.Log2(Math.Max(requested, 8192u)))));
        }

        var size = Math.Clamp(requested, 16u, 32768u);
        return (uint)Math.Pow(2, Math.Round(Math.Log2(size)));
    }

    private void ConfigureTiming(CanChannelConfiguration configuration)
    {
        if (!_useCanFd)
        {
            XlNative.Throw(
                XlNative.xlCanSetChannelBitrate(_portHandle, _permissionMask, (uint)configuration.BitRate),
                "xlCanSetChannelBitrate");
            return;
        }

        var timing = _options.CanFdConfiguration
            ?? XlCanFdConfiguration.FromBitRates(configuration.BitRate, configuration.DataBitRate);

        var native = new XlNativeTypes.CanFdConfiguration
        {
            ArbitrationBitRate = timing.ArbitrationBitRate,
            SjwAbr = timing.ArbitrationSjw,
            Tseg1Abr = timing.ArbitrationTseg1,
            Tseg2Abr = timing.ArbitrationTseg2,
            DataBitRate = timing.DataBitRate,
            SjwDbr = timing.DataSjw,
            Tseg1Dbr = timing.DataTseg1,
            Tseg2Dbr = timing.DataTseg2,
            Options = (byte)(timing.NonIso ? 1 : 0),
        };

        var size = Marshal.SizeOf<XlNativeTypes.CanFdConfiguration>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(native, buffer, false);
            XlNative.Throw(
                XlNative.xlCanFdSetConfiguration(_portHandle, _permissionMask, buffer),
                "xlCanFdSetConfiguration");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private VendorChannelDescription BuildDescription(CanChannelConfiguration configuration)
    {
        var name = string.Empty;
        var serial = string.Empty;

        try
        {
            name = ReadChannelName();
        }
        catch (XlException)
        {
            // The name is informational; a driver that does not answer must not break opening.
        }

        return new VendorChannelDescription
        {
            Vendor = CanVendor.Vector,
            Hardware = name,
            SerialNumber = serial,
            ChannelIndex = configuration.ChannelIndex,
            ArbitrationBitRate = configuration.BitRate,
            DataBitRate = _useCanFd ? configuration.DataBitRate : 0,
        };
    }

    private string ReadChannelName()
    {
        var size = Marshal.SizeOf<XlNativeTypes.DriverConfig>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var config = new XlNativeTypes.DriverConfig
            {
                Channels = Enumerable.Range(0, 64)
                    .Select(_ => new XlNativeTypes.DriverConfigChannel { Name = string.Empty, TransceiverName = string.Empty })
                    .ToArray(),
            };

            Marshal.StructureToPtr(config, buffer, false);
            XlNative.Throw(XlNative.xlGetDriverConfig(buffer), "xlGetDriverConfig");

            config = Marshal.PtrToStructure<XlNativeTypes.DriverConfig>(buffer);
            for (var index = 0; index < config.ChannelCount && index < config.Channels.Length; index++)
            {
                if ((config.Channels[index].ChannelMask & _accessMask) != 0)
                {
                    return config.Channels[index].Name;
                }
            }

            return string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void ReleaseHandles()
    {
        _notificationRegistration = null;
        _receiveEvent?.Dispose();
        _receiveEvent = null;
        _notificationHandle?.Dispose();
        _notificationHandle = null;

        _receiver?.Dispose();
        _receiver = null;

        if (_portHandle >= 0)
        {
            _ = XlNative.xlDeactivateChannel(_portHandle, _accessMask);
            _ = XlNative.xlClosePort(_portHandle);
            _portHandle = -1;
        }

        if (_driverOpen)
        {
            _ = XlNative.xlCloseDriver();
            _driverOpen = false;
        }

        _description = null;
    }

    private static uint EncodeId(CanFrame frame) =>
        frame.IdType == CanIdType.Extended ? frame.Identifier | XlNativeTypes.CanExtMessageId : frame.Identifier;

    internal static byte LengthToDlc(int length)
    {
        if (length <= 8)
        {
            return (byte)length;
        }

        if (length <= 12)
        {
            return 9;
        }

        if (length <= 16)
        {
            return 10;
        }

        if (length <= 20)
        {
            return 11;
        }

        if (length <= 24)
        {
            return 12;
        }

        if (length <= 32)
        {
            return 13;
        }

        if (length <= 48)
        {
            return 14;
        }

        return 15;
    }

    internal static int DlcToLength(byte dlc) => dlc switch
    {
        <= 8 => dlc,
        9 => 12,
        10 => 16,
        11 => 20,
        12 => 24,
        13 => 32,
        14 => 48,
        _ => 64,
    };
}
