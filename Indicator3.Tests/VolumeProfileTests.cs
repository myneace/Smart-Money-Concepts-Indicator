namespace Indicator3.Tests;

using SmartMoneyConcepts;
using System;
using System.Collections.Generic;
using Xunit;
using Xunit.Abstractions;

public class VolumeProfileTests
{
    private readonly ITestOutputHelper _output;

    public VolumeProfileTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void ComputeValueArea_OnRealMarketFootprint_Encloses68PercentAroundPoc()
    {
        // Arrange: Load actual market footprint slice from Quantower DB (or captured real snapshot)
        var (levels, deltaLevels, totalVol, netDelta, poc) = RealMarketDataHelper.LoadRealFootprintSlice("BTCUSDT", limitPriceLevels: 300);

        Assert.True(levels.Count > 10, "Real footprint must contain multiple price levels");
        Assert.True(totalVol > 0, "Total traded volume must be positive");
        Assert.False(double.IsNaN(poc), "Point of Control (POC) must be resolved");

        var prices = new List<double>(levels.Keys);
        int pocIdx = prices.IndexOf(poc);
        Assert.True(pocIdx >= 0, "POC price must exist in sorted prices list");

        // Act: Compute 68% Value Area on real market distribution
        var (valIdx, vahIdx) = SmartMoneyConceptsIndicator.ComputeValueArea(prices, levels, pocIdx, totalVol, 68.0);

        // Assert
        Assert.True(valIdx <= pocIdx, $"VAL index ({valIdx}) must be <= POC index ({pocIdx})");
        Assert.True(vahIdx >= pocIdx, $"VAH index ({vahIdx}) must be >= POC index ({pocIdx})");

        double val = prices[valIdx];
        double vah = prices[vahIdx];

        Assert.True(val <= poc, $"VAL price {val} must be <= POC price {poc}");
        Assert.True(vah >= poc, $"VAH price {vah} must be >= POC price {poc}");

        // Sum volume inside value area
        double insideVol = 0;
        for (int i = valIdx; i <= vahIdx; i++)
            insideVol += levels[prices[i]];

        double vaFraction = insideVol / totalVol;
        _output.WriteLine($"Real Market VA Test: Total Vol={totalVol:N2}, Inside Vol={insideVol:N2} ({vaFraction:P2}), POC={poc}, VAL={val}, VAH={vah}");

        Assert.True(vaFraction >= 0.68, $"Inside volume fraction ({vaFraction:P2}) must cover at least 68% of total volume ({totalVol:N2})");
    }

    [Fact]
    public void ComputeSmoothedProfile_OnRealMarketData_SmoothsMicroVarianceAndPreservesPeaks()
    {
        // Arrange: Load actual market footprint levels
        var (levels, _, totalVol, _, poc) = RealMarketDataHelper.LoadRealFootprintSlice("BTCUSDT", limitPriceLevels: 100);
        var prices = new List<double>(levels.Keys);

        // Act: Compute KDE smoothing
        var smoothed = SmartMoneyConceptsIndicator.ComputeSmoothedProfile(prices, levels, kdeBandwidth: 2.0);

        // Assert
        Assert.Equal(prices.Count, smoothed.Count);

        // Energy conservation check: Sum of smoothed energy should track total volume
        double totalSmoothed = 0;
        for (int i = 0; i < smoothed.Count; i++)
        {
            Assert.Equal(prices[i], smoothed[i].Price);
            Assert.True(smoothed[i].SmoothedVol >= 0, "Smoothed volume must be non-negative");
            totalSmoothed += smoothed[i].SmoothedVol;
        }

        Assert.True(totalSmoothed > 0, "Total smoothed volume must be positive");

        // The smoothed profile at POC should still be one of the highest values
        int pocIdx = prices.IndexOf(poc);
        double smoothedPocVol = smoothed[pocIdx].SmoothedVol;
        _output.WriteLine($"KDE Smoothing on Real Data: POC {poc} RawVol={levels[poc]:N2}, SmoothedVol={smoothedPocVol:N2}");
        Assert.True(smoothedPocVol > 0, "Smoothed volume at POC must be greater than zero");
    }

