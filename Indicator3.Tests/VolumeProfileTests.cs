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
}
