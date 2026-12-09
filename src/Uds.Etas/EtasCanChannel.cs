using Uds.Can;
using Uds.Vendors;

namespace Uds.Etas;

/// <summary>
/// ETAS BOA / OCI adapter. Receive is callback driven: OCI invokes <c>onFrame</c> the moment a
/// frame passes the queue's filter, so no polling or event handle is involved.
/// </summary>
public sealed class EtasCanChannel : CanChannelBase, IVendorCanChannel
{
    private readonly EtasChannelOptions _options;
    private readonly List<OciNativeTypes.CanRxCallback> _callbacks = [];
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private IntPtr _controller = IntPtr.Zero;
    private IntPtr _txQueue = IntPtr.Zero;
    private IntPtr _rxQueue = IntPtr.Zero;
    private VendorChannelDescription? _description;

    public EtasCanChannel(string deviceUri, EtasChannelOptions? options = null)
        : this((options ?? EtasChannelOptions.Default) with { DeviceUri = deviceUri })
    {
    }

    public EtasCanChannel(EtasChannelOptions? options = null)
    {
        _options = options ?? EtasChannelOptions.Default;
    }

    public CanVendor Vendor => CanVendor.Etas;

    public VendorChannelDescription Description =>
        _description ?? throw new InvalidOperationException("The ETAS channel is not open.");

    protected override Task OnOpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (string.IsNullOrWhiteSpace(_options.DeviceUri))
        {
            throw new InvalidOperationException(
                "No ETAS device URI is configured. Pass the URI (for example 'ES582:1') to the constructor "
                + "or set EtasChannelOptions.DeviceUri.");
        }

        // The native runtime is 32-bit only; report a bitness mismatch before the loader fails opaquely.
        OciNative.EnsureProcessBitness();
        OciNative.EnsureLibraryAvailable();

        var version = new OciNativeTypes.Version { Major = 1 };
        OciNative.Throw(
            OciNative.OCI_CreateCANControllerVersion(_options.DeviceUri, ref version, out _controller),
            "OCI_CreateCANControllerVersion");

        try
        {
            OpenController(configuration);
            CreateQueues(configuration);
        }
        catch
        {
            ReleaseHandles();
            throw;
        }

        _description = new VendorChannelDescription
        {
            Vendor = CanVendor.Etas,
            Hardware = _options.DeviceUri,
            SerialNumber = string.Empty,
            ChannelIndex = configuration.ChannelIndex,
            ArbitrationBitRate = configuration.BitRate,
            DataBitRate = _options.UseCanFd ? configuration.DataBitRate : 0,
        };

