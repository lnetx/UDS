using Uds.Diagnostics;
using Uds.IsoTp;
using Uds.Vendors;

namespace Uds.Vendors.Hosting;

/// <summary>Everything needed to talk UDS to one ECU over one vendor channel.</summary>
public sealed record DiagnosticLinkOptions
{
    public required VendorChannelRequest Channel { get; init; }

    public required DiagnosticAddressing Addressing { get; init; }

    public IsoTpProtocolParameters? IsoTp { get; init; }

    public UdsClientOptions? Client { get; init; }

    /// <summary>Uses CAN FD framing when the ISO-TP parameters are not given explicitly.</summary>
    public bool UseCanFdIsoTp { get; init; }
}

/// <summary>
/// A ready to use UDS connection: vendor channel, ISO-TP transport and client, wired in the same
/// way for every hardware vendor.
/// </summary>
public sealed class DiagnosticLink : IAsyncDisposable
{
    private readonly IVendorCanChannel _channel;
    private readonly IsoTpTransport _transport;
    private readonly UdsClient _client;

    private DiagnosticLink(IVendorCanChannel channel, IsoTpTransport transport, UdsClient client)
    {
        _channel = channel;
        _transport = transport;
        _client = client;
    }

    public IVendorCanChannel Channel => _channel;

    public IsoTpTransport Transport => _transport;

    public UdsClient Client => _client;

    public VendorChannelDescription Description => _channel.Description;

    /// <summary>Raised for every complete request/response pair, for a message log in the tester UI.</summary>
    public event EventHandler<DiagnosticTrace>? Traced
    {
        add => _transport.Traced += value;
        remove => _transport.Traced -= value;
    }

    public static async Task<DiagnosticLink> OpenAsync(
        DiagnosticLinkOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var channel = await CanChannelFactory
            .OpenAsync(options.Channel, cancellationToken)
            .ConfigureAwait(false);

        IsoTpTransport? transport = null;
        UdsClient? client = null;
        try
        {
            var parameters = options.IsoTp
                ?? (options.UseCanFdIsoTp || options.Channel.Configuration.SupportsCanFd
                    ? IsoTpProtocolParameters.CanFd
                    : IsoTpProtocolParameters.Default);

            transport = new IsoTpTransport(channel, options.Addressing, parameters);
            transport.Start();

            client = new UdsClient(transport, options.Client);
            return new DiagnosticLink(channel, transport, client);
        }
        catch
        {
            if (client is not null)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
            else if (transport is not null)
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                await channel.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _client.DisposeAsync().ConfigureAwait(false);
        await _transport.DisposeAsync().ConfigureAwait(false);
        await _channel.DisposeAsync().ConfigureAwait(false);
    }
}
