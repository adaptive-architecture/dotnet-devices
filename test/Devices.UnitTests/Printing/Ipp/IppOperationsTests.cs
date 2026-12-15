using AdaptArch.Devices.Printing;
using AdaptArch.Devices.Printing.Ipp;
using SharpIpp.Models.Requests;
using Xunit;

namespace AdaptArch.Devices.UnitTests.Printing.Ipp;

public class IppOperationsTests
{
    private const string Operation = "Get-Printer-Attributes";
    private static readonly Uri Printer = new("ipp://printer.local:631/ipp/print");

    [Fact]
    public async Task SendAsync_MapsAnIppErrorToAPrinterOperationException()
    {
        // 0x0400 is client-error-bad-request.
        var body = IppMessages.Response(0x0400);
        IppOperations operations = new(new IppContext(new HttpClient(new IppMessages.StubHandler(_ => IppMessages.Ok(body)))), Printer, Operation);

        var error = await Assert.ThrowsAsync<PrinterOperationException>(() => operations.SendAsync(
            (client, request, token) => client.GetPrinterAttributesAsync(request, token),
            NewRequest(),
            TestContext.Current.CancellationToken));

        Assert.Contains("printer.local", error.Message, StringComparison.Ordinal);
        Assert.Contains("0x0400", error.Message, StringComparison.Ordinal);

        // The status code, the endpoint and the operation reach the caller as data.
        Assert.Equal(0x0400, error.IppStatusCode);
        Assert.Equal(Printer, error.Endpoint);
        Assert.Equal(Operation, error.Operation);
    }

    [Fact]
    public async Task SendAsync_PutsThePrintersStatusMessageIntoTheError()
    {
        // 0x01 is the operation-attributes-tag; CUPS answers a refused format this way.
        var body = IppMessages.Response(0x0400, 0x01, (0x41, "status-message", "Bad document-format"));
        IppOperations operations = new(new IppContext(new HttpClient(new IppMessages.StubHandler(_ => IppMessages.Ok(body)))), Printer, Operation);

        var error = await Assert.ThrowsAsync<PrinterOperationException>(() => operations.SendAsync(
            (client, request, token) => client.GetPrinterAttributesAsync(request, token),
            NewRequest(),
            TestContext.Current.CancellationToken));

        Assert.Contains("Bad document-format", error.Message, StringComparison.Ordinal);
        Assert.Equal(0x0400, error.IppStatusCode);
    }

    [Fact]
    public async Task SendAsync_MapsAMalformedAnswerToInvalidDataException()
    {
        IppOperations operations = new(new IppContext(new HttpClient(new IppMessages.StubHandler(
            _ => IppMessages.Ok([0x09, 0x09, 0x00])))), Printer, Operation);

        _ = await Assert.ThrowsAsync<InvalidDataException>(() => operations.SendAsync(
            (client, request, token) => client.GetPrinterAttributesAsync(request, token),
            NewRequest(),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SendAsync_ARequestSharpIppRefusesBeforeSending_NamesTheRequest()
    {
        IppOperations operations = new(new IppContext(new HttpClient(new IppMessages.StubHandler(_ => IppMessages.Ok([])))), Printer, "Cancel-Job");
        CancelJobRequest request = new()
        {
            OperationAttributes = new()
            {
                PrinterUri = Printer,
                JobId = 1,
                RequestingUserName = new string('x', 300),
            },
        };

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => operations.SendAsync(
            (client, message, token) => client.CancelJobAsync(message, token),
            request,
            TestContext.Current.CancellationToken));

        Assert.Contains("request to", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("response from", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_NamesTheNoResponseCaseInsteadOfAnEmptyStatusCode()
    {
        // A refused connection reports no HttpStatusCode, so the message must not format
        // an empty "HTTP .".
        ThrowingHandler handler = new(new HttpRequestException("Connection refused"));
        IppOperations operations = new(new IppContext(new HttpClient(handler)), Printer, Operation);

        var error = await Assert.ThrowsAsync<PrinterOperationException>(() => operations.SendAsync(
            (client, request, token) => client.GetPrinterAttributesAsync(request, token),
            NewRequest(),
            TestContext.Current.CancellationToken));

        Assert.DoesNotContain("HTTP .", error.Message, StringComparison.Ordinal);
        Assert.Contains("no HTTP response", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendAsync_KeepsTheRawResponseForMarkerReads()
    {
        var body = IppMessages.Response(0x0000, (0x42, "marker-names", "Black ink"));
        IppOperations operations = new(new IppContext(new HttpClient(new IppMessages.StubHandler(_ => IppMessages.Ok(body)))), Printer, Operation);

        _ = await operations.SendAsync(
            (client, request, token) => client.GetPrinterAttributesAsync(request, token),
            NewRequest(),
            TestContext.Current.CancellationToken);

        Assert.NotNull(operations.LastRawResponse);
    }

    private static GetPrinterAttributesRequest NewRequest() =>
        new() { OperationAttributes = new() { PrinterUri = Printer } };

    // Throws before any response exists, so there is no HttpStatusCode.
    private sealed class ThrowingHandler : HttpMessageHandler
    {
        private readonly Exception _exception;

        public ThrowingHandler(Exception exception) => _exception = exception;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw _exception;
    }

    [Fact]
    public async Task SendAsync_HttpErrorWithAnIppBody_NamesTheHttpStatus()
    {
        // A printer needing authentication answers 401 with an IPP body.
        var body = IppMessages.Response(0x0000);
        IppOperations operations = new(new IppContext(new HttpClient(new IppMessages.StubHandler(
            _ => new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized) { Content = new ByteArrayContent(body) }))), Printer, Operation);

        var error = await Assert.ThrowsAsync<PrinterOperationException>(() => operations.SendAsync(
            (client, request, token) => client.GetPrinterAttributesAsync(request, token),
            NewRequest(),
            TestContext.Current.CancellationToken));

        Assert.Contains("401", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_ClientTimeout_ThrowsTimeoutException()
    {
        // HttpClient reports its own timeout as a TaskCanceledException.
        ThrowingHandler handler = new(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout."));
        IppOperations operations = new(new IppContext(new HttpClient(handler)), Printer, Operation);

        _ = await Assert.ThrowsAsync<TimeoutException>(() => operations.SendAsync(
            (client, request, token) => client.GetPrinterAttributesAsync(request, token),
            NewRequest(),
            TestContext.Current.CancellationToken));
    }
}
