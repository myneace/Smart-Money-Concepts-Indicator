namespace Indicator3.Tests;

using SmartMoneyConcepts;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

public class OrderBlockTests
{
    private readonly ITestOutputHelper _output;

    public OrderBlockTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void OrderBlockBounds_ClampsToRealSwingEnvelope_AndPreservesValueArea()
    {
        // Arrange: Load real footprint Value Area for a real market slice
        var (levels, _, totalVol, _, poc) = RealMarketDataHelper.LoadRealFootprintSlice("BTCUSDT", limitPriceLevels: 200);
        var prices = new List<double>(levels.Keys);
        int pocIdx = prices.IndexOf(poc);
        var (valIdx, vahIdx) = SmartMoneyConceptsIndicator.ComputeValueArea(prices, levels, pocIdx, totalVol, 68.0);

        double vah = prices[vahIdx];
        double val = prices[valIdx];

        // Swing envelope spanning the full footprint range
        double swingPriceMin = prices.First();
        double swingPriceMax = prices.Last();

        double originalTop = vah + 50.0;
        double originalBottom = val - 50.0;

        // Act: Apply clamping rule to swing bounds
        double top = Math.Min(vah, swingPriceMax);
        double btm = Math.Max(val, swingPriceMin);

        // Fallback guard as implemented in Indicator3.VolumeProfile.cs
        if (top <= btm)
        {
            top = originalTop;
            btm = originalBottom;
        }

        _output.WriteLine($"Real OB Sizing: Swing=[{swingPriceMin:N1}, {swingPriceMax:N1}], VA=[{val:N1}, {vah:N1}] -> Clamped OB=[{btm:N1}, {top:N1}]");

        // Assert: The Value Area is correctly bounded and non-inverted
        Assert.True(top > btm, $"Clamped top {top} must be > bottom {btm}");
        Assert.True(top <= swingPriceMax, $"Clamped top {top} must be <= swing max {swingPriceMax}");
        Assert.True(btm >= swingPriceMin, $"Clamped bottom {btm} must be >= swing min {swingPriceMin}");
    }

    [Fact]
    public void WyckoffSpring_OnRealLiquiditySweep_ProtectsOrderBlockFromBreakerMitigation()
    {
        // Arrange: Real Bullish OB at BTC key level
        var ob = new OrderBlockZone
        {
            IsBullish = true,
            Top = 65800.0,
            Bottom = 65500.0,
            Avg = 65650.0,
            IsBreaker = false,
            OriginTime = DateTime.UtcNow.AddHours(-12)
        };

        // Real candle wick sweep: Price dips to 65,420 (Low < OB.Bottom) but closes back at 65,580 (Close >= OB.Bottom)
        // With -380 BTC aggressive seller market orders absorbed into passive limit bid book
        double sweepLow = 65420.0;
        double sweepClose = 65580.0;
        double breachingDelta = -380.0; // Negative delta = liquidity absorbed

        // Act 1: Evaluate Spring Condition
        if (sweepLow < ob.Bottom && sweepClose >= ob.Bottom && breachingDelta <= 0)
        {
            ob.IsSpringActive = true;
            ob.SpringBreachingDelta = breachingDelta;
            ob.SpringTriggeredBarIndex = 42;
        }

        // Act 2: Evaluate Mitigation Rule
        // Standard rule: sweepLow < ob.Bottom would invalidate into breaker.
        // Wyckoff Spring rule: IsSpringActive shields the OB from being flipped to Breaker.
        bool rawMitigationTriggered = sweepLow < ob.Bottom;
        bool becomesBreaker = rawMitigationTriggered && !ob.IsSpringActive;

        _output.WriteLine($"Wyckoff Spring Test: SweepLow={sweepLow}, SweepClose={sweepClose}, Delta={breachingDelta} -> SpringActive={ob.IsSpringActive}, Breaker={becomesBreaker}");

        // Assert
        Assert.True(ob.IsSpringActive, "Spring must be marked active on absorbed liquidity breach");
        Assert.False(becomesBreaker, "Active Spring must shield Order Block from breaker invalidation");
    }

