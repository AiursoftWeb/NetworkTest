using System.Net;
using System.Reflection;
using Aiursoft.NetworkTest.Services;

namespace Aiursoft.NetworkTest.Tests;

[TestClass]
public class LatencyServicesTests
{
    private sealed class MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(handler(request));
        }
    }

    private sealed class MockHttpClientFactory(Func<string, HttpMessageHandler> handlerFactory) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            return new HttpClient(handlerFactory(name), disposeHandler: true);
        }
    }

    private sealed class MixedFailureLatencyService(
        IHttpClientFactory httpClientFactory,
        TableRenderer tableRenderer) : LatencyTestServiceBase(httpClientFactory, tableRenderer)
    {
        public override string TestName => "Mock Mixed Latency";
        protected override string HttpClientName => "MockClient";

        protected override List<(string Name, string Url)> Endpoints { get; } =
        [
            ("Healthy-1", "http://127.0.0.1/ok1"),
            ("Failing-1", "http://127.0.0.1/fail1"),
            ("Failing-2", "http://127.0.0.1/fail2")
        ];
    }

    [TestMethod]
    public void DomesticLatencyTestService_HasExpectedConfiguration()
    {
        var factory = new MockHttpClientFactory(_ => new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)));
        var service = new DomesticLatencyTestService(factory, new TableRenderer());

        Assert.AreEqual("China Products Latency", service.TestName);

        var httpClientName = typeof(DomesticLatencyTestService)
            .GetProperty("HttpClientName", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(service) as string;
        Assert.AreEqual("DomesticQualityTest", httpClientName);

        var endpoints = typeof(DomesticLatencyTestService)
            .GetProperty("Endpoints", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(service) as List<(string Name, string Url)>;
        Assert.IsNotNull(endpoints);
        Assert.IsNotEmpty(endpoints);
    }

    [TestMethod]
    public void InternationalLatencyTestService_HasExpectedConfiguration()
    {
        var factory = new MockHttpClientFactory(_ => new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)));
        var service = new InternationalLatencyTestService(factory, new TableRenderer());

        Assert.AreEqual("Global Products Latency", service.TestName);

        var httpClientName = typeof(InternationalLatencyTestService)
            .GetProperty("HttpClientName", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(service) as string;
        Assert.AreEqual("InternationalQualityTest", httpClientName);

        var endpoints = typeof(InternationalLatencyTestService)
            .GetProperty("Endpoints", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(service) as List<(string Name, string Url)>;
        Assert.IsNotNull(endpoints);
        Assert.IsNotEmpty(endpoints);
    }

    [TestMethod]
    [DataRow(10.0, ConsoleColor.Green)]
    [DataRow(40.0, ConsoleColor.DarkGreen)]
    [DataRow(75.0, ConsoleColor.Yellow)]
    [DataRow(125.0, ConsoleColor.DarkYellow)]
    [DataRow(175.0, ConsoleColor.Magenta)]
    [DataRow(250.0, ConsoleColor.DarkMagenta)]
    [DataRow(400.0, ConsoleColor.Red)]
    [DataRow(600.0, ConsoleColor.DarkRed)]
    public void LatencyTestServiceBase_GetLatencyColor_AllThresholds(double latency, ConsoleColor expected)
    {
        var factory = new MockHttpClientFactory(_ => new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var service = new MixedFailureLatencyService(factory, new TableRenderer());

        var method = typeof(LatencyTestServiceBase).GetMethod("GetLatencyColor", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var actual = (ConsoleColor)method.Invoke(service, [latency])!;
        Assert.AreEqual(expected, actual);
    }

    [TestMethod]
    public async Task LatencyTestServiceBase_RunTestAsync_WithPartialFailures_LogsFailuresAndAppliesSmartPenalty()
    {
        var factory = new MockHttpClientFactory(_ => new MockHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("fail", StringComparison.Ordinal))
            {
                throw new HttpRequestException("Simulated offline failure");
            }

            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }));

        var service = new MixedFailureLatencyService(factory, new TableRenderer());

        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        double score;
        try
        {
            score = await service.RunTestAsync(verbose: true);
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var output = writer.ToString();
        Assert.IsTrue(score >= 0 && score <= 100);
        StringAssert.Contains(output, "Failed - Simulated offline failure");
        StringAssert.Contains(output, "Failed Requests: 12");
        StringAssert.Contains(output, "Smart Failure Penalty");
    }
}