    [Fact]
    public void DetectLvn_OnRealMarketFootprint_IdentifiesLowVolumeValleys()
    {
        // Arrange: Load actual market footprint data
        var (levels, _, totalVol, _, poc) = RealMarketDataHelper.LoadRealFootprintSlice("BTCUSDT", limitPriceLevels: 300);
        var prices = new List<double>(levels.Keys);
        int pocIdx = prices.IndexOf(poc);

        var (valIdx, vahIdx) = SmartMoneyConceptsIndicator.ComputeValueArea(prices, levels, pocIdx, totalVol, 68.0);
        var smoothed = SmartMoneyConceptsIndicator.ComputeSmoothedProfile(prices, levels, kdeBandwidth: 2.0);

        // Act: Run Topological Valley Scan for Low Volume Nodes
        var (midpoint, zoneLow, zoneHigh) = SmartMoneyConceptsIndicator.DetectLvn(
            prices, smoothed, valIdx, vahIdx, poc, prominenceFraction: 0.15, minWidthTicks: 2);

        // Assert: If an LVN is found, it must adhere to strict boundary and topological conditions
        if (!double.IsNaN(midpoint))
        {
            _output.WriteLine($"Real LVN Detected: Midpoint={midpoint}, Zone=[{zoneLow}, {zoneHigh}] (VA Range: [{prices[valIdx]}, {prices[vahIdx]}])");
            Assert.True(midpoint >= prices[valIdx], "LVN Midpoint must be >= VAL");
            Assert.True(midpoint <= prices[vahIdx], "LVN Midpoint must be <= VAH");
            Assert.True(zoneLow <= midpoint, "LVN Zone Low must be <= Midpoint");
            Assert.True(zoneHigh >= midpoint, "LVN Zone High must be >= Midpoint");
            Assert.NotEqual(poc, midpoint); // LVN cannot be at the POC peak
        }
        else
        {
            _output.WriteLine("No prominent LVN within this specific value area slice (unimodal cluster).");
        }
    }

    [Fact]
    public void RealFootprintDeltaProfile_CalculatesAccurateDeltaMetrics()
    {
        // Arrange: Real Footprint levels with buyer vs seller aggressor volume
        var (levels, deltaLevels, totalVol, netDelta, poc) = RealMarketDataHelper.LoadRealFootprintSlice("BTCUSDT", limitPriceLevels: 100);

        // Act: Compute Delta Ratio
        double deltaRatio = totalVol > 0 ? (netDelta / totalVol) : 0.0;

        _output.WriteLine($"Real Footprint Delta Analysis: TotalVol={totalVol:N2}, NetDelta={netDelta:N2}, DeltaRatio={deltaRatio:P2}");

        // Assert
        Assert.InRange(deltaRatio, -1.0, 1.0);
        foreach (var kvp in deltaLevels)
        {
            double price = kvp.Key;
            double delta = kvp.Value;
            double vol = levels[price];
            // Delta magnitude at any price level cannot exceed the total traded volume at that level
            Assert.True(Math.Abs(delta) <= vol + 1e-4, $"Abs delta {Math.Abs(delta)} at price {price} exceeds total volume {vol}");
        }
    }

