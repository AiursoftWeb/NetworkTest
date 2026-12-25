using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Aiursoft.NetworkTest.Models;
using Aiursoft.NetworkTest.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aiursoft.NetworkTest.Tests;

[TestClass]
public class UdpGameReliabilityTestServiceTests
{
    private static UdpGameReliabilityTestService CreateService()
    {
        return new UdpGameReliabilityTestService(
            NullLogger<UdpGameReliabilityTestService>.Instance,
            new TableRenderer());
    }

    [TestMethod]
    public void TestName_ReturnsExpectedName()
    {
        var service = CreateService();
        Assert.AreEqual("UDP Game Reliability", service.TestName);
    }

    [TestMethod]
    public void BuildStunRequest_CreatesValid20ByteRfc5389PacketWithSequenceId()
    {
        var service = CreateService();
        var method = typeof(UdpGameReliabilityTestService).GetMethod("BuildStunRequest", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var packet = (byte[])method.Invoke(service, [123456])!;

        Assert.HasCount(20, packet);
        Assert.AreEqual(0x00, packet[0]);
        Assert.AreEqual(0x01, packet[1]);
        Assert.AreEqual(0x00, packet[2]);
        Assert.AreEqual(0x00, packet[3]);
        Assert.AreEqual(0x21, packet[4]);
        Assert.AreEqual(0x12, packet[5]);
        Assert.AreEqual(0xA4, packet[6]);
        Assert.AreEqual(0x42, packet[7]);
        Assert.AreEqual(123456, BitConverter.ToInt32(packet, 8));
    }

    [TestMethod]
    public void TruncateString_HandlesShortExactAndLongStrings()
    {
        var service = CreateService();
        var method = typeof(UdpGameReliabilityTestService).GetMethod("TruncateString", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        Assert.AreEqual("abc", method.Invoke(service, ["abc", 10]));
        Assert.AreEqual("12345", method.Invoke(service, ["12345", 5]));
        Assert.AreEqual("123..", method.Invoke(service, ["123456789", 5]));
    }

    [TestMethod]
    public async Task ResolveAllIPv4_HandlesLoopbackIpv6AndInvalidHost()
    {
        var service = CreateService();
        var method = typeof(UdpGameReliabilityTestService).GetMethod("ResolveAllIPv4", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var loopback = await (Task<List<IPEndPoint>>)method.Invoke(service, ["127.0.0.1", 3478])!;
        Assert.HasCount(1, loopback);
        Assert.AreEqual(IPAddress.Loopback, loopback[0].Address);
        Assert.AreEqual(3478, loopback[0].Port);

        var ipv6Only = await (Task<List<IPEndPoint>>)method.Invoke(service, ["::1", 3478])!;
        Assert.IsEmpty(ipv6Only);

        var invalid = await (Task<List<IPEndPoint>>)method.Invoke(service, ["nonexistent.udp.invalid.local", 3478])!;
        Assert.IsEmpty(invalid);
    }

    [TestMethod]
    public async Task ReceiveWithTimeout_ValidMismatchShortAndDisposedClient()
    {
        var service = CreateService();
        var receiveMethod = typeof(UdpGameReliabilityTestService).GetMethod("ReceiveWithTimeout", BindingFlags.NonPublic | BindingFlags.Instance);
        var buildMethod = typeof(UdpGameReliabilityTestService).GetMethod("BuildStunRequest", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(receiveMethod);
        Assert.IsNotNull(buildMethod);

        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var receiverEp = (IPEndPoint)receiver.Client.LocalEndPoint!;
        using var sender = new UdpClient();

        // 1. Matching sequence ID
        var matchingPacket = (byte[])buildMethod.Invoke(service, [77])!;
        await sender.SendAsync(matchingPacket, matchingPacket.Length, receiverEp);
        var matched = await (Task<byte[]?>)receiveMethod.Invoke(service, [receiver, 77])!;
        Assert.IsNotNull(matched);
        Assert.HasCount(20, matched);

        // 2. Mismatched sequence ID
        var mismatchedPacket = (byte[])buildMethod.Invoke(service, [88])!;
        await sender.SendAsync(mismatchedPacket, mismatchedPacket.Length, receiverEp);
        var mismatched = await (Task<byte[]?>)receiveMethod.Invoke(service, [receiver, 77])!;
        Assert.IsNull(mismatched);

        // 3. Short packet (< 20 bytes)
        byte[] shortPacket = [1, 2, 3, 4];
        await sender.SendAsync(shortPacket, shortPacket.Length, receiverEp);
        var shortResult = await (Task<byte[]?>)receiveMethod.Invoke(service, [receiver, 77])!;
        Assert.IsNull(shortResult);

        // 4. Disposed client hits catch block
        var disposedClient = new UdpClient();
        disposedClient.Dispose();
        var errorResult = await (Task<byte[]?>)receiveMethod.Invoke(service, [disposedClient, 77])!;
        Assert.IsNull(errorResult);
    }

    private static async Task EchoPacketsAsync(UdpClient echoServer, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var req = await echoServer.ReceiveAsync();
            await echoServer.SendAsync(req.Buffer, req.Buffer.Length, req.RemoteEndPoint);
        }
    }

    [TestMethod]
    public async Task MeasureLatencyAsync_LoopbackEchoAndSilentServer()
    {
        var service = CreateService();
        var method = typeof(UdpGameReliabilityTestService).GetMethod("MeasureLatencyAsync", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        // 1. Echo server replies to all 3 packets => 0% loss
        using (var echoServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            var serverEp = (IPEndPoint)echoServer.Client.LocalEndPoint!;
            var echoTask = EchoPacketsAsync(echoServer, 3);

            var (avgRtt, lossRate) = await (Task<(double, double)>)method.Invoke(service, [serverEp, 3])!;
            await echoTask;

            Assert.AreEqual(0.0, lossRate, 0.001);
            Assert.IsLessThan(500.0, avgRtt);
        }

        // 2. Silent server does not reply => 100% loss, AvgRtt = 99999
        using (var silentServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            var serverEp = (IPEndPoint)silentServer.Client.LocalEndPoint!;
            var (avgRtt, lossRate) = await (Task<(double, double)>)method.Invoke(service, [serverEp, 1])!;

            Assert.AreEqual(1.0, lossRate, 0.001);
            Assert.AreEqual(99999.0, avgRtt);
        }
    }

    [TestMethod]
    public void CalculateMetrics_PerfectConnection_Scores100WithProGrades()
    {
        var service = CreateService();
        var method = typeof(UdpGameReliabilityTestService).GetMethod("CalculateMetrics", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var result = new UdpGameTestResult
        {
            PacketResults =
            [
                new PacketResult { SequenceId = 2, Rtt = 8, IsLost = false },
                new PacketResult { SequenceId = 0, Rtt = 8, IsLost = false },
                new PacketResult { SequenceId = 1, Rtt = 8, IsLost = false }
            ]
        };

        method.Invoke(service, [result]);

        Assert.AreEqual(0.0, result.AvgJitter, 0.001);
        Assert.AreEqual(100.0, result.FinalScore, 0.001);
        Assert.AreEqual("Perfect", result.LossGrade);
        Assert.AreEqual("Pro Level", result.JitterGrade);
        StringAssert.Contains(result.ScoreFormula, "LatencyScore[100.0]");
    }

    [TestMethod]
    [DataRow(1, 10, 20, "Good", "Excellent")]     // jitter = 10 -> Excellent, 1 lost -> Good
    [DataRow(2, 10, 30, "Fair", "Good")]          // jitter = 20 -> Good, 2 lost -> Fair
    [DataRow(3, 10, 50, "Bad", "Acceptable")]     // jitter = 40 -> Acceptable, 3 lost -> Bad
    [DataRow(4, 10, 80, "Bad", "Unstable")]       // jitter = 70 -> Unstable, 4 lost -> Bad
    public void CalculateMetrics_AllLossAndJitterGradeBranches(
        int lostCount,
        long rtt1,
        long rtt2,
        string expectedLossGrade,
        string expectedJitterGrade)
    {
        var service = CreateService();
        var method = typeof(UdpGameReliabilityTestService).GetMethod("CalculateMetrics", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var packets = new List<PacketResult>
        {
            new() { SequenceId = 0, Rtt = rtt1, IsLost = false },
            new() { SequenceId = 1, Rtt = rtt2, IsLost = false }
        };
        for (var i = 0; i < lostCount; i++)
        {
            packets.Add(new PacketResult { SequenceId = 2 + i, IsLost = true });
        }

        var result = new UdpGameTestResult { PacketResults = packets };
        method.Invoke(service, [result]);

        Assert.AreEqual(expectedLossGrade, result.LossGrade);
        Assert.AreEqual(expectedJitterGrade, result.JitterGrade);
        Assert.IsGreaterThanOrEqualTo(0.0, result.FinalScore);
        StringAssert.Contains(result.ScoreFormula, "Score =");
    }

    [TestMethod]
    public void CalculateMetrics_SingleValidPacket_HasZeroJitter()
    {
        var service = CreateService();
        var method = typeof(UdpGameReliabilityTestService).GetMethod("CalculateMetrics", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var result = new UdpGameTestResult
        {
            PacketResults = [new PacketResult { SequenceId = 0, Rtt = 50, IsLost = false }]
        };

        method.Invoke(service, [result]);

        Assert.AreEqual(0.0, result.AvgJitter);
        Assert.IsGreaterThan(0.0, result.FinalScore);
        Assert.IsLessThan(100.0, result.FinalScore);
        Assert.AreEqual("Perfect", result.LossGrade);
        Assert.AreEqual("Pro Level", result.JitterGrade);
    }
}
