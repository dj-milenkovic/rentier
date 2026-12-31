using System.Net;

namespace Rentier.Infrastructure.Tests.ExchangeRates;

internal sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<Uri> Requests { get; } = [];

    internal static RecordingHandler Serving(string html, HttpStatusCode status = HttpStatusCode.OK)
        => new(_ => new HttpResponseMessage(status) { Content = new StringContent(html) });

    internal static RecordingHandler Throwing()
        => new(_ => throw new HttpRequestException("Connection refused"));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request.RequestUri!);
        return Task.FromResult(respond(request));
    }
}
