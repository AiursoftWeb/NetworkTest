using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Aiursoft.NetworkTest.Services;

namespace Aiursoft.NetworkTest.Tests;

[TestClass]
public class IPv6ConnectivityTestServiceTests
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

    private static async Task<string> CaptureConsoleOutputAsync(Func<Task> action)
    {
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            await action();
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        return writer.ToString();
    }

    private static IPv6ConnectivityTestService CreateService(Func<HttpRequestMessage, HttpResponseMessage> handler)
    {
        var factory = new MockHttpClientFactory(_ => new MockHttpMessageHandler(handler));
        return new IPv6ConnectivityTestService(factory, new TableRenderer());
    }

    private static List<string> InvokeGetLocalAddresses(IPv6ConnectivityTestService service, string methodName)
    {
        var method = typeof(IPv6ConnectivityTestService).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);
        return (List<string>)method.Invoke(service, null)!;
    }

    private static Task<(double score, bool success, string note)> InvokeTestHttpAsync(
        IPv6ConnectivityTestService service, string host, string clientName, bool verbose)
    {
        var method = typeof(IPv6ConnectivityTestService).GetMethod("TestHttpAsync", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);
        return (Task<(double, bool, string)>)method.Invoke(service, [host, clientName, verbose])!;
    }

    private static Task<(double score, bool success, string note)> InvokeTestPingAsync(
        IPv6ConnectivityTestService service, string host, AddressFamily family, bool verbose)
    {
        var method = typeof(IPv6ConnectivityTestService).GetMethod("TestPingAsync", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);
        return (Task<(double, bool, string)>)method.Invoke(service, [host, family, verbose])!;
    }

    private static Task<(double score, string? detectedIP, bool hasPublicIP)> InvokeTestPublicIpAsync(
        IPv6ConnectivityTestService service, string methodName, bool verbose)
    {
        var method = typeof(IPv6ConnectivityTestService).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);
        return (Task<(double, string?, bool)>)method.Invoke(service, [verbose])!;
    }

    [TestMethod]
    public void TestName_ReturnsExpectedName()
    {
        var service = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK));
        Assert.AreEqual("IPv6 Connectivity", service.TestName);
    }

    [TestMethod]
    public void GetLocalIPv4AndIPv6Addresses_DoNotContainLoopback()
    {
        var service = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK));

        var ipv4 = InvokeGetLocalAddresses(service, "GetLocalIPv4Addresses");
        var ipv6 = InvokeGetLocalAddresses(service, "GetLocalIPv6Addresses");

        Assert.IsNotNull(ipv4);
        Assert.IsNotNull(ipv6);
        Assert.IsFalse(ipv4.Contains("127.0.0.1"));
        Assert.IsFalse(ipv6.Contains("::1"));
    }

    [TestMethod]
    public async Task TestHttpAsync_SuccessFailureAndException_ReturnExpectedResults()
    {
        var okService = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var okResult = (0.0, false, string.Empty);
        var okOut = await CaptureConsoleOutputAsync(async () =>
        {
            okResult = await InvokeTestHttpAsync(okService, "example.invalid", "IPv4ConnectivityTest", verbose: true);
        });
        Assert.AreEqual(10.0, okResult.Item1);
        Assert.IsTrue(okResult.Item2);
        Assert.AreEqual("Success", okResult.Item3);
        StringAssert.Contains(okOut, "success");

        var failService = CreateService(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var failResult = (0.0, false, string.Empty);
        var failOut = await CaptureConsoleOutputAsync(async () =>
        {
            failResult = await InvokeTestHttpAsync(failService, "example.invalid", "IPv4ConnectivityTest", verbose: true);
        });
        Assert.AreEqual(0.0, failResult.Item1);
        Assert.IsFalse(failResult.Item2);
        Assert.AreEqual("ServiceUnavailable", failResult.Item3);
        StringAssert.Contains(failOut, "failed");

        var errService = CreateService(_ => throw new HttpRequestException("Simulated network error"));
        var errResult = (0.0, false, string.Empty);
        var errOut = await CaptureConsoleOutputAsync(async () =>
        {
            errResult = await InvokeTestHttpAsync(errService, "example.invalid", "IPv6ConnectivityTest", verbose: true);
        });
        Assert.AreEqual(0.0, errResult.Item1);
        Assert.IsFalse(errResult.Item2);
        Assert.AreEqual("Error", errResult.Item3);
        StringAssert.Contains(errOut, "Simulated network error");
    }

    [TestMethod]
    public async Task TestPingAsync_LoopbackAndErrorCases_ReturnExpectedResults()
    {
        var service = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK));

        // 1. Loopback IPv4 ping (local, offline-safe)
        var loopbackResult = (0.0, false, string.Empty);
        await CaptureConsoleOutputAsync(async () =>
        {
            loopbackResult = await InvokeTestPingAsync(service, "127.0.0.1", AddressFamily.InterNetwork, verbose: true);
        });
        Assert.IsTrue(loopbackResult.Item1 is 0.0 or 10.0);

        // 2. IPv4 literal queried for IPv6 => No InterNetworkV6 address found
        var missingFamilyResult = (0.0, false, string.Empty);
        var missingOut = await CaptureConsoleOutputAsync(async () =>
        {
            missingFamilyResult = await InvokeTestPingAsync(service, "127.0.0.1", AddressFamily.InterNetworkV6, verbose: true);
        });
        Assert.AreEqual(0.0, missingFamilyResult.Item1);
        Assert.IsFalse(missingFamilyResult.Item2);
        StringAssert.Contains(missingFamilyResult.Item3, "No InterNetworkV6 address found");
        StringAssert.Contains(missingOut, "No InterNetworkV6 address found");

        // 3. Invalid hostname => DNS exception caught
        var invalidHostResult = (0.0, false, string.Empty);
        var invalidOut = await CaptureConsoleOutputAsync(async () =>
        {
            invalidHostResult = await InvokeTestPingAsync(service, "nonexistent.host.invalid.local", AddressFamily.InterNetwork, verbose: true);
        });
        Assert.AreEqual(0.0, invalidHostResult.Item1);
        Assert.IsFalse(invalidHostResult.Item2);
        Assert.AreEqual("Error", invalidHostResult.Item3);
        StringAssert.Contains(invalidOut, "failed");
    }

    [TestMethod]
    public async Task TestIPv4PublicIPAsync_PlainMatch_BehindNatJsonFallback_AndAllFail()
    {
        var probeService = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var localIPv4s = InvokeGetLocalAddresses(probeService, "GetLocalIPv4Addresses");

        // Case 1: Match local IPv4 if available
        if (localIPv4s.Count > 0)
        {
            var matchedIp = localIPv4s[0];
            var matchService = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(matchedIp + "\n")
            });

            var matchResult = (0.0, (string?)null, false);
            var matchOut = await CaptureConsoleOutputAsync(async () =>
            {
                matchResult = await InvokeTestPublicIpAsync(matchService, "TestIPv4PublicIPAsync", verbose: true);
            });
            Assert.AreEqual(10.0, matchResult.Item1);
            Assert.AreEqual(matchedIp, matchResult.Item2);
            Assert.IsTrue(matchResult.Item3);
            StringAssert.Contains(matchOut, "Match found");
        }

        // Case 2: First 3 endpoints fail or return whitespace, 4th (JSON) returns non-local IP (behind NAT)
        var jsonFallbackService = CreateService(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("ipify", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"ip\":\"203.0.113.42\"}")
                };
            }

            if (url.Contains("ident.me", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("   ")
                };
            }

            throw new HttpRequestException("Simulated endpoint timeout");
        });

        var natResult = (0.0, (string?)null, false);
        var natOut = await CaptureConsoleOutputAsync(async () =>
        {
            natResult = await InvokeTestPublicIpAsync(jsonFallbackService, "TestIPv4PublicIPAsync", verbose: true);
        });
        Assert.AreEqual(0.0, natResult.Item1);
        Assert.AreEqual("203.0.113.42", natResult.Item2);
        Assert.IsFalse(natResult.Item3);
        StringAssert.Contains(natOut, "likely behind NAT");

        // Case 3: All endpoints fail
        var allFailService = CreateService(_ => throw new HttpRequestException("All down"));
        var failResult = (0.0, (string?)null, false);
        var failOut = await CaptureConsoleOutputAsync(async () =>
        {
            failResult = await InvokeTestPublicIpAsync(allFailService, "TestIPv4PublicIPAsync", verbose: true);
        });
        Assert.AreEqual(0.0, failResult.Item1);
        Assert.IsNull(failResult.Item2);
        Assert.IsFalse(failResult.Item3);
        StringAssert.Contains(failOut, "All detection endpoints failed");
        StringAssert.Contains(failOut, "All down");
    }

    [TestMethod]
    public async Task TestIPv6PublicIPAsync_PlainMatch_BehindNatJsonFallback_AndAllFail()
    {
        var probeService = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var localIPv6s = InvokeGetLocalAddresses(probeService, "GetLocalIPv6Addresses");

        // Case 1: Match local IPv6 if available
        if (localIPv6s.Count > 0)
        {
            var matchedIp = localIPv6s[0];
            var matchService = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(matchedIp + "\n")
            });

            var matchResult = (0.0, (string?)null, false);
            var matchOut = await CaptureConsoleOutputAsync(async () =>
            {
                matchResult = await InvokeTestPublicIpAsync(matchService, "TestIPv6PublicIPAsync", verbose: true);
            });
            Assert.AreEqual(10.0, matchResult.Item1);
            Assert.AreEqual(matchedIp, matchResult.Item2);
            Assert.IsTrue(matchResult.Item3);
            StringAssert.Contains(matchOut, "Match found");
        }

        // Case 2: First 2 fail/whitespace, 3rd (JSON) returns non-local IPv6
        var jsonFallbackService = CreateService(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("ipify", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"ip\":\"2001:db8::42\"}")
                };
            }

            if (url.Contains("ident.me", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("")
                };
            }

            throw new HttpRequestException("Simulated IPv6 error");
        });

        var natResult = (0.0, (string?)null, false);
        var natOut = await CaptureConsoleOutputAsync(async () =>
        {
            natResult = await InvokeTestPublicIpAsync(jsonFallbackService, "TestIPv6PublicIPAsync", verbose: true);
        });
        Assert.AreEqual(0.0, natResult.Item1);
        Assert.AreEqual("2001:db8::42", natResult.Item2);
        Assert.IsFalse(natResult.Item3);
        StringAssert.Contains(natOut, "likely behind NAT");

        // Case 3: All endpoints fail
        var allFailService = CreateService(_ => throw new HttpRequestException("IPv6 down"));
        var failResult = (0.0, (string?)null, false);
        var failOut = await CaptureConsoleOutputAsync(async () =>
        {
            failResult = await InvokeTestPublicIpAsync(allFailService, "TestIPv6PublicIPAsync", verbose: true);
        });
        Assert.AreEqual(0.0, failResult.Item1);
        Assert.IsNull(failResult.Item2);
        Assert.IsFalse(failResult.Item3);
        StringAssert.Contains(failOut, "All detection endpoints failed");
        StringAssert.Contains(failOut, "IPv6 down");
    }

    [TestMethod]
    public async Task RunTestAsync_WithMockedHttp_CompletesAndRendersTable()
    {
        var probeService = CreateService(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var localIPv4s = InvokeGetLocalAddresses(probeService, "GetLocalIPv4Addresses");
        var localIPv6s = InvokeGetLocalAddresses(probeService, "GetLocalIPv6Addresses");

        var service = CreateService(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("ipv4", StringComparison.Ordinal) || url.Contains("v4.", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(localIPv4s.FirstOrDefault() ?? "203.0.113.10")
                };
            }

            if (url.Contains("ipv6", StringComparison.Ordinal) || url.Contains("v6.", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(localIPv6s.FirstOrDefault() ?? "2001:db8::10")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        double score = -1;
        var output = await CaptureConsoleOutputAsync(async () =>
        {
            score = await service.RunTestAsync(verbose: false);
        });

        Assert.IsTrue(score >= 0 && score <= 100, $"Score should be in [0, 100], was {score}");
        StringAssert.Contains(output, "IPv6 Connectivity Test");
        StringAssert.Contains(output, "IPv4 HTTP Baidu");
        StringAssert.Contains(output, "IPv6 HTTP Google");
        StringAssert.Contains(output, "IPv4 Public IP");
        StringAssert.Contains(output, "IPv6 Public IP");
    }
}
