using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Aiursoft.NetworkTest.Services;

namespace Aiursoft.NetworkTest.Tests;

[TestClass]
public class NATTraversalTestServiceTests
{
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

    private static Task<(bool success, string? mappedIP, int? mappedPort)> InvokeTestStunAsync(
        NATTraversalTestService service,
        UdpClient client,
        string stunServer,
        int stunPort,
        bool verbose)
    {
        var method = typeof(NATTraversalTestService).GetMethod(
            "TestSTUNConnectivityWithClient",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);
        return (Task<(bool, string?, int?)>)method.Invoke(service, [client, stunServer, stunPort, verbose])!;
    }

    private static byte[] BuildXorMappedStunResponse(byte[] transactionId, IPAddress mappedIp, int mappedPort, bool includeLeadingPaddedAttribute)
    {
        var attributes = new List<byte>();

        if (includeLeadingPaddedAttribute)
        {
            // Unknown attribute 0x8022 (SOFTWARE) with length 5 (requires 3 bytes of 4-byte alignment padding)
            attributes.Add(0x80);
            attributes.Add(0x22);
            attributes.Add(0x00);
            attributes.Add(0x05);
            attributes.AddRange([(byte)'t', (byte)'e', (byte)'s', (byte)'t', (byte)'!', 0x00, 0x00, 0x00]);
        }

        // XOR-MAPPED-ADDRESS (0x0020), length 8, family IPv4 (0x01)
        var xorPort = mappedPort ^ 0x2112;
        var ipBytes = mappedIp.GetAddressBytes();
        byte[] magicCookie = [0x21, 0x12, 0xA4, 0x42];

        attributes.Add(0x00);
        attributes.Add(0x20);
        attributes.Add(0x00);
        attributes.Add(0x08);
        attributes.Add(0x00); // Reserved
        attributes.Add(0x01); // IPv4
        attributes.Add((byte)((xorPort >> 8) & 0xFF));
        attributes.Add((byte)(xorPort & 0xFF));
        for (var i = 0; i < 4; i++)
        {
            attributes.Add((byte)(ipBytes[i] ^ magicCookie[i]));
        }

        var response = new byte[20 + attributes.Count];
        response[0] = 0x01;
        response[1] = 0x01; // Binding Success Response
        response[2] = (byte)((attributes.Count >> 8) & 0xFF);
        response[3] = (byte)(attributes.Count & 0xFF);
        response[4] = 0x21;
        response[5] = 0x12;
        response[6] = 0xA4;
        response[7] = 0x42;
        Array.Copy(transactionId, 0, response, 8, 12);
        attributes.CopyTo(response, 20);
        return response;
    }