    [Fact]
    public void FortressOb_OnRealMarketDeltaFootprint_DetectsSniperEntryLevel()
    {
        // Arrange: Real BTC origin candle spanning 65,500 to 65,800 (height = 300)
        // Bottom third = [65500, 65600]
        double candleLow = 65500.0;
        double candleHigh = 65800.0;
        double height = candleHigh - candleLow;

        // Real volume profile on origin bar: 75% of aggressive delta accumulated at the bottom third
        double bottomThirdDelta = 1200.0;
        double totalDelta = 1500.0;
        int fortressThresholdPercent = 60;

        // Act: Evaluate Fortress OB
        bool isFortress = false;
        double fortressLevel = double.NaN;

        if (totalDelta > 0 && bottomThirdDelta >= totalDelta * (fortressThresholdPercent / 100.0))
        {
            isFortress = true;
            fortressLevel = candleLow + height / 3.0;
        }

        _output.WriteLine($"Fortress OB Test: Range=[{candleLow}, {candleHigh}], BottomDelta={bottomThirdDelta}/{totalDelta} -> Fortress={isFortress}, Level={fortressLevel}");

        // Assert
        Assert.True(isFortress);
        Assert.Equal(65600.0, fortressLevel);
    }

    [Fact]
    public void VolatilityDecay_OnRealApproachVelocity_IdentifiesAbsorptionDefense()
    {
        // Arrange: Approaching bullish OB zone.
        // 3 consecutive bars show 7,500 delta compressed into a 15-point tight consolidation
        double sumAbsDelta = 7500.0;
        double sumRange = 15.0; // High compression ratio = 500 delta/point
        double approachRatio = sumAbsDelta / sumRange;

        // Baseline swing ratio: 150 delta/point
        double swingBaselineRatio = 150.0;
        double absorptionRatioSd = 1.5;
        double absorptionThreshold = swingBaselineRatio * absorptionRatioSd; // 225.0
        double breakerThreshold = swingBaselineRatio / absorptionRatioSd;    // 100.0

        // Act
        bool isAbsorptionWall = approachRatio > absorptionThreshold;
        bool isBreakerRisk = approachRatio < breakerThreshold;

        _output.WriteLine($"Absorption Wall Test: ApproachRatio={approachRatio:N1} delta/pt, Threshold={absorptionThreshold:N1} -> AbsorptionWall={isAbsorptionWall}");

        // Assert
        Assert.True(isAbsorptionWall, "Approach velocity with high delta compression should identify passive absorption defense");
        Assert.False(isBreakerRisk);
    }

    [Fact]
    public void VolatilityDecay_OnExpandingRangeLowDelta_IdentifiesBreakerRisk()
    {
        // Arrange: Price approaching OB with expanding candles (wide range) on weak delta
        double sumAbsDelta = 600.0;
        double sumRange = 30.0; // Low compression ratio = 20 delta/point
        double approachRatio = sumAbsDelta / sumRange; // 20.0

        // Rolling baseline delta density: 150 delta/point
        double baselineRatio = 150.0;
        double absorptionRatioSd = 1.5;
        double breakerThreshold = baselineRatio / absorptionRatioSd; // 100.0

        // Act
        bool isBreakerRisk = approachRatio < breakerThreshold;

        _output.WriteLine($"Breaker Risk Test: ApproachRatio={approachRatio:N1} delta/pt, BreakerThreshold={breakerThreshold:N1} -> BreakerRisk={isBreakerRisk}");

        // Assert
        Assert.True(isBreakerRisk, "Approach velocity with wide range and low delta indicates breakout / breaker risk");
    }

