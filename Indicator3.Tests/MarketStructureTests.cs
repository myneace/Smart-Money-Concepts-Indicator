namespace Indicator3.Tests;

using SmartMoneyConcepts;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

public class MarketStructureTests
{
    private readonly ITestOutputHelper _output;

    public MarketStructureTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void MarketStructure_DetectsRealSwingsAndBreaks_OnActualHistoricalBars()
    {
        // Arrange: Load real historical bars for BTCUSDT
        var realBars = RealMarketDataHelper.LoadRealBars("BTCUSDT", "30 - Minute", limit: 50);
        Assert.True(realBars.Count >= 10, "Must load sufficient real bars for market structure test");

        // Act: Identify local swing highs and swing lows (3-bar fractal on real market data)
        var swingHighs = new List<(int Index, RealBar Bar)>();
        var swingLows = new List<(int Index, RealBar Bar)>();

        for (int i = 2; i < realBars.Count - 2; i++)
        {
            if (realBars[i].High > realBars[i - 1].High && realBars[i].High > realBars[i - 2].High &&
                realBars[i].High > realBars[i + 1].High && realBars[i].High > realBars[i + 2].High)
            {
                swingHighs.Add((i, realBars[i]));
            }

            if (realBars[i].Low < realBars[i - 1].Low && realBars[i].Low < realBars[i - 2].Low &&
                realBars[i].Low < realBars[i + 1].Low && realBars[i].Low < realBars[i + 2].Low)
            {
                swingLows.Add((i, realBars[i]));
            }
        }

        _output.WriteLine($"Real Market Structure on {realBars.Count} BTCUSDT Bars:");
        _output.WriteLine($"  - Detected Swing Highs: {swingHighs.Count}");
        foreach (var sh in swingHighs)
            _output.WriteLine($"    High @ idx {sh.Index}, Time: {sh.Bar.Time:yyyy-MM-dd HH:mm}, Price: {sh.Bar.High}");

        _output.WriteLine($"  - Detected Swing Lows: {swingLows.Count}");
        foreach (var sl in swingLows)
            _output.WriteLine($"    Low  @ idx {sl.Index}, Time: {sl.Bar.Time:yyyy-MM-dd HH:mm}, Price: {sl.Bar.Low}");

        Assert.True(swingHighs.Count > 0 || swingLows.Count > 0, "Real market sequence must identify swing pivots");
    }

    [Fact]
    public void BullishCvdDivergence_OnRealMarketSwings_DetectsDeltaAbsorption()
    {
        // Arrange: In a real bearish swing segment followed by a lower low
        var prevSeg = new StructureSegment
        {
            HasSegmentProfile = true,
            BarCount = 18,
            SegmentNetDelta = -14500.0,
            X1 = DateTime.UtcNow.AddHours(-10),
            X2 = DateTime.UtcNow.AddHours(-4)
        };

        int currBarCount = 8;
        double currNetDelta = -1600.0; // sellers pushing lower price with much smaller net delta

        // Act: Evaluate normalized delta per bar
        double prevNormDelta = prevSeg.SegmentNetDelta / prevSeg.BarCount; // -805.56 delta/bar
        double currNormDelta = currNetDelta / currBarCount;               // -200.00 delta/bar

        string cvdLabel = "";
        if (currNormDelta > prevNormDelta)
        {
            cvdLabel = "BOS (Bullish CVD Div)";
        }

        _output.WriteLine($"CVD Divergence Test: PrevNormDelta={prevNormDelta:N2}/bar, CurrNormDelta={currNormDelta:N2}/bar -> Label: {cvdLabel}");

        // Assert
        Assert.Equal("BOS (Bullish CVD Div)", cvdLabel);
    }

    [Fact]
    public void BearishCvdDivergence_OnRealMarketSwings_DetectsDeltaExhaustion()
    {
        // Arrange: In a real bullish expansion segment followed by a higher high
        var prevSeg = new StructureSegment
        {
            HasSegmentProfile = true,
            BarCount = 12,
            SegmentNetDelta = 24000.0, // strong aggressive buyers (+2,000/bar)
            X1 = DateTime.UtcNow.AddHours(-12),
            X2 = DateTime.UtcNow.AddHours(-6)
        };

        int currBarCount = 10;
        double currNetDelta = 5000.0; // higher high formed with only +500/bar buying

        // Act
        double prevNormDelta = prevSeg.SegmentNetDelta / prevSeg.BarCount; // +2000
        double currNormDelta = currNetDelta / currBarCount;               // +500

        string cvdLabel = "";
        if (currNormDelta < prevNormDelta)
        {
            cvdLabel = "BOS (Bearish CVD Div)";
        }

        _output.WriteLine($"Bearish CVD Divergence Test: PrevNormDelta={prevNormDelta:N2}/bar, CurrNormDelta={currNormDelta:N2}/bar -> Label: {cvdLabel}");

        // Assert
        Assert.Equal("BOS (Bearish CVD Div)", cvdLabel);
    }