    [TestMethod]
    public void TestName_AndLocalAddressHelpers_WorkOffline()
    {
        var service = new NATTraversalTestService(new TableRenderer());
        Assert.AreEqual("NAT Traversal & P2P", service.TestName);

        var getLocalMethod = typeof(NATTraversalTestService).GetMethod("GetLocalIPAddress", BindingFlags.NonPublic | BindingFlags.Instance);
        var getAllMethod = typeof(NATTraversalTestService).GetMethod("GetAllLocalIPAddresses", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(getLocalMethod);
        Assert.IsNotNull(getAllMethod);

        var localIp = getLocalMethod.Invoke(service, null) as string;
        var allIps = (List<string>)getAllMethod.Invoke(service, null)!;

        Assert.IsNotNull(allIps);
        Assert.IsFalse(allIps.Contains("127.0.0.1"));
        if (localIp != null)
        {
            Assert.AreNotEqual("127.0.0.1", localIp);
        }
    }

    private static async Task ServeOnceAsync(UdpClient server, Func<UdpReceiveResult, byte[]> replyFactory)
    {
        var received = await server.ReceiveAsync();
        var reply = replyFactory(received);
        await server.SendAsync(reply, reply.Length, received.RemoteEndPoint);
    }

    [TestMethod]
    public async Task TestSTUNConnectivityWithClient_ValidXorMappedResponse_ParsesIpAndPort()
    {
        var service = new NATTraversalTestService(new TableRenderer());
        using var mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serverPort = ((IPEndPoint)mockServer.Client.LocalEndPoint!).Port;

        var serverTask = ServeOnceAsync(mockServer, received =>
        {
            var txId = received.Buffer[8..20];
            return BuildXorMappedStunResponse(txId, IPAddress.Parse("203.0.113.77"), 45678, includeLeadingPaddedAttribute: true);
        });

        using var client = new UdpClient();
        var result = await InvokeTestStunAsync(service, client, "127.0.0.1", serverPort, verbose: true);
        await serverTask;

        Assert.IsTrue(result.success);
        Assert.AreEqual("203.0.113.77", result.mappedIP);
        Assert.AreEqual(45678, result.mappedPort);
    }

    [TestMethod]
    public async Task TestSTUNConnectivityWithClient_ShortResponse_ReturnsFalse()
    {
        var service = new NATTraversalTestService(new TableRenderer());
        using var mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serverPort = ((IPEndPoint)mockServer.Client.LocalEndPoint!).Port;

        var serverTask = ServeOnceAsync(mockServer, _ => [0x01, 0x01, 0x00, 0x00]);

        using var client = new UdpClient();
        var result = await InvokeTestStunAsync(service, client, "127.0.0.1", serverPort, verbose: false);
        await serverTask;

        Assert.IsFalse(result.success);
        Assert.IsNull(result.mappedIP);
        Assert.IsNull(result.mappedPort);
    }

    [TestMethod]
    public async Task TestSTUNConnectivityWithClient_WrongMessageType_ReturnsFalse()
    {
        var service = new NATTraversalTestService(new TableRenderer());
        using var mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serverPort = ((IPEndPoint)mockServer.Client.LocalEndPoint!).Port;

        var serverTask = ServeOnceAsync(mockServer, _ =>
        {
            var errorReply = new byte[20];
            errorReply[0] = 0x01;
            errorReply[1] = 0x11; // Binding Error Response
            return errorReply;
        });

        using var client = new UdpClient();
        var result = await InvokeTestStunAsync(service, client, "127.0.0.1", serverPort, verbose: false);
        await serverTask;

        Assert.IsFalse(result.success);
    }

    [TestMethod]
    public async Task TestSTUNConnectivityWithClient_NoXorMappedAttributeOrTruncated_ReturnsFalse()
    {
        var service = new NATTraversalTestService(new TableRenderer());
        using var mockServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serverPort = ((IPEndPoint)mockServer.Client.LocalEndPoint!).Port;

        var serverTask = ServeOnceAsync(mockServer, _ =>
        {
            // Header claims 10 bytes of attributes, but buffer ends after 2 bytes => hits offset + 4 > response.Length break
            var reply = new byte[22];
            reply[0] = 0x01;
            reply[1] = 0x01;
            reply[2] = 0x00;
            reply[3] = 0x0A;
            return reply;
        });

        using var client = new UdpClient();
        var result = await InvokeTestStunAsync(service, client, "127.0.0.1", serverPort, verbose: false);
        await serverTask;

        Assert.IsFalse(result.success);
    }

    [TestMethod]
    public async Task TestSTUNConnectivityWithClient_NoIpv4AddressAndExceptionPaths_ReturnFalse()
    {
        var service = new NATTraversalTestService(new TableRenderer());

        // IPv6-only literal has no InterNetwork address
        using (var client = new UdpClient())
        {
            var ipv6Result = (true, (string?)"x", (int?)1);
            var output = await CaptureConsoleOutputAsync(async () =>
            {
                ipv6Result = await InvokeTestStunAsync(service, client, "::1", 19302, verbose: true);
            });
            Assert.IsFalse(ipv6Result.Item1);
            StringAssert.Contains(output, "Could not resolve STUN server");
        }

        // Invalid hostname throws SocketException => hits catch block
        using (var client = new UdpClient())
        {
            var errResult = (true, (string?)"x", (int?)1);
            var output = await CaptureConsoleOutputAsync(async () =>
            {
                errResult = await InvokeTestStunAsync(service, client, "nonexistent.stun.invalid.local", 19302, verbose: true);
            });
            Assert.IsFalse(errResult.Item1);
            StringAssert.Contains(output, "STUN test error");
        }
    }

    [TestMethod]
    public async Task TestSTUNConnectivityWithClient_WhenServerDoesNotReply_TimesOutGracefully()
    {
        var service = new NATTraversalTestService(new TableRenderer());
        using var silentServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serverPort = ((IPEndPoint)silentServer.Client.LocalEndPoint!).Port;

        using var client = new UdpClient();
        var result = await InvokeTestStunAsync(service, client, "127.0.0.1", serverPort, verbose: false);

        Assert.IsFalse(result.success);
        Assert.IsNull(result.mappedIP);
        Assert.IsNull(result.mappedPort);
    }

    [TestMethod]
    public async Task TestUPnPCapability_HandlesMissingUpnpDeviceGracefully()
    {
        var service = new NATTraversalTestService(new TableRenderer());
        var method = typeof(NATTraversalTestService).GetMethod(
            "TestUPnPCapability",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var result = (false, (int?)null);
        await CaptureConsoleOutputAsync(async () =>
        {
            result = await (Task<(bool, int?)>)method.Invoke(service, [true])!;
        });

        if (result.Item1)
        {
            Assert.IsNotNull(result.Item2);
        }
        else
        {
            Assert.IsNull(result.Item2);
        }
    }
}
