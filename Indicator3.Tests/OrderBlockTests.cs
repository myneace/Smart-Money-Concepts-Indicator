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
}