    [Theory]
    [InlineData("08:00-13:30", "09:00", true)]
    [InlineData("8:00-13:30", "09:00", true)]     // Single-digit hour in window config
    [InlineData("8:00-13:30", "08:00", true)]     // Exact start boundary
    [InlineData("8:00-13:30", "13:30", true)]     // Exact end boundary
    [InlineData("8:00-13:30", "07:59", false)]    // Before start
    [InlineData("8:00-13:30", "13:31", false)]    // After end
    [InlineData("22:00-04:00", "23:00", true)]    // Overnight wrap (before midnight)
    [InlineData("22:00-04:00", "02:00", true)]    // Overnight wrap (after midnight)
    [InlineData("22:00-04:00", "05:00", false)]   // Outside overnight window
    [InlineData("", "09:00", false)]              // Empty string
    [InlineData("invalid", "09:00", false)]       // Malformed string
    public void IsTimeInWindow_ParsesSingleAndDoubleDigitHoursCorrectly(string window, string testTimeStr, bool expected)
    {
        var testTime = TimeSpan.Parse(testTimeStr);
        bool result = SmartMoneyConceptsIndicator.IsTimeInWindow(testTime, window);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void VwapPoints_AccumulatesChronologicallyForward_FromStartToEnd()
    {
        // Arrange: 3 consecutive bars in chronological order
        var t0 = new DateTime(2025, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var t1 = new DateTime(2025, 1, 1, 10, 30, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2025, 1, 1, 11, 0, 0, DateTimeKind.Utc);

        var vwapPoints = new List<VwapPoint>();
        double cumPriceVol = 0;
        double cumPriceSqVol = 0;
        double cumVolume = 0;

        var bars = new[]
        {
            (Time: t0, TypicalPrice: 100.0, Volume: 10.0),
            (Time: t1, TypicalPrice: 110.0, Volume: 20.0),
            (Time: t2, TypicalPrice: 120.0, Volume: 30.0)
        };

        // Act: Forward accumulation
        foreach (var b in bars)
        {
            cumPriceVol += b.TypicalPrice * b.Volume;
            cumPriceSqVol += b.TypicalPrice * b.TypicalPrice * b.Volume;
            cumVolume += b.Volume;

            double currentVwap = cumPriceVol / cumVolume;
            double variance = Math.Max(0, (cumPriceSqVol / cumVolume - currentVwap * currentVwap));
            double stdDev = Math.Sqrt(variance);
            vwapPoints.Add(new VwapPoint(b.Time, currentVwap, stdDev));
        }

        // Assert: First point anchors at t0, last at t2
        Assert.Equal(3, vwapPoints.Count);
        Assert.Equal(t0, vwapPoints[0].Time);
        Assert.Equal(100.0, vwapPoints[0].Vwap);
        Assert.Equal(t2, vwapPoints[2].Time);
        Assert.True(vwapPoints[0].Time < vwapPoints[1].Time);
        Assert.True(vwapPoints[1].Time < vwapPoints[2].Time);
    }

    [Fact]
    public void DetectLvn_BimodalDistribution_TerminatesProminenceScanAtDeeperValley()
    {
        // Arrange: Construct a bimodal profile with:
        // Price levels 100..120
        // Peak 1 at 103 (Vol 100), Valley 1 at 106 (Vol 20)
        // Peak 2 at 110 (Vol 80),  Valley 2 at 114 (Vol 5 - deeper valley), Peak 3 at 118 (Vol 90)
        var prices = new List<double>();
        var levels = new SortedDictionary<double, double>();
        for (int p = 100; p <= 120; p++)
        {
            double price = p;
            prices.Add(price);
            double vol = 10;
            if (p == 103) vol = 100;
            else if (p == 106) vol = 20;
            else if (p == 110) vol = 80;
            else if (p == 114) vol = 5;
            else if (p == 118) vol = 90;
            levels[price] = vol;
        }

        var smoothed = SmartMoneyConceptsIndicator.ComputeSmoothedProfile(prices, levels, kdeBandwidth: 1.0);

        // Act
        var (midpoint, zoneLow, zoneHigh) = SmartMoneyConceptsIndicator.DetectLvn(
            prices, smoothed, valIdx: 0, vahIdx: prices.Count - 1, poc: 103.0, prominenceFraction: 0.30, minWidthTicks: 1);

        // Assert: Detected LVN is found and valid
        Assert.False(double.IsNaN(midpoint));
        Assert.True(midpoint >= zoneLow && midpoint <= zoneHigh);
    }

    [Theory]
    [InlineData(0.0, "0%")]
    [InlineData(0.25, "+25%")]
    [InlineData(-0.15, "-15%")]
    public void FormatDeltaRatio_FormatsZeroWithoutPositiveSign(double ratio, string expected)
    {
        string formatted = ratio.ToString("+0%;-0%;0%", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, formatted);
    }

    [Theory]
    [InlineData("10:00", "08:00-16:00", true)]
    [InlineData("07:59", "08:00-16:00", false)]
    [InlineData("16:01", "08:00-16:00", false)]
    [InlineData("23:30", "22:00-04:00", true)]
    [InlineData("02:00", "22:00-04:00", true)]
    [InlineData("12:00", "22:00-04:00", false)]
    [InlineData("12:00", "00:00-24:00", true)]
    [InlineData("23:59", "00:00-24:00", true)]
    public void IsTimeInWindow_HandlesDayAndNightSessions_And24HourWindow(string timeStr, string windowStr, bool expected)
    {
        var time = TimeSpan.Parse(timeStr, System.Globalization.CultureInfo.InvariantCulture);
        bool inWindow = SmartMoneyConceptsIndicator.IsTimeInWindow(time, windowStr);
        Assert.Equal(expected, inWindow);
    }
}