        return Task.CompletedTask;
    }

    protected override Task OnCloseAsync(CancellationToken cancellationToken)
    {
        ReleaseHandles();
        CompleteIncoming();
        return Task.CompletedTask;
    }

    protected override async ValueTask OnSendAsync(CanFrame frame, CancellationToken cancellationToken)
    {
        if (frame.FrameType == CanFrameType.Error)
        {
            return;
        }

        var data = frame.Data.Span;
        if (data.Length > 8)
        {
            throw new EtasOciException(
                $"OCI classic CAN messages carry at most 8 bytes, got {data.Length}.",
                -1);
        }

        var payload = new Byte8();
        frame.Data.Span.CopyTo(payload);

        var message = new OciNativeTypes.CanMessage
        {
            Type = OciNativeTypes.MessageTypeTx,
            Data = new OciNativeTypes.CanMessageData
            {
                TxMessage = new OciNativeTypes.CanTxMessage
                {
                    FrameId = frame.Identifier,
                    Flags = EncodeFlags(frame),
                    Dlc = (byte)data.Length,
                    Data = payload,
                },
            },
        };

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            OciNative.Throw(
                OciNative.OCI_WriteCANData(
                    _txQueue,
                    OciNativeTypes.OciNoTime,
                    [message],
                    1,
                    IntPtr.Zero),
                "OCI_WriteCANData");
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void OpenController(CanChannelConfiguration configuration)
    {
        var canConfiguration = new OciNativeTypes.CanConfiguration
        {
            Baudrate = (uint)configuration.BitRate,
            SamplePoint = _options.SamplePointPercent,
            SamplesPerBit = OciNativeTypes.CanOneSamplePerBit,
            BtlCycles = _options.BtlCycles,
            Sjw = 1,
            SyncEdge = OciNativeTypes.CanSingleSyncEdge,
            PhysicalMedia = OciNativeTypes.CanMediaHighSpeed,
            SelfReceptionMode = _options.SelfReception
                ? OciNativeTypes.SelfReceptionOn
                : OciNativeTypes.SelfReceptionOff,
            BusParticipationMode = 2,
            CanFdEnabled = _options.UseCanFd ? 1u : 0u,
            CanFdConfig = new OciNativeTypes.CanFdConfiguration
            {
                DataBitRate = (uint)configuration.DataBitRate,
                DataSamplePoint = _options.SamplePointPercent,
                DataBtlCycles = _options.BtlCycles,
                DataSjw = 1,
            },
        };

        var properties = new OciNativeTypes.CanControllerProperties
        {
            Mode = OciNativeTypes.ControllerModeRunning,
        };

        OciNative.Throw(
            OciNative.OCI_OpenCANController(_controller, ref canConfiguration, ref properties),
            "OCI_OpenCANController");
    }

    private void CreateQueues(CanChannelConfiguration configuration)
    {
        var txConfiguration = new OciNativeTypes.CanTxQueueConfiguration();
        OciNative.Throw(
            OciNative.OCI_CreateCANTxQueue(_controller, ref txConfiguration, out _txQueue),
            "OCI_CreateCANTxQueue");

        var callback = new OciNativeTypes.CanRxCallback(OnFrameReceived);
        _callbacks.Add(callback);

        var rxConfiguration = new OciNativeTypes.CanRxQueueConfiguration
        {
            OnFrame = Marshal.GetFunctionPointerForDelegate(callback),
            OnEvent = IntPtr.Zero,
            SelfReceptionMode = _options.SelfReception
                ? OciNativeTypes.SelfReceptionOn
                : OciNativeTypes.SelfReceptionOff,
        };

        OciNative.Throw(
            OciNative.OCI_CreateCANRxQueue(_controller, ref rxConfiguration, out _rxQueue),
            "OCI_CreateCANRxQueue");

        // Without a white filter OCI drops every frame.
        var filter = new[]
        {
            new OciNativeTypes.CanRxFilter
            {
                FrameIdValue = 0,
                FrameIdMask = 0,
                Tag = 0,
            },
        };

        OciNative.Throw(
            OciNative.OCI_AddCANFrameFilter(_rxQueue, filter, 1),
            "OCI_AddCANFrameFilter");
    }

    private void OnFrameReceived(IntPtr userData, IntPtr messagePointer)
    {
        if (messagePointer == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var message = Marshal.PtrToStructure<OciNativeTypes.CanMessage>(messagePointer);
            if (message.Type != OciNativeTypes.MessageTypeRx)
            {
                return;
            }

            var received = message.Data.RxMessage;
            var length = Math.Min((int)received.Dlc, 8);
            var data = new byte[length];
            for (var index = 0; index < length; index++)
            {
                data[index] = received.Data[index];
            }

            Publish(new CanFrame(
                received.FrameId,
                data,
                (received.Flags & OciNativeTypes.CanMessageFlagExtended) != 0
                    ? CanIdType.Extended
                    : CanIdType.Standard,
                (received.Flags & OciNativeTypes.CanMessageFlagRemote) != 0
                    ? CanFrameType.Remote
                    : CanFrameType.Data,
                (ulong)Math.Max(0, received.TimeStamp)));
        }
        catch (Exception error)
        {
            CompleteIncoming(error);
        }
    }

    private void ReleaseHandles()
    {
        _callbacks.Clear();

        if (_rxQueue != IntPtr.Zero)
        {
            _ = OciNative.OCI_DestroyCANRxQueue(_rxQueue);
            _rxQueue = IntPtr.Zero;
        }

        if (_txQueue != IntPtr.Zero)
        {
            _ = OciNative.OCI_DestroyCANTxQueue(_txQueue);
            _txQueue = IntPtr.Zero;
        }

        if (_controller != IntPtr.Zero)
        {
            _ = OciNative.OCI_CloseCANController(_controller);
            _ = OciNative.OCI_DestroyCANController(_controller);
            _controller = IntPtr.Zero;
        }

        _description = null;
    }

    private static ushort EncodeFlags(CanFrame frame)
    {
        var flags = 0;
        if (frame.IdType == CanIdType.Extended)
        {
            flags |= unchecked((int)OciNativeTypes.CanMessageFlagExtended);
        }

        if (frame.FrameType == CanFrameType.Remote)
        {
            flags |= (int)OciNativeTypes.CanMessageFlagRemote;
        }

        return (ushort)flags;
    }
}
