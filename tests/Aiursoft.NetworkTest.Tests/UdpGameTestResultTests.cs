using Aiursoft.NetworkTest.Models;

namespace Aiursoft.NetworkTest.Tests;

[TestClass]
public class UdpGameTestResultTests
{
    [TestMethod]
    public void Defaults_AreInitializedCorrectly()
    {
        var result = new UdpGameTestResult();

        Assert.AreEqual(string.Empty, result.TargetHost);
        Assert.AreEqual(0, result.TargetPort);
        Assert.IsNotNull(result.PacketResults);
        Assert.IsEmpty(result.PacketResults);
        Assert.AreEqual(0, result.SentCount);
        Assert.AreEqual(0, result.LostCount);
        Assert.AreEqual(0.0, result.LossRate);
        Assert.AreEqual(0.0, result.AvgJitter);
        Assert.AreEqual(0.0, result.FinalScore);
        Assert.AreEqual(string.Empty, result.ScoreFormula);
        Assert.AreEqual(string.Empty, result.LossGrade);
        Assert.AreEqual(string.Empty, result.JitterGrade);
        Assert.AreEqual(0.0, result.AvgLatency);
        Assert.AreEqual(0.0, result.MaxLatency);
        Assert.AreEqual(0.0, result.MinLatency);
    }

    [TestMethod]
    public void PacketResult_PropertiesRoundTrip()
    {
        var packet = new PacketResult
        {
            SequenceId = 42,
            SendTimestamp = 1000,
            RecvTimestamp = 1025,
            IsLost = false,
            Rtt = 25
        };

        Assert.AreEqual(42, packet.SequenceId);
        Assert.AreEqual(1000, packet.SendTimestamp);
        Assert.AreEqual(1025, packet.RecvTimestamp);
        Assert.IsFalse(packet.IsLost);
        Assert.AreEqual(25, packet.Rtt);
    }

    [TestMethod]
    public void Metrics_WithMixedValidAndLostPackets_CalculateCorrectly()
    {
        var result = new UdpGameTestResult
        {
            TargetHost = "127.0.0.1",
            TargetPort = 3478,
            AvgJitter = 3.5,
            FinalScore = 88.5,
            ScoreFormula = "Score = ...",
            LossGrade = "Good",
            JitterGrade = "Pro Level",
            PacketResults =
            [
                new PacketResult { SequenceId = 0, Rtt = 10, IsLost = false },
                new PacketResult { SequenceId = 1, Rtt = 30, IsLost = false },
                new PacketResult { SequenceId = 2, Rtt = 0, IsLost = true },
                new PacketResult { SequenceId = 3, Rtt = 50, IsLost = false }
            ]
        };

        Assert.AreEqual("127.0.0.1", result.TargetHost);
        Assert.AreEqual(3478, result.TargetPort);
        Assert.AreEqual(4, result.SentCount);
        Assert.AreEqual(1, result.LostCount);
        Assert.AreEqual(25.0, result.LossRate, 0.001);
        Assert.AreEqual(30.0, result.AvgLatency, 0.001);
        Assert.AreEqual(50.0, result.MaxLatency, 0.001);
        Assert.AreEqual(10.0, result.MinLatency, 0.001);
        Assert.AreEqual(3.5, result.AvgJitter);
        Assert.AreEqual(88.5, result.FinalScore);
        Assert.AreEqual("Score = ...", result.ScoreFormula);
        Assert.AreEqual("Good", result.LossGrade);
        Assert.AreEqual("Pro Level", result.JitterGrade);
    }

    [TestMethod]
    public void Metrics_WhenAllPacketsLost_LatenciesAreZeroAndLossRateIs100()
    {
        var result = new UdpGameTestResult
        {
            PacketResults =
            [
                new PacketResult { SequenceId = 0, IsLost = true },
                new PacketResult { SequenceId = 1, IsLost = true }
            ]
        };

        Assert.AreEqual(2, result.SentCount);
        Assert.AreEqual(2, result.LostCount);
        Assert.AreEqual(100.0, result.LossRate, 0.001);
        Assert.AreEqual(0.0, result.AvgLatency);
        Assert.AreEqual(0.0, result.MaxLatency);
        Assert.AreEqual(0.0, result.MinLatency);
    }
}