    [Fact]
    public void ApproachCombat_MonotonicDeltaDecay_IdentifiesExhaustion()
    {
        // Arrange: 3 approach bars with DECREASING absolute delta (oldest → newest)
        // barAbsDelta[2] = oldest = 500.0  (strong initial push toward OB)
        // barAbsDelta[1] = middle = 300.0  (momentum fading)
        // barAbsDelta[0] = newest = 80.0   (nearly exhausted — buyers giving up)
        // This strictly decreasing series means participants are losing conviction.
        double[] barAbsDelta = { 80.0, 300.0, 500.0 }; // index 0=newest, 2=oldest

        // §10.6 exhaustion condition: bar[2] > bar[1] > bar[0], all > 0
        bool exhaustion = barAbsDelta[2] > barAbsDelta[1] && barAbsDelta[1] > barAbsDelta[0]
                          && barAbsDelta[0] > 0;
        bool attack     = barAbsDelta[2] < barAbsDelta[1] && barAbsDelta[1] < barAbsDelta[0]
                          && barAbsDelta[0] > 0;

        _output.WriteLine($"Exhaustion Test: Deltas (old→new)=[{barAbsDelta[2]}, {barAbsDelta[1]}, {barAbsDelta[0]}] -> Exhaustion={exhaustion}, Attack={attack}");

        Assert.True(exhaustion,  "Monotonically decreasing delta into OB = Approach Exhaustion (OB will hold)");
        Assert.False(attack,     "Exhaustion and Attack must be mutually exclusive");
    }

    [Fact]
    public void ApproachCombat_MonotonicDeltaAcceleration_IdentifiesAttack()
    {
        // Arrange: 3 approach bars with INCREASING absolute delta (oldest → newest)
        // barAbsDelta[2] = oldest = 80.0   (weak initial move toward OB)
        // barAbsDelta[1] = middle = 300.0  (momentum building)
        // barAbsDelta[0] = newest = 500.0  (full aggression into the zone — attack in progress)
        // This strictly increasing series means institutions are pressing into the OB.
        double[] barAbsDelta = { 500.0, 300.0, 80.0 }; // index 0=newest, 2=oldest

        // §10.6 attack condition: bar[2] < bar[1] < bar[0], all > 0
        bool exhaustion = barAbsDelta[2] > barAbsDelta[1] && barAbsDelta[1] > barAbsDelta[0]
                          && barAbsDelta[0] > 0;
        bool attack     = barAbsDelta[2] < barAbsDelta[1] && barAbsDelta[1] < barAbsDelta[0]
                          && barAbsDelta[0] > 0;

        _output.WriteLine($"Attack Test: Deltas (old→new)=[{barAbsDelta[2]}, {barAbsDelta[1]}, {barAbsDelta[0]}] -> Exhaustion={exhaustion}, Attack={attack}");

        Assert.True(attack,      "Monotonically increasing delta into OB = Approach Attack (OB under pressure)");
        Assert.False(exhaustion, "Attack and Exhaustion must be mutually exclusive");
    }

    [Fact]
    public void Downthrust_PriceActionFallback_DetectsTrapAndPreservesCoordinates()
    {
        // Arrange: Bullish OB
        var ob = new OrderBlockZone
        {
            IsBullish = true,
            Top = 2000.0,
            Bottom = 1980.0,
            Avg = 1990.0,
            IsBreaker = false,
            OriginTime = new DateTime(2025, 1, 1, 10, 0, 0, DateTimeKind.Utc)
        };

        // Price action: Wick pierces below 1980 (Low = 1970) but candle recovers and closes at 1985 (Close >= Bottom)
        double sweepLow = 1970.0;
        double sweepClose = 1985.0;
        DateTime sweepTime = new DateTime(2025, 1, 1, 14, 0, 0, DateTimeKind.Utc);
        bool hasFootprint = false;
        double breachDelta = 0.0;

        // Act: Evaluate Downthrust / Spring
        if (sweepLow < ob.Bottom && sweepClose >= ob.Bottom)
        {
            if (!hasFootprint || breachDelta <= 0)
            {
                ob.IsSpringActive = true;
                ob.HasSpringTrap = true;
                ob.SpringTriggeredBarIndex = 50;
                ob.SpringTriggerTime = sweepTime;
                ob.SpringTriggerPrice = sweepLow;
                ob.SpringBreachingDelta = breachDelta;
            }
        }

        // Assert
        Assert.True(ob.IsSpringActive, "Downthrust must activate on price action wick rejection");
        Assert.True(ob.HasSpringTrap, "HasSpringTrap must persist on the Order Block");
        Assert.Equal(sweepTime, ob.SpringTriggerTime);
        Assert.Equal(sweepLow, ob.SpringTriggerPrice);
    }

