using AdaptArch.Devices.Printing;
using AdaptArch.Devices.Samples.Contracts;
using Microsoft.Extensions.Logging;

namespace AdaptArch.Devices.Samples;

// One discovery serves every request, as one discovery served the whole console menu. A
// browse costs up to 90 seconds and a subnet probe costs minutes, so neither runs again
// until the person asks for it.
internal sealed class PrinterCatalog
{
    // The slow part of a browse is the network and not the spooler: a printer that accepts
    // a TLS connection and then fails the handshake costs four probes with a timeout each.
    // A cap that trips discards every source, the queues of the local spooler included, so
    // it is set well past what an office network needs.
    private static readonly TimeSpan BrowseBudget = TimeSpan.FromSeconds(90);

    private readonly IPrinterManager _manager;
    private readonly ILogger<PrinterCatalog> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<PrinterDevice> _devices = [];
    private bool _discovered;

    public PrinterCatalog(IPrinterManager manager, ILogger<PrinterCatalog> logger)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(logger);
        _manager = manager;
        _logger = logger;
    }

    // The last result, or a first discovery. Two browsers that press Refresh together must
    // not both pay for the browse, so the gate lets one through and the other reads what it
    // found.
    public async Task<IReadOnlyList<PrinterDevice>> GetAsync(bool refresh, bool probe, CancellationToken cancellationToken)
    {
        if (_discovered && !refresh && !probe)
        {
            return _devices;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_discovered && !refresh && !probe)
            {
                return _devices;
            }

            var found = await BrowseAsync(cancellationToken).ConfigureAwait(false);
            if (found.Count == 0 && probe)
            {
                found = await ProbeAsync(cancellationToken).ConfigureAwait(false);
            }

            _devices = found;
            _discovered = true;
            return _devices;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    // Both reads are opt-in because each costs one request per channel. They are what
    // merges the channels of one printer and fills in its capabilities.
    private Task<IReadOnlyList<PrinterDevice>> BrowseAsync(CancellationToken cancellationToken) =>
        DiscoverWithinAsync(new() { ReadIdentity = true, ReadCapabilities = true }, BrowseBudget, "browse", cancellationToken);

    // Nothing advertised itself, so probe every local address on TCP port 9100.
    private Task<IReadOnlyList<PrinterDevice>> ProbeAsync(CancellationToken cancellationToken) =>
        DiscoverWithinAsync(
            new()
            {
                // The caller that falls back here already browsed and found nothing.
                IncludeMdns = false,
                IncludeSpooler = false,
                Probe = new NetworkPrinterDiscoveryOptions
                {
                    Hosts = NetworkPrinterDiscoveryOptions.LocalSubnetHosts(),
                    ConnectTimeout = TimeSpan.FromMilliseconds(500),
                    MaxDegreeOfParallelism = 64,
                },
                ReadIdentity = true,
                ReadCapabilities = true,
            },
            TimeSpan.FromMinutes(2),
            "subnet probe",
            cancellationToken);

    // A cap that trips throws away what every source found, so it is logged: an empty list
    // otherwise reads as "nothing answered".
    private async Task<IReadOnlyList<PrinterDevice>> DiscoverWithinAsync(
        PrinterManagerOptions options,
        TimeSpan budget,
        string what,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(budget);
        try
        {
            return await _manager.DiscoverAsync(options, timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return [];
        }
        catch (Exception exception) when (exception is PrinterDiscoveryException or OperationCanceledException)
        {
            _logger.LogWarning(
                "The {What} stopped after {Seconds} s and nothing it found is listed: {Reason}",
                what,
                budget.TotalSeconds,
                exception.Message);
            return [];
        }
    }

    // A printer identifier names a channel, or the device. Both must resolve, because the
    // page sends back whichever identifier it showed.
    public bool TryFind(PrinterId id, out PrinterDevice device, out DiscoveredPrinter channel)
    {
        var text = id.ToString();
        foreach (var candidate in _devices)
        {
            foreach (var reachable in candidate.Channels)
            {
                if (String.Equals(reachable.Id.ToString(), text, StringComparison.OrdinalIgnoreCase))
                {
                    device = candidate;
                    channel = reachable;
                    return true;
                }
            }

            if (String.Equals(candidate.Id.ToString(), text, StringComparison.OrdinalIgnoreCase))
            {
                device = candidate;
                channel = candidate.Channels.Count > 0 ? candidate.Channels[0] : null;
                return true;
            }
        }

        device = null;
        channel = null;
        return false;
    }

    // A channel with no job queue reports the job done as soon as it took the bytes, so
    // there is nothing to watch. An identifier that is not in the catalog is treated as a
    // queue: the watch then reports the real reason it cannot follow the job.
    public bool HasJobQueue(PrinterId id) =>
        !TryFind(id, out _, out var channel) || channel is null || channel.HasJobQueue;

    public AcceptsDto Accepts(PrinterId id, string contentType)
    {
        if (!TryFind(id, out var device, out var channel) || channel is null)
        {
            return new AcceptsDto(null, null);
        }

        return new AcceptsDto(device.Accepts(channel, contentType), Reads(channel));
    }

    // The list the channel does read is the useful next step, so it travels with the
    // refusal instead of leaving the person to go and look it up.
    internal static string Reads(DiscoveredPrinter channel)
    {
        if (!String.IsNullOrWhiteSpace(channel.Info.DriverName))
        {
            return channel.Info.DriverName;
        }

        var formats = channel.Configuration?.SupportedDocumentFormats;
        return formats is null || formats.Count == 0 ? null : String.Join(", ", formats);
    }
}
