using System.Globalization;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Uds.Can;
using Uds.Vendors;

namespace Uds.Peak;

/// <summary>
/// PCAN-Basic adapter. Reception is event driven: the driver signals a Win32 event
/// (<c>PCAN_RECEIVE_EVENT</c>) whenever frames are queued, so no polling is needed.
/// </summary>
public sealed class PcanCanChannel : CanChannelBase, IVendorCanChannel
{
    private readonly PcanChannel _channel;
    private readonly PcanChannelOptions _options;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private AutoResetEvent? _receiveEvent;
    private RegisteredWaitHandle? _receiveRegistration;
    private CancellationTokenSource? _receiver;
    private bool _useCanFd;
    private CanChannelConfiguration? _configuration;
    private VendorChannelDescription? _description;

    public PcanCanChannel(PcanChannel channel, PcanChannelOptions? options = null)
    {
        _channel = channel;
        _options = options ?? PcanChannelOptions.Default;
    }

    public CanVendor Vendor => CanVendor.Peak;

    public VendorChannelDescription Description =>
        _description ?? throw new InvalidOperationException("The PCAN channel is not open.");

    protected override Task OnOpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        PcanNative.EnsureLibraryAvailable();
        _configuration = configuration;
        _useCanFd = _options.UseCanFd ?? configuration.SupportsCanFd;

        var status = _useCanFd
            ? PCANBasic.InitializeFD((ushort)_channel, BuildFdBitRate(configuration))
            : PCANBasic.Initialize((ushort)_channel, MapBitRate(configuration.BitRate));

        if (status != TPCANStatus.PCAN_ERROR_OK)
        {
            throw new PcanException($"Initializing PCAN channel 0x{(ushort)_channel:X4} failed", status);
        }

        var hardwareName = ReadHardwareName();
        _description = new VendorChannelDescription
        {
            Vendor = CanVendor.Peak,
            Hardware = string.IsNullOrWhiteSpace(hardwareName) ? _channel.ToString() : hardwareName,
            ChannelIndex = configuration.ChannelIndex,
            ArbitrationBitRate = configuration.BitRate,
            DataBitRate = _useCanFd ? configuration.DataBitRate : 0,
        };