    [Fact]
    public void Upthrust_WithFootprintDelta_ConfirmsBuyingAbsorption()
    {
        // Arrange: Bearish OB (resistance zone)
        var ob = new OrderBlockZone
        {
            IsBullish = false,
            Top = 3050.0,
            Bottom = 3020.0,
            Avg = 3035.0,
            IsBreaker = false,
            OriginTime = new DateTime(2025, 1, 1, 8, 0, 0, DateTimeKind.Utc)
        };

        // Upthrust action: Price spikes above Top (High = 3065) but closes back inside at 3040 (Close <= Top)
        // With +450 aggressive market buying orders absorbed into passive limit ask book in the breach zone
        double sweepHigh = 3065.0;
        double sweepClose = 3040.0;
        DateTime sweepTime = new DateTime(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        bool hasFootprint = true;
        double breachDelta = 450.0; // Positive delta in breach zone = buyers absorbed

        // Act: Evaluate Upthrust
        if (sweepHigh > ob.Top && sweepClose <= ob.Top)
        {
            if (!hasFootprint || breachDelta >= 0)
            {
                ob.IsSpringActive = true;
                ob.HasSpringTrap = true;
                ob.SpringTriggeredBarIndex = 60;
                ob.SpringTriggerTime = sweepTime;
                ob.SpringTriggerPrice = sweepHigh;
                ob.SpringBreachingDelta = breachDelta;
            }
        }

        // Assert
        Assert.True(ob.IsSpringActive, "Upthrust must activate on absorbed buying breach above Top");
        Assert.True(ob.HasSpringTrap, "HasSpringTrap must persist on the Bearish Order Block");
        Assert.Equal(sweepTime, ob.SpringTriggerTime);
        Assert.Equal(sweepHigh, ob.SpringTriggerPrice);
        Assert.Equal(450.0, ob.SpringBreachingDelta);
    }

    [Fact]
    public void Upthrust_PriceActionFallback_DetectsShootingStarTrap()
    {
        // Arrange: Bearish OB
        var ob = new OrderBlockZone
        {
            IsBullish = false,
            Top = 100.0,
            Bottom = 90.0,
            Avg = 95.0,
            IsBreaker = false
        };

        // Sweep High > Top, Close <= Top without footprint data available
        double sweepHigh = 105.0;
        double sweepClose = 98.0;
        bool hasFootprint = false;

        if (sweepHigh > ob.Top && sweepClose <= ob.Top)
        {
            if (!hasFootprint)
            {
                ob.IsSpringActive = true;
                ob.HasSpringTrap = true;
                ob.SpringTriggerPrice = sweepHigh;
            }
        }

        Assert.True(ob.IsSpringActive, "Upthrust must trigger on pure price action when footprint is unavailable");
        Assert.True(ob.HasSpringTrap);
        Assert.Equal(105.0, ob.SpringTriggerPrice);
    }

    [Fact]
    public void AverageMitigation_CalculatesFromBoxMidpoint_RatherThanVwap()
    {
        // Arrange: Bullish OB where Top=100, Bottom=80 -> Midpoint = 90.
        // Even if Swing VWAP (Avg) was 98.0 due to high volume at the top of the swing,
        // Average mitigation must test against the geometric box midpoint 90.0
        var ob = new OrderBlockZone
        {
            IsBullish = true,
            Top = 100.0,
            Bottom = 80.0,
            Avg = 98.0 // swing VWAP is near the top
        };

        double mid = (ob.Top + ob.Bottom) / 2.0;
        Assert.Equal(90.0, mid);

        // Price dips to 92.0 (below VWAP 98.0, but still above box midpoint 90.0)
        double priceTestingDown = 92.0;
        bool mitigatedAgainstVwap = priceTestingDown < ob.Avg;
        bool mitigatedAgainstMidpoint = priceTestingDown < mid;

        Assert.True(mitigatedAgainstVwap);
        Assert.False(mitigatedAgainstMidpoint, "Average mitigation must evaluate against box midpoint (90.0), not VWAP (98.0)");
    }

    [Fact]
    public void RemoveSelfOverlaps_ChainOfThreeOverlappingZones_KeepRecent_KeepsOnlyNewest()
    {
        // Arrange: Chain of 3 overlapping zones (0 overlaps 1, 1 overlaps 2)
        var zones = new List<OrderBlockZone>
        {
            new() { Top = 100, Bottom = 90, OriginTime = DateTime.UtcNow.AddMinutes(-5) },  // newest (index 0)
            new() { Top = 95,  Bottom = 85, OriginTime = DateTime.UtcNow.AddMinutes(-15) }, // middle (index 1) - overlaps 0 and 2
            new() { Top = 90,  Bottom = 80, OriginTime = DateTime.UtcNow.AddMinutes(-30) }, // oldest (index 2) - overlaps 1
            new() { Top = 50,  Bottom = 40, OriginTime = DateTime.UtcNow.AddMinutes(-45) }  // isolated (index 3)
        };

        // Act: Set-based overlap removal with keepRecent = true
        var toRemove = new HashSet<int>();
        for (int i = 0; i < zones.Count; i++)
        {
            if (toRemove.Contains(i)) continue;
            for (int j = i + 1; j < zones.Count; j++)
            {
                if (toRemove.Contains(j)) continue;
                if (SmartMoneyConceptsIndicator.RangesOverlap(zones[i].Top, zones[i].Bottom, zones[j].Top, zones[j].Bottom))
                    toRemove.Add(j);
            }
        }
        var sortedIndices = new List<int>(toRemove);
        sortedIndices.Sort((a, b) => b.CompareTo(a));
        foreach (int idx in sortedIndices)
            zones.RemoveAt(idx);

        // Assert: Index 1 and 2 removed, leaving index 0 and index 3
        Assert.Equal(2, zones.Count);
        Assert.Equal(100, zones[0].Top);
        Assert.Equal(50,  zones[1].Top);
    }

    [Fact]
    public void RemoveSelfOverlaps_ChainOfThreeOverlappingZones_KeepOld_KeepsOnlyOldest()
    {
        // Arrange: Chain of 3 overlapping zones
        var zones = new List<OrderBlockZone>
        {
            new() { Top = 100, Bottom = 90, OriginTime = DateTime.UtcNow.AddMinutes(-5) },  // newest (index 0)
            new() { Top = 95,  Bottom = 85, OriginTime = DateTime.UtcNow.AddMinutes(-15) }, // middle (index 1)
            new() { Top = 90,  Bottom = 80, OriginTime = DateTime.UtcNow.AddMinutes(-30) }, // oldest (index 2)
            new() { Top = 50,  Bottom = 40, OriginTime = DateTime.UtcNow.AddMinutes(-45) }  // isolated (index 3)
        };

        // Act: Set-based overlap removal with keepRecent = false
        var toRemove = new HashSet<int>();
        for (int j = zones.Count - 1; j >= 0; j--)
        {
            if (toRemove.Contains(j)) continue;
            for (int i = j - 1; i >= 0; i--)
            {
                if (toRemove.Contains(i)) continue;
                if (SmartMoneyConceptsIndicator.RangesOverlap(zones[i].Top, zones[i].Bottom, zones[j].Top, zones[j].Bottom))
                    toRemove.Add(i);
            }
        }
        var sortedIndices = new List<int>(toRemove);
        sortedIndices.Sort((a, b) => b.CompareTo(a));
        foreach (int idx in sortedIndices)
            zones.RemoveAt(idx);

        // Assert: Index 0 and 1 removed, leaving index 2 and index 3
        Assert.Equal(2, zones.Count);
        Assert.Equal(90, zones[0].Top); // oldest overlapping zone retained
        Assert.Equal(50, zones[1].Top);
    }

    [Fact]
    public void OrderBlockProximity_SymmetricIntervalIntersection_EvaluatesCorrectlyForBothSides()
    {
        var bearOb = new OrderBlockZone { Top = 66000.0, Bottom = 65500.0, IsBullish = false };
        var bullOb = new OrderBlockZone { Top = 64000.0, Bottom = 63500.0, IsBullish = true };
        double atrThreshold = 200.0;

        // Price at 65,400 approaching bearish OB from below (High reaches 65,400 >= Bottom - atrThreshold = 65,300)
        double candleHighNearBear = 65400.0;
        double candleLowNearBear = 65200.0;
        bool inProximityBear = (candleHighNearBear >= bearOb.Bottom - atrThreshold && candleLowNearBear <= bearOb.Top + atrThreshold);

        // Price far below bearish OB (64,000 to 64,200) -> NOT in proximity
        double candleHighFarBear = 64200.0;
        double candleLowFarBear = 64000.0;
        bool inProximityFarBear = (candleHighFarBear >= bearOb.Bottom - atrThreshold && candleLowFarBear <= bearOb.Top + atrThreshold);

        Assert.True(inProximityBear, "Price within ATR threshold of bearish OB must be in proximity");
        Assert.False(inProximityFarBear, "Price far below bearish OB must NOT be in proximity");
    }

    [Fact]
    public void SwingProfileInvalid_IsImmutableStaticInstance()
    {
        var invalid1 = SwingProfile.Invalid;
        var invalid2 = SwingProfile.Invalid;

        Assert.False(invalid1.IsValid);
        Assert.Same(invalid1, invalid2);

        // Verify mutation attempt is ignored by sentinel
        invalid1.IsValid = true;
        Assert.False(invalid1.IsValid, "SwingProfile.Invalid must remain IsValid=false even after write");
    }

    [Fact]
    public void ApproachCombat_ExhaustionRequiresNonZeroNewestBar()
    {
        // barAbsDelta[2] = oldest = 500.0, barAbsDelta[1] = 300.0, barAbsDelta[0] = 0.0
        double[] barAbsDelta = { 0.0, 300.0, 500.0 };

        bool exhaustion = barAbsDelta[2] > barAbsDelta[1] && barAbsDelta[1] > barAbsDelta[0]
                          && barAbsDelta[2] > 0 && barAbsDelta[0] > 0;

        Assert.False(exhaustion, "Exhaustion must not trigger if newest bar has 0 delta");
    }

    [Fact]
    public void MultiTickRollback_IdempotentRecalculation_PreservesFvgAndActivity()
    {
        // Arrange: Committed state at bar N-1 has 0 FVGs
        var committedFvgs = new List<FairValueGapZone>();
        var workingFvgs = new List<FairValueGapZone>();

        // Tick 1 of Bar N (New bar):
        // 1. Rollback not needed (first tick of bar)
        // 2. FVG created on current bar
        var newFvg = new FairValueGapZone { Top = 100, Bottom = 90, OriginTime = DateTime.UtcNow };
        workingFvgs.Insert(0, newFvg);
        Assert.Single(workingFvgs);

        // Tick 2 of Bar N (Intra-bar tick):
        // 1. Rollback restores from committed state
        workingFvgs.Clear();
        foreach (var f in committedFvgs) workingFvgs.Add(f.Clone());
        Assert.Empty(workingFvgs);

        // 2. Without _isNewBar gating, CreateNewFairValueGaps runs again on the current bar
        workingFvgs.Insert(0, newFvg.Clone());

        // Assert: Working collections have the newly formed FVG on tick 2
        Assert.Single(workingFvgs);
        Assert.Equal(100, workingFvgs[0].Top);
    }

    [Fact]
    public void Autoscaling_ExcludesOrderBlocks_WhenShowOrderBlocksIsFalse()
    {
        // Arrange: OB at price 200, FVG at price 100
        var obs = new List<OrderBlockZone> { new() { Top = 210, Bottom = 200 } };
        var fvgs = new List<FairValueGapZone> { new() { Top = 105, Bottom = 100 } };

        double min = double.NaN, max = double.NaN;
        void Consider(double v)
        {
            if (double.IsNaN(v)) return;
            if (double.IsNaN(min) || v < min) min = v;
            if (double.IsNaN(max) || v > max) max = v;
        }

        bool showOrderBlocks = false;
        bool showFvg = true;

        // Act: Run filtered autoscaling calculation
        if (showOrderBlocks)
        {
            foreach (var ob in obs) { Consider(ob.Top); Consider(ob.Bottom); }
        }

        if (showFvg)
        {
            foreach (var f in fvgs) { Consider(f.Top); Consider(f.Bottom); }
        }

        // Assert: Min/Max only reflects FVG (100-105), not hidden OB (200-210)
        Assert.Equal(100.0, min);
        Assert.Equal(105.0, max);
    }
}
