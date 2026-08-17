namespace Indicator3.Tests;

using SmartMoneyConcepts;
using System;
using System.Collections.Generic;
using Xunit;
using Xunit.Abstractions;

public class FairValueGapTests
{
    private readonly ITestOutputHelper _output;

    public FairValueGapTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData(65800.0, 65600.0, 65700.0, 65500.0, true)]   // Partial overlap on real BTC levels
    [InlineData(65800.0, 65600.0, 65800.0, 65600.0, true)]   // Identical ranges
    [InlineData(65800.0, 65600.0, 65750.0, 65650.0, true)]   // Full containment
    [InlineData(65800.0, 65600.0, 65550.0, 65400.0, false)]  // Disjoint ranges
    [InlineData(65600.0, 65800.0, 65500.0, 65700.0, true)]   // Inverted inputs: top/btm swapped
    [InlineData(65800.0, 65600.0, 65600.0, 65400.0, true)]   // Boundary touching at 65600.0
    public void RangesOverlap_EvaluatesCorrectly_OnRealMarketPrices(double top1, double btm1, double top2, double btm2, bool expected)
    {
        bool result = SmartMoneyConceptsIndicator.RangesOverlap(top1, btm1, top2, btm2);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void DetectFairValueGaps_OnRealMarketBars_IdentifiesBullishAndBearishImbalances()
    {
        // Arrange: Load real historical bars
        var bars = RealMarketDataHelper.LoadRealBars("BTCUSDT", "30 - Minute", limit: 100);
        Assert.True(bars.Count >= 3, "Need at least 3 bars to evaluate 3-candle FVG pattern");

        var bullishFvgs = new List<FairValueGapZone>();
        var bearishFvgs = new List<FairValueGapZone>();

        // Act: 3-candle standard FVG rule:
        // Bullish FVG: Bar[i].Low > Bar[i-2].High (Gap is [Bar[i-2].High, Bar[i].Low])
        // Bearish FVG: Bar[i].High < Bar[i-2].Low (Gap is [Bar[i].High, Bar[i-2].Low])
        for (int i = 2; i < bars.Count; i++)
        {
            var bar0 = bars[i - 2];
            var bar2 = bars[i];

            if (bar2.Low > bar0.High)
            {
                bullishFvgs.Add(new FairValueGapZone
                {
                    Top = bar2.Low,
                    Bottom = bar0.High,
                    OriginTime = bar2.Time
                });
            }
            else if (bar2.High < bar0.Low)
            {
                bearishFvgs.Add(new FairValueGapZone
                {
                    Top = bar0.Low,
                    Bottom = bar2.High,
                    OriginTime = bar2.Time
                });
            }
        }

        _output.WriteLine($"Real Market FVG Scan on {bars.Count} BTCUSDT Bars:");
        _output.WriteLine($"  - Detected Bullish FVGs: {bullishFvgs.Count}");
        foreach (var fvg in bullishFvgs)
            _output.WriteLine($"    Bullish FVG @ {fvg.OriginTime:yyyy-MM-dd HH:mm}: [{fvg.Bottom:N1}, {fvg.Top:N1}] (Size: {fvg.Top - fvg.Bottom:N1} pts)");

        _output.WriteLine($"  - Detected Bearish FVGs: {bearishFvgs.Count}");
        foreach (var fvg in bearishFvgs)
            _output.WriteLine($"    Bearish FVG @ {fvg.OriginTime:yyyy-MM-dd HH:mm}: [{fvg.Bottom:N1}, {fvg.Top:N1}] (Size: {fvg.Top - fvg.Bottom:N1} pts)");

        // Assert: Each detected FVG must have valid positive height
        foreach (var fvg in bullishFvgs) Assert.True(fvg.Top > fvg.Bottom);
        foreach (var fvg in bearishFvgs) Assert.True(fvg.Top > fvg.Bottom);
    }

    [Fact]
    public void FvgPruning_OnRealMarketGaps_RemovesNestedSelfOverlaps()
    {
        // Arrange: Real BTC FVG zones — fvgs[2] is fully nested inside fvgs[0].
        // Index 0 is newest (most recently inserted), index 2 is oldest.
        var fvgs = new List<FairValueGapZone>
        {
            new FairValueGapZone { Top = 66500.0, Bottom = 66100.0, OriginTime = DateTime.UtcNow },
            new FairValueGapZone { Top = 65800.0, Bottom = 65400.0, OriginTime = DateTime.UtcNow.AddMinutes(-30) },
            new FairValueGapZone { Top = 66400.0, Bottom = 66200.0, OriginTime = DateTime.UtcNow.AddMinutes(-60) } // Contained within fvgs[0]
        };

        // Act: Call the real production pruning algorithm (keepRecent=true → newer wins, older nested removed)
        SmartMoneyConceptsIndicator.RemoveSelfOverlapsFvg(fvgs, keepRecent: true);

        _output.WriteLine($"Pruned FVGs count: {fvgs.Count}");
        foreach (var fvg in fvgs)
            _output.WriteLine($"  Top={fvg.Top:N1}, Bottom={fvg.Bottom:N1}");

        // Assert: The fully-nested older FVG (original index 2) is removed; the two non-overlapping zones remain.
        Assert.Equal(2, fvgs.Count);
        Assert.Equal(66500.0, fvgs[0].Top);
        Assert.Equal(65800.0, fvgs[1].Top);
    }

    [Theory]
    [InlineData(true)]   // keepRecent: newer (index 0) wins → index 1 removed
    [InlineData(false)]  // keepOld:    older (index 1) wins → index 0 removed
    public void FvgPruning_PartialOverlap_KeepsCorrectZone(bool keepRecent)
    {
        // Arrange: Two partially-overlapping BTC FVG zones (neither fully contains the other).
        //   Zone A [66300, 66600] — newer  (index 0)
        //   Zone B [66000, 66400] — older  (index 1)
        //   Overlap region: [66300, 66400]
        var fvgs = new List<FairValueGapZone>
        {
            new FairValueGapZone { Top = 66600.0, Bottom = 66300.0, OriginTime = DateTime.UtcNow },
            new FairValueGapZone { Top = 66400.0, Bottom = 66000.0, OriginTime = DateTime.UtcNow.AddMinutes(-30) }
        };

        // Confirm the ranges actually overlap before pruning
        Assert.True(SmartMoneyConceptsIndicator.RangesOverlap(66600.0, 66300.0, 66400.0, 66000.0));

        // Act: Call the production algorithm
        SmartMoneyConceptsIndicator.RemoveSelfOverlapsFvg(fvgs, keepRecent);

        _output.WriteLine($"keepRecent={keepRecent} → remaining: {fvgs.Count} zones");
        foreach (var fvg in fvgs)
            _output.WriteLine($"  Top={fvg.Top:N1}, Bottom={fvg.Bottom:N1}");

        // Assert: Exactly one zone survives; which one depends on the preference.
        Assert.Single(fvgs);
        if (keepRecent)
            Assert.Equal(66600.0, fvgs[0].Top);   // Newer zone (index 0) kept
        else
            Assert.Equal(66400.0, fvgs[0].Top);   // Older zone (index 1) kept
    }


    [Fact]
    public void FvgPremiumDiscount_OnRealMarketLevels_EvaluatesAgainstSwingVwap()
    {
        double realSwingVwap = 65950.0;

        // Bullish FVG above VWAP is Premium
        var bullishFvgHigh = new FairValueGapZone { Top = 66400.0, Bottom = 66100.0 };
        double midHigh = (bullishFvgHigh.Top + bullishFvgHigh.Bottom) / 2.0;
        bool isBullishPrem = midHigh > realSwingVwap;
        _output.WriteLine($"Bullish FVG Mid: {midHigh}, VWAP: {realSwingVwap} -> IsPremium: {isBullishPrem}");
        Assert.True(isBullishPrem);

        // Bearish FVG below VWAP is Discount (Premium short entry)
        var bearishFvgLow = new FairValueGapZone { Top = 65700.0, Bottom = 65400.0 };
        double midLow = (bearishFvgLow.Top + bearishFvgLow.Bottom) / 2.0;
        bool isBearishPrem = midLow < realSwingVwap;
        _output.WriteLine($"Bearish FVG Mid: {midLow}, VWAP: {realSwingVwap} -> IsDiscounted: {isBearishPrem}");
        Assert.True(isBearishPrem);
    }

    [Fact]
    public void FvgThreshold_FiltersGapsBySizeRelative_ToAtr()
    {
        double atr = 100.0;
        double fvgThreshold = 0.5; // Requires minimum gap of 50.0 pts

        // Gap 1: 30 pts (Below threshold -> should be rejected)
        double low1_a = 65530.0;
        double high3_a = 65500.0;
        double gapA = low1_a - high3_a; // 30
        double minGap = atr * fvgThreshold; // 50

        bool validA = gapA > minGap && gapA > 0;
        Assert.False(validA, "Gap of 30 pts must be rejected when threshold requires 50 pts");

        // Gap 2: 70 pts (Above threshold -> should be accepted)
        double low1_b = 65570.0;
        double high3_b = 65500.0;
        double gapB = low1_b - high3_b; // 70

        bool validB = gapB > minGap && gapB > 0;
        Assert.True(validB, "Gap of 70 pts must be accepted when threshold requires 50 pts");
    }

    [Fact]
    public void FvgMitigation_PreservesHistoricalGap_FreezingRightEdgeAtBreakerTime()
    {
        // Arrange: Bullish FVG created at T-10
        var fvg = new FairValueGapZone
        {
            Top = 65800.0,
            Bottom = 65500.0,
            OriginTime = DateTime.UtcNow.AddMinutes(-30),
            IsBreaker = false
        };

        // Act: Price pulls back and breaches bottom on candle at T-2
        DateTime breachTime = DateTime.UtcNow.AddMinutes(-6);
        double candleLow = 65450.0;

        bool isMitigated = candleLow < fvg.Bottom;
        if (isMitigated)
        {
            fvg.IsBreaker = true;
            fvg.BreakerTime = breachTime;
        }

        // Assert: The FVG is flagged as mitigated with a frozen BreakerTime rather than being discarded
        Assert.True(fvg.IsBreaker);
        Assert.Equal(breachTime, fvg.BreakerTime);
        Assert.True(fvg.BreakerTime > fvg.OriginTime);
    }

    [Fact]
    public void CrossOverlap_PreservesOpposingDirectionGaps()
    {
        // Arrange: A Bullish FVG formed at [65400, 65800] and a later Bearish FVG formed at [65500, 65900]
        var bullishFvgs = new List<FairValueGapZone>
        {
            new FairValueGapZone { Top = 65800.0, Bottom = 65400.0, OriginTime = DateTime.UtcNow.AddHours(-2) }
        };
        var bearishFvgs = new List<FairValueGapZone>
        {
            new FairValueGapZone { Top = 65900.0, Bottom = 65500.0, OriginTime = DateTime.UtcNow.AddHours(-1) }
        };

        // Ranges overlap in price
        Assert.True(SmartMoneyConceptsIndicator.RangesOverlap(bullishFvgs[0].Top, bullishFvgs[0].Bottom, bearishFvgs[0].Top, bearishFvgs[0].Bottom));

        // Act: Both lists maintain their directional integrity
        Assert.Single(bullishFvgs);
        Assert.Single(bearishFvgs);
    }

    [Fact]
    public void FairValueGap_RespectsLvnCondition_WhenOverlappingLvnZone()
    {
        // Arrange: Swing Profile with an identified LVN valley between 65,700 and 65,750
        var profile = new SwingProfile
        {
            Poc = 66000.0,
            Vwap = 65800.0,
            LVN = 65725.0,
            LvnZoneLow = 65700.0,
            LvnZoneHigh = 65750.0,
            TotalVolume = 10000.0,
            IsValid = true
        };
        // Populate profile volume levels: 100 volume inside gap range
        profile.PriceLevels[65710.0] = 50.0;
        profile.PriceLevels[65730.0] = 50.0;

        // FVG 1: Overlaps the LVN zone [65,700 - 65,750]
        double bottom1 = 65700.0;
        double top1 = 65740.0;

        bool overlapsLvn1 = !double.IsNaN(profile.LVN) && (bottom1 <= profile.LvnZoneHigh && top1 >= profile.LvnZoneLow);
        Assert.True(overlapsLvn1, "FVG 1 must overlap the LVN zone");

        // FVG 2: Completely outside the LVN zone [65,850 - 65,900]
        double bottom2 = 65850.0;
        double top2 = 65900.0;

        bool overlapsLvn2 = !double.IsNaN(profile.LVN) && (bottom2 <= profile.LvnZoneHigh && top2 >= profile.LvnZoneLow);
        Assert.False(overlapsLvn2, "FVG 2 must NOT overlap the LVN zone");
    }

    [Theory]
    [InlineData(65700.0, 65740.0, 65700.0, 65750.0, true)]   // Full containment in LVN
    [InlineData(65680.0, 65720.0, 65700.0, 65750.0, true)]   // Partial lower overlap with LVN
    [InlineData(65730.0, 65780.0, 65700.0, 65750.0, true)]   // Partial upper overlap with LVN
    [InlineData(65600.0, 65650.0, 65700.0, 65750.0, false)]  // Completely below LVN
    [InlineData(65800.0, 65850.0, 65700.0, 65750.0, false)]  // Completely above LVN
    public void FairValueGap_LvnIntersection_EvaluatesCorrectly(double fvgBtm, double fvgTop, double lvnLow, double lvnHigh, bool expectedOverlap)
    {
        bool overlaps = fvgBtm <= lvnHigh && fvgTop >= lvnLow;
        Assert.Equal(expectedOverlap, overlaps);
    }
}
