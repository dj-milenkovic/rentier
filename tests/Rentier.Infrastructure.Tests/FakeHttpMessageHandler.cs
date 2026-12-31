using System.Net;

namespace Rentier.Infrastructure.Tests;

internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly string _response;
    private readonly HttpStatusCode _statusCode;
    public int CallCount { get; private set; }

    internal FakeHttpMessageHandler(string response,
        HttpStatusCode statusCode = HttpStatusCode.OK)
    { _response = response; _statusCode = statusCode; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken ct)
    {
        CallCount++;
        return Task.FromResult(new HttpResponseMessage(_statusCode)
        { Content = new StringContent(_response) });
    }
}