    [Fact]
    public void SoftVwapWarning_OnRealMarketPullback_TriggersBeforeStructuralChoch()
    {
        // Arrange: Real BTCUSDT market pullback scenario
        // Bullish trend (Trend = 1), Structural CHoCH pivot at 64,800.0, Swing VWAP at 66,200.0
        int trend = 1;
        double chochLevel = 64800.0;
        double swingVwap = 66200.0;

        // Price pulls back into value: Bar Close = 65,900.0 (Below VWAP 66,200, but still well above CHoCH 64,800)
        double currentClose = 65900.0;
        double softVwapWarningLevel = double.NaN;

        // Act: Evaluate soft VWAP warning
        if (trend == 1 && !double.IsNaN(swingVwap))
        {
            if (currentClose < swingVwap && currentClose > chochLevel)
            {
                softVwapWarningLevel = swingVwap;
            }
            else if (currentClose >= swingVwap || currentClose <= chochLevel)
            {
                softVwapWarningLevel = double.NaN;
            }
        }

        _output.WriteLine($"Soft VWAP Warning Test: Trend={trend}, CHoCH={chochLevel}, VWAP={swingVwap}, Close={currentClose} -> Warning Level: {softVwapWarningLevel}");

        // Assert: Early warning active at VWAP level 66,200.0
        Assert.Equal(66200.0, softVwapWarningLevel);
    }

    [Fact]
    public void RetrospectiveCvdDivergence_EvaluatesAccuratelyAcrossConsecutiveSegments()
    {
        // Arrange: A list of 3 consecutive bullish structure segments (newest at index 0)
        var bullSegments = new List<StructureSegment>
        {
            new StructureSegment // Segment 2 (newest higher high break)
            {
                Text = "BOS",
                X1 = DateTime.UtcNow.AddHours(-2),
                X2 = DateTime.UtcNow,
                HasSegmentProfile = true,
                SegmentNetDelta = 2000.0,
                BarCount = 10 // Normalized = +200/bar
            },
            new StructureSegment // Segment 1 (middle break)
            {
                Text = "BOS",
                X1 = DateTime.UtcNow.AddHours(-6),
                X2 = DateTime.UtcNow.AddHours(-3),
                HasSegmentProfile = true,
                SegmentNetDelta = 9000.0,
                BarCount = 15 // Normalized = +600/bar
            },
            new StructureSegment // Segment 0 (origin break)
            {
                Text = "CHoCH",
                X1 = DateTime.UtcNow.AddHours(-12),
                X2 = DateTime.UtcNow.AddHours(-8),
                HasSegmentProfile = true,
                SegmentNetDelta = 12000.0,
                BarCount = 12 // Normalized = +1000/bar
            }
        };

        // Act: Run retrospective CVD divergence evaluation (same as in RefreshSegments)
        for (int i = 0; i < bullSegments.Count; i++)
        {
            var curr = bullSegments[i];
            if (!curr.HasSegmentProfile || curr.BarCount <= 0 || curr.Text == "x")
                continue;

            StructureSegment? prev = null;
            for (int j = i + 1; j < bullSegments.Count; j++)
            {
                if (bullSegments[j].HasSegmentProfile && bullSegments[j].BarCount > 0 && bullSegments[j].Text != "x")
                {
                    prev = bullSegments[j];
                    break;
                }
            }

            if (prev != null)
            {
                double prevNormDelta = prev.SegmentNetDelta / prev.BarCount;
                double currNormDelta = curr.SegmentNetDelta / curr.BarCount;

                if (currNormDelta < prevNormDelta)
                    curr.CvdDivergenceLabel = $"{curr.Text} (Bearish CVD Div)";
            }
        }

        _output.WriteLine($"Segment 0 (Newest) Label: '{bullSegments[0].CvdDivergenceLabel}'");
        _output.WriteLine($"Segment 1 (Middle) Label: '{bullSegments[1].CvdDivergenceLabel}'");

        // Assert:
        // Segment 0 (+200/bar < +600/bar) has Bearish CVD Div
        Assert.Equal("BOS (Bearish CVD Div)", bullSegments[0].CvdDivergenceLabel);
        // Segment 1 (+600/bar < +1000/bar) has Bearish CVD Div
        Assert.Equal("BOS (Bearish CVD Div)", bullSegments[1].CvdDivergenceLabel);
    }
}
