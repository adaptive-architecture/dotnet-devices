using System.Net;
using System.Text;
using AdaptArch.Devices.Printing;
using AdaptArch.Devices.Printing.Ipp;
using Xunit;

namespace AdaptArch.Devices.UnitTests.Printing.Ipp;

public class IppPrinterTests
{
    private static readonly NetworkPrinterEndpoint Endpoint = NetworkPrinterEndpoint.Ipp("printer.local");

    [Fact]
    public async Task PrintAsync_ReturnsTheJobIdentifierThePrinterAssigned()
    {
        // 0x21 integer, 0x23 enum, 0x02 job-attributes group. Job state 3 is pending.
        var job = IppMessages.Response(0x0000, 0x02, (0x21, "job-id", 42), (0x23, "job-state", 3));
        IppMessages.StubHandler handler = new(_ => IppMessages.Ok(job));
        using IppPrinter printer = new(Endpoint, new HttpClient(handler));

        var result = await printer.PrintAsync(
            PrinterPayload.FromString("^XA^XZ", PrinterContentTypes.Zpl),
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal("42", result.JobId);
        Assert.Equal(PrintJobState.Queued, result.State);
        Assert.Empty(result.DroppedOptions);
    }

    [Fact]
    public async Task PrintAsync_ThrowRejectsAnUnsupportedOptionBeforeItPrints()
    {
        var attributes = IppMessages.Response(0x0000,
            (0x44, "sides-supported", "one-sided"),
            (0x22, "color-supported", (byte)0),
            (0x44, "media-supported", "iso_a4_210x297mm"));
        IppMessages.StubHandler handler = new(_ => IppMessages.Ok(attributes));
        using IppPrinter printer = new(Endpoint, new HttpClient(handler));

        _ = await Assert.ThrowsAsync<NotSupportedException>(() => printer.PrintAsync(
            PrinterPayload.FromString("^XA^XZ", PrinterContentTypes.Zpl),
            new PrintOptions { Duplex = DuplexMode.LongEdge, OnUnsupported = UnsupportedOptionBehavior.Throw },
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PrintAsync_DocumentFormatComesFromThePayloadContentType()
    {
        // 0x02 is the job-attributes group.
        var job = IppMessages.Response(0x0000, 0x02, (0x21, "job-id", 1), (0x23, "job-state", 3));
        IppMessages.CapturingHandler handler = new(job);
        using IppPrinter printer = new(Endpoint, new HttpClient(handler));

        _ = await printer.PrintAsync(
            PrinterPayload.FromString("%PDF-1.4", PrinterContentTypes.Pdf),
            null,
            TestContext.Current.CancellationToken);

        // The handler reads the body while the document stream is still open.
        var text = Encoding.Latin1.GetString(handler.RequestBodies[^1]);
        Assert.Contains(PrinterContentTypes.Pdf, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PrintAsync_DropNamesTheRemovedOptionOnTheReturnedJob()
    {
        var attributes = IppMessages.Response(0x0000,
            (0x44, "sides-supported", "one-sided"),
            (0x22, "color-supported", (byte)0),
            (0x44, "media-supported", "iso_a4_210x297mm"));
        // 0x02 is the job-attributes group.
        var job = IppMessages.Response(0x0000, 0x02, (0x21, "job-id", 7), (0x23, "job-state", 3));
        var requestCount = 0;
        IppMessages.StubHandler handler = new(_ =>
        {
            requestCount++;
            // 1 is the resolver probe, 2 the configuration read, 3 the print submission.
            return requestCount <= 2 ? IppMessages.Ok(attributes) : IppMessages.Ok(job);
        });
        using IppPrinter printer = new(Endpoint, new HttpClient(handler));

        var result = await printer.PrintAsync(
            PrinterPayload.FromString("^XA^XZ", PrinterContentTypes.Zpl),
            new PrintOptions { Duplex = DuplexMode.LongEdge, OnUnsupported = UnsupportedOptionBehavior.Drop },
            TestContext.Current.CancellationToken);

        Assert.Equal("7", result.JobId);
        Assert.Equal(PrintJobState.Queued, result.State);
        Assert.Equal([nameof(PrintOptions.Duplex)], result.DroppedOptions);
    }

    [Fact]
    public async Task GetConfigurationAsync_ReadsOneTimeAndKeepsTheAnswer()
    {
        var attributes = IppMessages.Response(0x0000, (0x22, "color-supported", (byte)1));
        IppMessages.StubHandler handler = new(_ => IppMessages.Ok(attributes));
        using IppPrinter printer = new(Endpoint, new HttpClient(handler));

        var first = await printer.GetConfigurationAsync(TestContext.Current.CancellationToken);
        var second = await printer.GetConfigurationAsync(TestContext.Current.CancellationToken);

        Assert.True(first.SupportsColor);
        Assert.Same(first, second);
        // One probe from the resolver and one attribute read. No second read.
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task GetStatusAsync_ReportsTheState()
    {
        var attributes = IppMessages.Response(0x0000,
            (0x23, "printer-state", 4),
            (0x44, "printer-state-reasons", "media-empty"));
        IppMessages.StubHandler handler = new(_ => IppMessages.Ok(attributes));
        using IppPrinter printer = new(Endpoint, new HttpClient(handler));

        var status = await printer.GetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal(PrinterStatusState.Processing, status.State);
        Assert.Equal("media-empty", status.Detail);
    }


    [Fact]
    public async Task PrintAsync_SendsTheRequestingUserName()
    {
        var job = IppMessages.Response(0x0000, 0x02, (0x21, "job-id", 1), (0x23, "job-state", 3));
        IppMessages.CapturingHandler handler = new(job);
        using IppPrinter printer = new(Endpoint, new HttpClient(handler));

        _ = await printer.PrintAsync(
            PrinterPayload.FromString("^XA^XZ", PrinterContentTypes.Zpl),
            new PrintOptions { RequestingUserName = "kiosk-7" },
            TestContext.Current.CancellationToken);
        _ = await printer.PrintAsync(
            PrinterPayload.FromString("^XA^XZ", PrinterContentTypes.Zpl),
            null,
            TestContext.Current.CancellationToken);

        Assert.Contains("kiosk-7", Encoding.Latin1.GetString(handler.RequestBodies[^2]), StringComparison.Ordinal);
        // Unset, it is the user this process runs as, which is what lp sends.
        var processUser = String.IsNullOrWhiteSpace(Environment.UserName) ? PrintOptions.DefaultRequestingUserName : Environment.UserName;
        Assert.Contains(processUser, Encoding.Latin1.GetString(handler.RequestBodies[^1]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PrintAsync_ClipsAJobNameLongerThanIppCarries()
    {
        var job = IppMessages.Response(0x0000, 0x02, (0x21, "job-id", 1), (0x23, "job-state", 3));
        IppMessages.CapturingHandler handler = new(job);
        using IppPrinter printer = new(Endpoint, new HttpClient(handler));

        var returned = await printer.PrintAsync(
            PrinterPayload.FromString("hello", PrinterContentTypes.OctetStream),
            new PrintOptions { JobName = new string('x', 300) },
            TestContext.Current.CancellationToken);

        // 255 octets is the RFC 8011 cap on a name: SharpIpp refuses a longer request
        // rather than send it, and a job name too long for a queue window is not worth
        // losing the job over.
        Assert.Equal(new string('x', 255), returned.JobName);
        var sent = Encoding.Latin1.GetString(handler.RequestBodies[^1]);
        Assert.Contains(new string('x', 255), sent, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 256), sent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PrintAsync_ClipsAJobNameBetweenCharactersNotWithinOne()
    {
        var job = IppMessages.Response(0x0000, 0x02, (0x21, "job-id", 1), (0x23, "job-state", 3));
        IppMessages.CapturingHandler handler = new(job);
        using IppPrinter printer = new(Endpoint, new HttpClient(handler));

        // Two octets each: 127 fit in 255, the 128th would end at 256.
        var returned = await printer.PrintAsync(
            PrinterPayload.FromString("hello", PrinterContentTypes.OctetStream),
            new PrintOptions { JobName = new string('é', 200) },
            TestContext.Current.CancellationToken);

        Assert.Equal(new string('é', 127), returned.JobName);
    }

    [Fact]
    public async Task PrintAsync_AfterDispose_Throws()
    {
        IppPrinter printer = new(Endpoint);
        printer.Dispose();

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => printer.PrintAsync(
            PrinterPayload.FromString("^XA^XZ", PrinterContentTypes.Zpl),
            null,
            TestContext.Current.CancellationToken));
    }
}
