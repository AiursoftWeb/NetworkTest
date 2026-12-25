using System.Reflection;
using Aiursoft.NetworkTest.Models;
using Aiursoft.NetworkTest.Services;

namespace Aiursoft.NetworkTest.Tests;

[TestClass]
public class TableRendererExtendedTests
{
    private static string CaptureConsoleOutput(Action action)
    {
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        return writer.ToString();
    }

    [TestMethod]
    [DataRow(175.0, ConsoleColor.Magenta)]
    [DataRow(250.0, ConsoleColor.DarkMagenta)]
    [DataRow(400.0, ConsoleColor.Red)]
    public void GetLatencyColor_AllRemainingRanges_ReturnsExpectedColor(double latency, ConsoleColor expected)
    {
        var renderer = new TableRenderer();
        var method = typeof(TableRenderer).GetMethod("GetLatencyColor", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var color = (ConsoleColor)method.Invoke(renderer, [latency])!;
        Assert.AreEqual(expected, color);
    }

    [TestMethod]
    [DataRow(15.0, ConsoleColor.Yellow)]
    [DataRow(35.0, ConsoleColor.DarkYellow)]
    [DataRow(60.0, ConsoleColor.Magenta)]
    [DataRow(85.0, ConsoleColor.Red)]
    public void GetPercentageColor_AllRemainingRanges_ReturnsExpectedColor(double percentage, ConsoleColor expected)
    {
        var renderer = new TableRenderer();
        var method = typeof(TableRenderer).GetMethod("GetPercentageColor", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var color = (ConsoleColor)method.Invoke(renderer, [percentage])!;
        Assert.AreEqual(expected, color);
    }

    [TestMethod]
    [DataRow(65.0, ConsoleColor.DarkYellow)]
    [DataRow(55.0, ConsoleColor.Magenta)]
    [DataRow(45.0, ConsoleColor.DarkMagenta)]
    [DataRow(35.0, ConsoleColor.Red)]
    [DataRow(25.0, ConsoleColor.DarkRed)]
    [DataRow(15.0, ConsoleColor.Gray)]
    public void GetScoreColor_AllRemainingRanges_ReturnsExpectedColor(double score, ConsoleColor expected)
    {
        var renderer = new TableRenderer();
        var method = typeof(TableRenderer).GetMethod("GetScoreColor", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(method);

        var color = (ConsoleColor)method.Invoke(renderer, [score])!;
        Assert.AreEqual(expected, color);
    }

    [TestMethod]
    public void RenderConnectivityTestsTable_CoversSingleAndMultiEndpointSuccessAndFailure()
    {
        var renderer = new TableRenderer();
        var results = new List<ConnectivityTestResult>
        {
            new()
            {
                TestName = "Single Success",
                SuccessfulEndpoints = 1,
                TotalEndpoints = 1,
                Score = 10,
                Notes = "OK"
            },
            new()
            {
                TestName = "Single Failure",
                SuccessfulEndpoints = 0,
                TotalEndpoints = 1,
                Score = 0,
                Notes = "Failed"
            },
            new()
            {
                TestName = "Multi Failure",
                SuccessfulEndpoints = 1,
                TotalEndpoints = 4,
                Score = 0,
                Notes = "Insufficient"
            }
        };

        var output = CaptureConsoleOutput(() => renderer.RenderConnectivityTestsTable(results));

        StringAssert.Contains(output, "Single Success");
        StringAssert.Contains(output, "Single Failure");
        StringAssert.Contains(output, "Multi Failure");
    }

    [TestMethod]
    [DataRow(NATType.OpenInternet, false, false, 100.0, 0.0)]
    [DataRow(NATType.RestrictedCone, true, false, 70.0, 0.0)]
    [DataRow(NATType.PortRestrictedCone, true, true, 40.0, 35.0)]
    [DataRow(NATType.PortRestrictedCone, true, false, 40.0, 0.0)]
    [DataRow(NATType.UDPBlocked, false, false, 0.0, 0.0)]
    [DataRow(NATType.Unknown, false, false, 0.0, 0.0)]
    public void RenderNATTestResults_AllNATTypes_RenderCleanly(
        NATType natType,
        bool behindNat,
        bool upnpAvailable,
        double baseScore,
        double upnpBonus)
    {
        var renderer = new TableRenderer();
        var result = new NATTestResult
        {
            NATType = natType,
            LocalIP = behindNat ? "10.0.0.2" : null,
            MappedPublicIP = behindNat ? "198.51.100.2" : null,
            MappedPublicPort = behindNat ? 54321 : null,
            BehindNAT = behindNat,
            UPnPAvailable = upnpAvailable,
            UPnPTestedPort = upnpAvailable ? 12345 : null,
            BaseScore = baseScore,
            UPnPBonus = upnpBonus
        };

        var output = CaptureConsoleOutput(() => renderer.RenderNATTestResults(result));

        StringAssert.Contains(output, result.NATTypeDescription);
        StringAssert.Contains(output, result.P2PCapability);
        StringAssert.Contains(output, behindNat ? "Yes" : "No");
    }

    [TestMethod]
    public void RenderTable_WithEmptyHeadersOrRows_OutputsNothing()
    {
        var renderer = new TableRenderer();

        var emptyHeadersOutput = CaptureConsoleOutput(() =>
            renderer.RenderTable([], [["a", "b"]]));
        Assert.AreEqual(string.Empty, emptyHeadersOutput);

        var emptyRowsOutput = CaptureConsoleOutput(() =>
            renderer.RenderTable(["Col1", "Col2"], []));
        Assert.AreEqual(string.Empty, emptyRowsOutput);
    }

    [TestMethod]
    public void RenderTable_WithHeadersAndRows_FormatsColumnsToMaxWidth()
    {
        var renderer = new TableRenderer();
        var headers = new[] { "Key", "Value" };
        var rows = new List<string[]>
        {
            new[] { "A", "A much longer cell value" },
            new[] { "LongerKeyName", "B" }
        };

        var output = CaptureConsoleOutput(() => renderer.RenderTable(headers, rows));

        StringAssert.Contains(output, "Key");
        StringAssert.Contains(output, "Value");
        StringAssert.Contains(output, "---");
    }

    [TestMethod]
    [DataRow(0, 2.0, 95.0, "Perfect", "Pro Level", "competitive gaming")]
    [DataRow(1, 10.0, 85.0, "Good", "Excellent", "excellent")]
    [DataRow(2, 20.0, 75.0, "Fair", "Good", "casual gaming")]
    [DataRow(3, 40.0, 65.0, "Bad", "Acceptable", "acceptable")]
    [DataRow(5, 60.0, 30.0, "Bad", "Unstable", "not suitable")]
    public void RenderGameReliabilityResult_AllGradeAndScoreBranches_RenderExpectedSummary(
        int lostCount,
        double avgJitter,
        double finalScore,
        string lossGrade,
        string jitterGrade,
        string expectedSummaryFragment)
    {
        var renderer = new TableRenderer();
        var packets = new List<PacketResult>();
        for (var i = 0; i < 10; i++)
        {
            packets.Add(new PacketResult
            {
                SequenceId = i,
                IsLost = i < lostCount,
                Rtt = i < lostCount ? 0 : 20 + i
            });
        }

        var result = new UdpGameTestResult
        {
            TargetHost = "127.0.0.1",
            TargetPort = 3478,
            PacketResults = packets,
            AvgJitter = avgJitter,
            FinalScore = finalScore,
            ScoreFormula = "Score = test",
            LossGrade = lossGrade,
            JitterGrade = jitterGrade
        };

        var output = CaptureConsoleOutput(() =>
            renderer.RenderGameReliabilityResult(result, lossGrade, jitterGrade));

        StringAssert.Contains(output, "Packet Sent");
        StringAssert.Contains(output, "Packet Lost");
        StringAssert.Contains(output, lossGrade);
        StringAssert.Contains(output, jitterGrade);
        StringAssert.Contains(output, "Score = test");
        StringAssert.Contains(output, expectedSummaryFragment);
    }

    [TestMethod]
    public void RenderGameReliabilityResult_WithVerySmallNonZeroLossRate_RendersYellowLossRateBranch()
    {
        var renderer = new TableRenderer();
        var packets = new List<PacketResult>();
        // 1 lost out of 20000 packets => LossRate = 0.005 (< 0.01 and > 0)
        for (var i = 0; i < 20000; i++)
        {
            packets.Add(new PacketResult
            {
                SequenceId = i,
                IsLost = i == 0,
                Rtt = i == 0 ? 0 : 15
            });
        }

        var result = new UdpGameTestResult
        {
            PacketResults = packets,
            AvgJitter = 1.0,
            FinalScore = 92.0,
            ScoreFormula = "Score = tiny loss",
            LossGrade = "Good",
            JitterGrade = "Pro Level"
        };

        var output = CaptureConsoleOutput(() =>
            renderer.RenderGameReliabilityResult(result, result.LossGrade, result.JitterGrade));

        StringAssert.Contains(output, "Loss Rate");
        StringAssert.Contains(output, "competitive gaming");
    }
}
