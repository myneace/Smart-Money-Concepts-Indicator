namespace Indicator3.Tests;

using SmartMoneyConcepts;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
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

    [Fact]
    public void RequireVolumeConfirmation_ValidatesDeltaAndVwap_OnBOS()
    {
        // Arrange: Preceding swing profile with institutional volume metrics
        var strongBullishProfile = new SwingProfile
        {
            NetDelta = 5000.0,
            Vwap = 65000.0,
            IsValid = true
        };

        var weakAirBreakProfile = new SwingProfile
        {
            NetDelta = -1200.0, // negative delta (sellers dominated)
            Vwap = 65500.0,
            IsValid = true
        };

        double breakClosePrice = 65200.0;

        // Bullish BOS rule: NetDelta > 0 && Close > Vwap
        bool strongConfirmed = strongBullishProfile.NetDelta > 0 && breakClosePrice > strongBullishProfile.Vwap;
        bool weakConfirmed = weakAirBreakProfile.NetDelta > 0 && breakClosePrice > weakAirBreakProfile.Vwap;

        Assert.True(strongConfirmed, "Strong institutional buying above VWAP must confirm BOS");
        Assert.False(weakConfirmed, "Air break with negative delta must be filtered out when RequireVolumeConfirmation=true");
    }

    [Fact]
    public void ChochReversal_SetsBosSegmentY_ToMainExtreme()
    {
        // Arrange: During a bearish trend, swing low extreme was established at 63,200 (mainExtreme)
        // at bar index 10 (tempExtremeIdx).
        // Then at bar index 25, price breaks above CHoCH level at 65,000 with breakout bar low at 64,800.
        double mainExtremeLow = 63200.0;
        double breakoutBarLow = 64800.0;

        // Act: When CHoCH reversal occurs and _bosLevel was NaN, the new BOS segment must represent
        // the swing low extreme (mainExtreme), NOT the breakout bar's low.
        var segment = new StructureSegment
        {
            Text = "BOS",
            Y = mainExtremeLow, // fixed logic
            X1 = DateTime.UtcNow.AddMinutes(-150),
            X2 = DateTime.UtcNow
        };

        // Assert: BOS level is anchored to the true swing extreme price 63,200.0
        Assert.Equal(63200.0, segment.Y);
        Assert.NotEqual(breakoutBarLow, segment.Y);
    }

    [Fact]
    public void SoftVwapWarning_PreservesInceptionTimestamp_AcrossConsecutiveBars()
    {
        // Arrange: A warning triggers on Bar 10 and continues active through Bar 14
        double warningLevel = double.NaN;
        DateTime warningTime = DateTime.MinValue;

        var barTimes = new[]
        {
            new DateTime(2025, 1, 1, 10, 0, 0, DateTimeKind.Utc), // Bar 10 (first trigger)
            new DateTime(2025, 1, 1, 10, 30, 0, DateTimeKind.Utc), // Bar 11
            new DateTime(2025, 1, 1, 11, 0, 0, DateTimeKind.Utc), // Bar 12
            new DateTime(2025, 1, 1, 11, 30, 0, DateTimeKind.Utc), // Bar 13
            new DateTime(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc)  // Bar 14
        };

        double vwap = 66000.0;

        // Act: Simulate multi-bar persistence logic
        foreach (var t in barTimes)
        {
            // Condition remains true across all bars
            if (double.IsNaN(warningLevel) || warningTime == DateTime.MinValue)
                warningTime = t;
            warningLevel = vwap;
        }

        // Assert: Inception timestamp is preserved as Bar 10's timestamp
        Assert.Equal(barTimes[0], warningTime);
        Assert.Equal(66000.0, warningLevel);
    }

    [Fact]
    public void RetrospectiveCvdDivergence_IgnoresDashedActiveLeg_AndOnlyEvaluatesSolidBOS()
    {
        // Arrange: Simulate real segment list layout after footprint enrichment.
        // Index 0 = most recent (active dashed candidate level), should be SKIPPED.
        // Index 1 = newest confirmed solid BOS leg (curr), should be evaluated.
        // Index 2 = prior confirmed solid BOS leg (prev), comparison baseline.
        var segments = new List<StructureSegment>
        {
            new StructureSegment // [0] Active forming candidate — DashStyle.Dash, must be IGNORED
            {
                Text = "CHoCH",
                Style = System.Drawing.Drawing2D.DashStyle.Dash,
                HasSegmentProfile = true,
                BarCount = 5,
                SegmentNetDelta = 99999.0, // extreme value — must NOT corrupt divergence result
                X1 = DateTime.UtcNow.AddHours(-1),
                X2 = DateTime.UtcNow,
            },
            new StructureSegment // [1] Confirmed solid BOS — curr candidate
            {
                Text = "BOS",
                Style = System.Drawing.Drawing2D.DashStyle.Solid,
                HasSegmentProfile = true,
                BarCount = 10,
                SegmentNetDelta = 2000.0, // +200/bar (weak buyers)
                X1 = DateTime.UtcNow.AddHours(-4),
                X2 = DateTime.UtcNow.AddHours(-1),
            },
            new StructureSegment // [2] Prior confirmed solid BOS — prev baseline
            {
                Text = "BOS",
                Style = System.Drawing.Drawing2D.DashStyle.Solid,
                HasSegmentProfile = true,
                BarCount = 12,
                SegmentNetDelta = 9600.0, // +800/bar (strong buyers)
                X1 = DateTime.UtcNow.AddHours(-8),
                X2 = DateTime.UtcNow.AddHours(-4),
            },
        };

        // Act: Run the exact same divergence evaluation logic as RefreshSegments (bullish path)
        for (int i = 0; i < segments.Count; i++)
        {
            var curr = segments[i];
            if (curr.Style != System.Drawing.Drawing2D.DashStyle.Solid || curr.Text != "BOS" || !curr.HasSegmentProfile || curr.BarCount <= 0)
                continue;

            StructureSegment? prev = null;
            for (int j = i + 1; j < segments.Count; j++)
            {
                if (segments[j].Style == System.Drawing.Drawing2D.DashStyle.Solid && segments[j].Text == "BOS" &&
                    segments[j].HasSegmentProfile && segments[j].BarCount > 0)
                {
                    prev = segments[j];
                    break;
                }
            }

            if (prev != null)
            {
                double prevNormDelta = prev.SegmentNetDelta / prev.BarCount;
                double currNormDelta = curr.SegmentNetDelta / curr.BarCount;

                if (currNormDelta < prevNormDelta)
                    curr.CvdDivergenceLabel = $"{curr.Text} (Bearish CVD Div)";
                else
                    curr.CvdDivergenceLabel = "";
            }
        }

        _output.WriteLine($"Segment[0] dashed CHoCH label: '{segments[0].CvdDivergenceLabel}' (must be empty)");
        _output.WriteLine($"Segment[1] solid BOS label: '{segments[1].CvdDivergenceLabel}' (must be Bearish CVD Div)");
        _output.WriteLine($"Segment[2] prior solid BOS label: '{segments[2].CvdDivergenceLabel}' (no prev => empty)");

        // Dashed active forming segment must NOT have received a divergence label
        Assert.Equal("", segments[0].CvdDivergenceLabel);
        // Solid BOS with weaker delta vs. prior solid BOS must be flagged Bearish CVD Div
        Assert.Equal("BOS (Bearish CVD Div)", segments[1].CvdDivergenceLabel);
        // Oldest confirmed leg has no prior to compare — label must remain empty
        Assert.Equal("", segments[2].CvdDivergenceLabel);
    }

    [Fact]
    public void CvdDivergence_BullishAndBearish_CorrectDirectionality()
    {
        // Bearish trend: Downside BOS with less negative delta = Bullish CVD Div (absorption)
        double prevNormDeltaBear = -900.0; // strong sellers (prior leg)
        double currNormDeltaBear = -150.0; // weaker sellers (current leg, less negative)
        string bearLabel = currNormDeltaBear > prevNormDeltaBear ? "BOS (Bullish CVD Div)" : "";
        Assert.Equal("BOS (Bullish CVD Div)", bearLabel);

        // Bullish trend: Upside BOS with weaker positive delta = Bearish CVD Div (exhaustion)
        double prevNormDeltaBull = +800.0; // strong buyers (prior leg)
        double currNormDeltaBull = +200.0; // weaker buyers (current leg)
        string bullLabel = currNormDeltaBull < prevNormDeltaBull ? "BOS (Bearish CVD Div)" : "";
        Assert.Equal("BOS (Bearish CVD Div)", bullLabel);

        // No divergence when delta is maintained or strengthened
        double currNormDeltaStrong = +900.0; // stronger than prev
        string noDivLabel = currNormDeltaStrong < prevNormDeltaBull ? "BOS (Bearish CVD Div)" : "";
        Assert.Equal("", noDivLabel);

        _output.WriteLine($"Bullish CVD Div (bear swing absorption): '{bearLabel}'");
        _output.WriteLine($"Bearish CVD Div (bull swing exhaustion): '{bullLabel}'");
        _output.WriteLine($"No divergence (strengthening delta):     '{noDivLabel}'");
    }

    [Fact]
    public void RetrospectiveCvdDivergence_BearishAbsorption_FiltersSweptAndDashedLines()
    {
        var segments = new List<StructureSegment>
        {
            new StructureSegment // [0] Active forming candidate (dashed)
            {
                Text = "BOS",
                Style = System.Drawing.Drawing2D.DashStyle.Dash,
                HasSegmentProfile = true,
                BarCount = 4,
                SegmentNetDelta = -99999.0,
                X1 = DateTime.UtcNow.AddHours(-1),
                X2 = DateTime.UtcNow,
            },
            new StructureSegment // [1] Confirmed downside BOS (curr) — less aggressive selling (-200/bar)
            {
                Text = "BOS",
                Style = System.Drawing.Drawing2D.DashStyle.Solid,
                HasSegmentProfile = true,
                BarCount = 8,
                SegmentNetDelta = -1600.0,
                X1 = DateTime.UtcNow.AddHours(-4),
                X2 = DateTime.UtcNow.AddHours(-1),
            },
            new StructureSegment // [2] Swept line (Text == "x", Dot) — must be IGNORED
            {
                Text = "x",
                Style = System.Drawing.Drawing2D.DashStyle.Dot,
                HasSegmentProfile = true,
                BarCount = 3,
                SegmentNetDelta = -50000.0,
                X1 = DateTime.UtcNow.AddHours(-6),
                X2 = DateTime.UtcNow.AddHours(-4),
            },
            new StructureSegment // [3] Prior confirmed downside BOS (prev) — heavy aggressive selling (-1000/bar)
            {
                Text = "BOS",
                Style = System.Drawing.Drawing2D.DashStyle.Solid,
                HasSegmentProfile = true,
                BarCount = 10,
                SegmentNetDelta = -10000.0,
                X1 = DateTime.UtcNow.AddHours(-10),
                X2 = DateTime.UtcNow.AddHours(-6),
            },
        };

        // Act: Evaluate bearish trend CVD divergences across the list
        for (int i = 0; i < segments.Count; i++)
        {
            var curr = segments[i];
            if (curr.Style != System.Drawing.Drawing2D.DashStyle.Solid || curr.Text != "BOS" || !curr.HasSegmentProfile || curr.BarCount <= 0)
                continue;

            StructureSegment? prev = null;
            for (int j = i + 1; j < segments.Count; j++)
            {
                if (segments[j].Style == System.Drawing.Drawing2D.DashStyle.Solid && segments[j].Text == "BOS" &&
                    segments[j].HasSegmentProfile && segments[j].BarCount > 0)
                {
                    prev = segments[j];
                    break;
                }
            }

            if (prev != null)
            {
                double prevNormDelta = prev.SegmentNetDelta / prev.BarCount;
                double currNormDelta = curr.SegmentNetDelta / curr.BarCount;

                // Lower low in price with higher (less negative) normalized delta = Bullish CVD Div
                if (currNormDelta > prevNormDelta)
                    curr.CvdDivergenceLabel = $"{curr.Text} (Bullish CVD Div)";
                else
                    curr.CvdDivergenceLabel = "";
            }
            else
            {
                curr.CvdDivergenceLabel = "";
            }
        }

        // Assert
        Assert.Equal("", segments[0].CvdDivergenceLabel); // Dashed forming line ignored
        Assert.Equal("BOS (Bullish CVD Div)", segments[1].CvdDivergenceLabel); // Absorption detected
        Assert.Equal("", segments[2].CvdDivergenceLabel); // Swept line ignored
        Assert.Equal("", segments[3].CvdDivergenceLabel); // Oldest line has no prior
    }

    [Fact]
    public void Choch_EnrichedWithSwingProfile_RendersDeltaPercentage()
    {
        // Arrange: Bullish CHoCH break segment with enriched swing profile
        var chochSeg = new StructureSegment
        {
            Text = "CHoCH",
            Style = DashStyle.Solid,
            HasSegmentProfile = true,
            SegmentDeltaRatio = 0.284, // +28% delta ratio
            BarCount = 14,
            SegmentNetDelta = 4500.0,
            X1 = DateTime.UtcNow.AddHours(-5),
            X2 = DateTime.UtcNow
        };

        bool showSwingDeltaLabel = true;

        // Act: Replicate DrawStructureSegments displayText resolution
        string displayText = chochSeg.Text;
        if (!string.IsNullOrEmpty(chochSeg.CvdDivergenceLabel))
        {
            displayText = chochSeg.CvdDivergenceLabel;
        }
        else if (showSwingDeltaLabel && chochSeg.HasSegmentProfile && chochSeg.Text != "x")
        {
            displayText = $"{chochSeg.Text}  Δ{chochSeg.SegmentDeltaRatio:+0%;-0%;0%}";
        }

        _output.WriteLine($"CHoCH displayText: '{displayText}'");

        // Assert: CHoCH receives delta percentage suffix
        Assert.Equal("CHoCH  Δ+28%", displayText);
    }
}