        StartEventDrivenReceiver();
        return Task.CompletedTask;
    }

    protected override async Task OnCloseAsync(CancellationToken cancellationToken)
    {
        if (_receiver is { } receiver)
        {
            await receiver.CancelAsync().ConfigureAwait(false);
        }

        _receiveRegistration?.Unregister(null);
        _receiveRegistration = null;

        _receiveEvent?.Dispose();
        _receiveEvent = null;
        _receiver?.Dispose();
        _receiver = null;

        PCANBasic.Uninitialize((ushort)_channel);
        _description = null;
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
                WriteFd(frame);
            }
            else
            {
                WriteClassic(frame);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void WriteClassic(CanFrame frame)
    {
        var data = frame.Data.Span;
        if (data.Length > 8)
        {
            throw new PcanException(
                $"A classic CAN frame carries at most 8 bytes, got {data.Length}.",
                TPCANStatus.PCAN_ERROR_ILLPARAMVAL);
        }

        var message = new TPCANMsg
        {
            ID = frame.Identifier,
            MSGTYPE = ToMessageType(frame),
            LEN = (byte)data.Length,
            DATA = new byte[8],
        };
        data.CopyTo(message.DATA);

        var status = PCANBasic.Write((ushort)_channel, ref message);
        if (status != TPCANStatus.PCAN_ERROR_OK)
        {
            throw new PcanException("PCAN Write failed", status);
        }
    }

    private void WriteFd(CanFrame frame)
    {
        var data = frame.Data.Span;
        if (data.Length > 64)
        {
            throw new PcanException(
                $"A CAN FD frame carries at most 64 bytes, got {data.Length}.",
                TPCANStatus.PCAN_ERROR_ILLPARAMVAL);
        }

        var message = new TPCANMsgFD
        {
            ID = frame.Identifier,
            MSGTYPE = ToMessageType(frame) | TPCANMessageType.PCAN_MESSAGE_FD
                | (_options.EnableBitRateSwitch ? TPCANMessageType.PCAN_MESSAGE_BRS : 0),
            DLC = LengthToDlc(data.Length),
            DATA = new byte[64],
        };
        data.CopyTo(message.DATA);

        var status = PCANBasic.WriteFD((ushort)_channel, ref message);
        if (status != TPCANStatus.PCAN_ERROR_OK)
        {
            throw new PcanException("PCAN WriteFD failed", status);
        }
    }

    private void StartEventDrivenReceiver()
    {
        _receiveEvent = new AutoResetEvent(false);
        var handle = (uint)_receiveEvent.SafeWaitHandle.DangerousGetHandle().ToInt64();

        var status = PCANBasic.SetValue((ushort)_channel, TPCANParameter.PCAN_RECEIVE_EVENT, ref handle, sizeof(uint));
        if (status != TPCANStatus.PCAN_ERROR_OK)
        {
            throw new PcanException("Registering the PCAN receive event failed", status);
        }

        _receiver = new CancellationTokenSource();

        // The driver signals the event on every enqueued frame; the callback drains the queue
        // until it reports PCAN_ERROR_QRCVEMPTY, matching the vendor demo's behaviour.
        _receiveRegistration = ThreadPool.RegisterWaitForSingleObject(
            _receiveEvent,
            (_, timedOut) =>
            {
                if (!timedOut)
                {
                    DrainQueue();
                }
            },
            null,
            _options.ReceiveWaitMilliseconds,
            executeOnlyOnce: false);
    }

    private void DrainQueue()
    {
        while (!(_receiver?.IsCancellationRequested ?? true))
        {
            try
            {
                if (!(_useCanFd ? TryReadFd() : TryReadClassic()))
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

    private bool TryReadClassic()
    {
        var status = PCANBasic.Read((ushort)_channel, out var message, out var timestamp);
        if (status == TPCANStatus.PCAN_ERROR_QRCVEMPTY)
        {
            return false;
        }

        if (status != TPCANStatus.PCAN_ERROR_OK)
        {
            return false;
        }

        var length = Math.Min((int)message.LEN, message.DATA?.Length ?? 0);
        var data = new byte[length];
        if (data.Length > 0)
        {
            Array.Copy(message.DATA!, data, length);
        }

        Publish(new CanFrame(
            message.ID,
            data,
            (message.MSGTYPE & TPCANMessageType.PCAN_MESSAGE_EXTENDED) != 0 ? CanIdType.Extended : CanIdType.Standard,
            ToFrameType(message.MSGTYPE),
            ToMicroseconds(timestamp)));

        return true;
    }

    private bool TryReadFd()
    {
        var status = PCANBasic.ReadFD((ushort)_channel, out var message, out var timestamp);
        if (status == TPCANStatus.PCAN_ERROR_QRCVEMPTY)
        {
            return false;
        }

        if (status != TPCANStatus.PCAN_ERROR_OK)
        {
            return false;
        }

        var length = Math.Min(DlcToLength(message.DLC), message.DATA?.Length ?? 0);
        var data = new byte[length];
        if (data.Length > 0)
        {
            Array.Copy(message.DATA!, data, length);
        }

        Publish(new CanFrame(
            message.ID,
            data,
            (message.MSGTYPE & TPCANMessageType.PCAN_MESSAGE_EXTENDED) != 0 ? CanIdType.Extended : CanIdType.Standard,
            ToFrameType(message.MSGTYPE),
            timestamp));

        return true;
    }

    private string ReadHardwareName()
    {
        var buffer = new StringBuilder(256);
        var status = PCANBasic.GetValue((ushort)_channel, TPCANParameter.PCAN_HARDWARE_NAME, buffer, (uint)buffer.Capacity);
        return status == TPCANStatus.PCAN_ERROR_OK ? buffer.ToString().Trim() : string.Empty;
    }

    private string BuildFdBitRate(CanChannelConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(_options.CanFdBitRateString))
        {
            return _options.CanFdBitRateString;
        }

        // 80 MHz clock, 500 kbit/s arbitration and 2 Mbit/s data phase with a 80% sample point.
        var arbitration = BuildFdSegment(configuration.BitRate, 80_000_000, "nom");
        var data = BuildFdSegment(configuration.DataBitRate, 80_000_000, "data");
        return string.Join(",", arbitration, data);
    }

    private static IEnumerable<string> BuildFdSegment(int bitRate, int clock, string prefix)
    {
        var prescaler = Math.Max(1, clock / (bitRate * 10));
        yield return prefix == "nom" ? $"nom_brp={prescaler}" : $"data_brp={prescaler}";
        yield return $"{prefix}_tseg1=7";
        yield return $"{prefix}_tseg2=2";
        yield return $"{prefix}_sjw=1";
    }

    private static TPCANBaudrate MapBitRate(int bitRate) => bitRate switch
    {
        1_000_000 => TPCANBaudrate.PCAN_BAUD_1M,
        800_000 => TPCANBaudrate.PCAN_BAUD_800K,
        500_000 => TPCANBaudrate.PCAN_BAUD_500K,
        250_000 => TPCANBaudrate.PCAN_BAUD_250K,
        125_000 => TPCANBaudrate.PCAN_BAUD_125K,
        100_000 => TPCANBaudrate.PCAN_BAUD_100K,
        50_000 => TPCANBaudrate.PCAN_BAUD_50K,
        20_000 => TPCANBaudrate.PCAN_BAUD_20K,
        10_000 => TPCANBaudrate.PCAN_BAUD_10K,
        _ => throw new PcanException(
            $"PCAN-Basic has no preset for {bitRate.ToString(CultureInfo.InvariantCulture)} bit/s; "
            + "configure the channel in PCAN-View or use a CAN FD channel.",
            TPCANStatus.PCAN_ERROR_ILLPARAMVAL),
    };

    private static TPCANMessageType ToMessageType(CanFrame frame)
    {
        var type = frame.IdType == CanIdType.Extended
            ? TPCANMessageType.PCAN_MESSAGE_EXTENDED
            : TPCANMessageType.PCAN_MESSAGE_STANDARD;

        return frame.FrameType == CanFrameType.Remote ? type | TPCANMessageType.PCAN_MESSAGE_RTR : type;
    }

    private static CanFrameType ToFrameType(TPCANMessageType type)
    {
        if ((type & TPCANMessageType.PCAN_MESSAGE_ERRFRAME) != 0)
        {
            return CanFrameType.Error;
        }

        return (type & TPCANMessageType.PCAN_MESSAGE_RTR) != 0 ? CanFrameType.Remote : CanFrameType.Data;
    }

    private static ulong ToMicroseconds(TPCANTimestamp timestamp) =>
        ((ulong)timestamp.millis_overflow << 32 | timestamp.millis) * 1000UL + timestamp.micros;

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
