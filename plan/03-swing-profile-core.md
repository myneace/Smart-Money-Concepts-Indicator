# Phase 1 · Swing Profile Core — `ComputeProfile` + KDE LVN + A-VWAP Engine

> **Back:** [02 — Data Sources](02-data-sources.md) · **Next:** [04 — Models](04-models.md)

---

## 3.1 Defining a "Swing"

A swing is any leg between two consecutive confirmed ZigZag pivots (PSAR ZigZag mode). Specifically:

- **Bullish swing:** From a confirmed ZigZag LOW (`_zzLastConfirmedLow`) to the next confirmed ZigZag HIGH.
- **Bearish swing:** From a confirmed ZigZag HIGH (`_zzLastConfirmedHigh`) to the next confirmed ZigZag LOW.
- **Developing swing:** From the last confirmed ZigZag pivot to the active real-time bar (`HistoricalData[0]`).

---

## 3.2 Volume Profile Engine Implementation

**File:** [`SMC/Indicator3.VolumeProfile.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.VolumeProfile.cs) *(or `Indicator3.Helpers.cs`)*

Adopted directly from the verified reference implementation in [`Indicator1.VolumeProfile.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator1/Indicator1/ZigZag/Indicator1.VolumeProfile.cs):

```csharp
namespace SMCIndicatorProject;

using System;
using System.Collections.Generic;
using TradingPlatform.BusinessLayer;

public partial class Indicator3
{
    // ── Volume Profile computation ────────────────────────────────────────────
    // Profiles are rebuilt whenever:
    //   • The platform signals VolumeAnalysisData_Loaded() (async load done), or
    //   • A new pivot flip is confirmed in UpdateZigZag() and data is ready.

    /// <summary>
    /// Rebuilds all zigzag swing profiles from scratch using confirmed pivots.
    /// Safe to call any time after VolumeAnalysisData_Loaded.
    /// </summary>
    internal void RebuildProfiles()
    {
        if (this.HistoricalData == null)
            return;

        var progress = this.HistoricalData.VolumeAnalysisCalculationProgress;
        if (progress == null || progress.State != VolumeAnalysisCalculationState.Finished)
            return;

        var newProfiles = new List<SwingProfile>();

        for (int i = 0; i + 1 < confirmedPivots.Count; i++)
        {
            var profile = ComputeProfile(confirmedPivots[i], confirmedPivots[i + 1]);
            if (profile != null && profile.IsValid)
                newProfiles.Add(profile);
        }

        swingProfiles = newProfiles;
        developingProfile = ComputeDevelopingProfile();
    }

    /// <summary>
    /// Computes the volume profile for the active developing leg
    /// from the last confirmed pivot to the latest available bar.
    /// </summary>
    internal SwingProfile ComputeDevelopingProfile()
    {
        if (!zzHasPivot || this.HistoricalData == null || this.HistoricalData.Count == 0)
            return null;

        var progress = this.HistoricalData.VolumeAnalysisCalculationProgress;
        if (progress == null || progress.State != VolumeAnalysisCalculationState.Finished)
            return null;

        var startPivot = new Pivot(zzLastPivotTime, zzLastPivotVal);
        var endPivot   = new Pivot(this.HistoricalData[0].TimeLeft, zzExtremeVal);

        var profile = ComputeProfile(startPivot, endPivot);
        if (profile != null)
        {
            profile.TimeEnd = zzExtremeTime;
        }

        return profile;
    }

    /// <summary>
    /// Aggregates per-price-level volume and delta between two pivots,
    /// calculates chronological A-VWAP + StdDev series, POC, Value Area (VAH/VAL),
    /// and performs Gaussian KDE + topological valley scanning for LVN detection.
    /// </summary>
    private SwingProfile ComputeProfile(Pivot a, Pivot b)
    {
        DateTime tStart = a.Time < b.Time ? a.Time : b.Time;
        DateTime tEnd   = a.Time < b.Time ? b.Time : a.Time;
        double   pMin   = Math.Min(a.Price, b.Price);
        double   pMax   = Math.Max(a.Price, b.Price);

        var levels = new SortedDictionary<double, double>();
        var deltaLevels = new SortedDictionary<double, double>();
        var barList = new List<HistoryItemBar>();

        // Walk HistoricalData (index 0 = newest bar).
        // Iterate in chronological order (from count-1 down to 0).
        int count = this.HistoricalData.Count;
        for (int idx = count - 1; idx >= 0; idx--)
        {
            var bar = this.HistoricalData[idx];
            DateTime barTime = bar.TimeLeft;

            if (barTime < tStart || barTime > tEnd)
                continue;

            // Session filtering (Time of Day context)
            if (EnableSessionFiltering && !IsBarInAllowedSessions(barTime))
                continue;

            if (bar is HistoryItemBar barItem)
                barList.Add(barItem);

            var volData = bar.VolumeAnalysisData;
            if (volData == null)
                continue;

            var barLevels = volData.PriceLevels;
            if (barLevels == null)
                continue;

            foreach (var kvp in barLevels)
            {
                double price  = kvp.Key;
                double volume = kvp.Value.Volume;
                double delta  = kvp.Value.Delta * (InvertDeltaSign ? -1.0 : 1.0);

                if (volume <= 0)
                    continue;

                // Clamp price level strictly within the leg's price swing [pMin, pMax]
                if (price < pMin || price > pMax)
                    continue;

                if (levels.TryGetValue(price, out double existing))
                    levels[price] = existing + volume;
                else
                    levels[price] = volume;

                if (deltaLevels.TryGetValue(price, out double existingDelta))
                    deltaLevels[price] = existingDelta + delta;
                else
                    deltaLevels[price] = delta;
            }
        }

        if (levels.Count == 0)
            return null;

        // Calculate chronological Anchored VWAP points and running StdDev for this swing.
        var vwapPoints = new List<VwapPoint>();
        double cumPriceVol = 0;
        double cumPriceSqVol = 0;
        double cumVolume = 0;

        for (int i = 0; i < barList.Count; i++)
        {
            var bar = barList[i];
            double typicalPrice = (bar.High + bar.Low + bar.Close) / 3.0;
            double vol = 0;

            if (bar.VolumeAnalysisData?.Total != null)
                vol = bar.VolumeAnalysisData.Total.Volume;
            else
                vol = bar.Volume;

            if (vol <= 0)
            {
                double prevVwap = vwapPoints.Count > 0 ? vwapPoints[vwapPoints.Count - 1].Vwap : typicalPrice;
                double prevStd = vwapPoints.Count > 0 ? vwapPoints[vwapPoints.Count - 1].StdDev : 0;
                vwapPoints.Add(new VwapPoint(bar.TimeLeft, prevVwap, prevStd));
                continue;
            }

            cumPriceVol += typicalPrice * vol;
            cumPriceSqVol += typicalPrice * typicalPrice * vol;
            cumVolume += vol;

            double currentVwap = cumVolume > 0 ? (cumPriceVol / cumVolume) : typicalPrice;
            double variance = cumVolume > 0 ? (cumPriceSqVol / cumVolume - currentVwap * currentVwap) : 0;
            if (variance < 0) variance = 0;
            double stdDev = Math.Sqrt(variance);

            vwapPoints.Add(new VwapPoint(bar.TimeLeft, currentVwap, stdDev));
        }

        // ── POC: price level with the highest cumulative volume ───────────────
        double poc      = double.NaN;
        double maxVol   = 0;
        double totalVol = 0;
        double netDelta = 0;

        foreach (var kvp in levels)
        {
            totalVol += kvp.Value;
            if (kvp.Value > maxVol)
            {
                maxVol = kvp.Value;
                poc    = kvp.Key;
            }
        }

        if (double.IsNaN(poc) || totalVol == 0)
            return null;

        // Calculate max absolute delta and net delta
        double maxAbsDelta = 0;
        foreach (var kvp in deltaLevels)
        {
            netDelta += kvp.Value;
            double absDelta = Math.Abs(kvp.Value);
            if (absDelta > maxAbsDelta)
                maxAbsDelta = absDelta;
        }

        // ── Value Area: expand from POC outward until ValueAreaPercent reached ──
        double targetVol      = totalVol * (ValueAreaPercent / 100.0);
        double accumulatedVol = maxVol;

        var prices = new List<double>(levels.Keys); // sorted ascending
        int pocIdx = prices.IndexOf(poc);

        int upIdx   = pocIdx + 1;
        int downIdx = pocIdx - 1;

        while (accumulatedVol < targetVol && (upIdx < prices.Count || downIdx >= 0))
        {
            double upVol   = upIdx   < prices.Count ? levels[prices[upIdx]]   : 0;
            double downVol = downIdx >= 0            ? levels[prices[downIdx]] : 0;

            if (upVol >= downVol && upIdx < prices.Count)
            {
                accumulatedVol += upVol;
                upIdx++;
            }
            else if (downIdx >= 0)
            {
                accumulatedVol += downVol;
                downIdx--;
            }
            else if (upIdx < prices.Count)
            {
                accumulatedVol += upVol;
                upIdx++;
            }
        }

        int valIdx = Math.Max(0,               downIdx + 1);
        int vahIdx = Math.Min(prices.Count - 1, upIdx   - 1);

        double val = prices[valIdx];
        double vah = prices[vahIdx];
        double finalVwap = cumVolume > 0 ? (cumPriceVol / cumVolume) : (pMin + pMax) / 2.0;

        // ── KDE smoothing + robust topological LVN detection ─────────────────
        var smoothed  = ComputeSmoothedProfile(prices, levels);
        var lvnResult = DetectLvn(prices, smoothed, valIdx, vahIdx, poc);

        return new SwingProfile
        {
            TimeStart        = tStart,
            TimeEnd          = tEnd,
            PriceMin         = pMin,
            PriceMax         = pMax,
            Poc              = poc,
            ValueAreaHigh    = vah,
            ValueAreaLow     = val,
            Vwap             = finalVwap,
            NetDelta         = netDelta,
            TotalVolume      = totalVol,
            DeltaRatio       = totalVol > 0 ? netDelta / totalVol : 0,
            LVN              = lvnResult.midpoint,
            LvnZoneLow       = lvnResult.zoneLow,
            LvnZoneHigh      = lvnResult.zoneHigh,
            PriceLevels      = levels,
            DeltaLevels      = deltaLevels,
            SmoothedLevels   = smoothed,
            MaxVolume        = maxVol,
            MaxAbsoluteDelta = maxAbsDelta,
            VwapPoints       = vwapPoints,
            IsValid          = true
        };
    }

    // ── Layer 1: Gaussian KDE smoothing ──────────────────────────────────────
    private List<(double Price, double SmoothedVol)> ComputeSmoothedProfile(
        List<double>                     prices,
        SortedDictionary<double, double> levels)
    {
        int n = prices.Count;
        var result = new List<(double, double)>(n);

        if (n == 0) return result;
        if (n == 1)
        {
            result.Add((prices[0], levels[prices[0]]));
            return result;
        }

        double tickSpacing = EstimateMedianTickSpacing(prices);
        if (tickSpacing <= 0) tickSpacing = 1;

        double sigmaIdx = Math.Max(1.0, Math.Min(LvnKdeBandwidth, n / 3.0));
        int    halfK    = (int)Math.Ceiling(3.0 * sigmaIdx);

        int     kernelSize = 2 * halfK + 1;
        double[] weights   = new double[kernelSize];
        double   wSum      = 0;
        for (int k = -halfK; k <= halfK; k++)
        {
            double w = Math.Exp(-0.5 * (k / sigmaIdx) * (k / sigmaIdx));
            weights[k + halfK] = w;
            wSum += w;
        }
        for (int k = 0; k < kernelSize; k++)
            weights[k] /= wSum;

        double[] rawVol = new double[n];
        for (int i = 0; i < n; i++)
            rawVol[i] = levels.TryGetValue(prices[i], out double v) ? v : 0.0;

        for (int i = 0; i < n; i++)
        {
            double sv = 0;
            for (int k = -halfK; k <= halfK; k++)
            {
                int j = i + k;
                while (j < 0 || j >= n)
                {
                    if (j < 0)
                        j = -j;
                    else
                        j = 2 * (n - 1) - j;
                }
                sv += weights[k + halfK] * rawVol[j];
            }
            result.Add((prices[i], sv));
        }

        return result;
    }

    // ── Layer 2+3: Valley detection with prominence + width ───────────────────
    private (double midpoint, double zoneLow, double zoneHigh) DetectLvn(
        List<double>                             prices,
        List<(double Price, double SmoothedVol)> smoothed,
        int    valIdx,
        int    vahIdx,
        double poc)
    {
        var nan = (double.NaN, double.NaN, double.NaN);
        if (smoothed == null || smoothed.Count == 0)
            return nan;

        int n = smoothed.Count;
        valIdx = Math.Max(0, Math.Min(n - 1, valIdx));
        vahIdx = Math.Max(0, Math.Min(n - 1, vahIdx));
        if (valIdx > vahIdx) return nan;

        double maxSmoothed = 0;
        for (int i = valIdx; i <= vahIdx; i++)
            if (smoothed[i].SmoothedVol > maxSmoothed)
                maxSmoothed = smoothed[i].SmoothedVol;

        if (maxSmoothed <= 0) return nan;

        double maxAllowedFloor = LvnProminenceFraction * maxSmoothed;
        double minRequiredProm = LvnProminenceFraction * maxSmoothed;

        var valleys = new List<(int idx, double prominence, int startIdx, int endIdx)>();

        for (int i = valIdx; i <= vahIdx; i++)
        {
            double v = smoothed[i].SmoothedVol;
            if (v > maxAllowedFloor || prices[i] == poc)
                continue;

            double pLeft = v;
            for (int j = i - 1; j >= 0; j--)
            {
                if (smoothed[j].SmoothedVol < v) break;
                if (smoothed[j].SmoothedVol > pLeft) pLeft = smoothed[j].SmoothedVol;
            }

            double pRight = v;
            for (int j = i + 1; j < n; j++)
            {
                if (smoothed[j].SmoothedVol < v) break;
                if (smoothed[j].SmoothedVol > pRight) pRight = smoothed[j].SmoothedVol;
            }

            double prominence = Math.Min(pLeft, pRight) - v;
            if (prominence <= 0 || prominence < minRequiredProm)
                continue;

            double zoneThreshold = v + 0.3 * prominence;
            int start = i;
            while (start > 0 && smoothed[start - 1].SmoothedVol <= zoneThreshold && smoothed[start - 1].SmoothedVol >= v)
                start--;

            int end = i;
            while (end < n - 1 && smoothed[end + 1].SmoothedVol <= zoneThreshold && smoothed[end + 1].SmoothedVol >= v)
                end++;

            valleys.Add((i, prominence, start, end));
        }

        int bestStart = -1, bestEnd = -1;
        double bestScore = -1;

        foreach (var valley in valleys)
        {
            int width = valley.endIdx - valley.startIdx + 1;
            if (width < LvnMinWidthTicks)
                continue;

            bool containsPoc = false;
            for (int k = valley.startIdx; k <= valley.endIdx; k++)
            {
                if (prices[k] == poc) { containsPoc = true; break; }
            }
            if (containsPoc) continue;

            double score = valley.prominence * width;
            if (score > bestScore)
            {
                bestScore = score;
                bestStart = valley.startIdx;
                bestEnd   = valley.endIdx;
            }
        }

        if (bestStart < 0)
            return nan;

        double zoneLow  = prices[bestStart];
        double zoneHigh = prices[bestEnd];
        double midpoint = (zoneLow + zoneHigh) / 2.0;

        return (midpoint, zoneLow, zoneHigh);
    }

    private double EstimateMedianTickSpacing(List<double> prices)
    {
        if (prices.Count < 2) return 1.0;
        var gaps = new List<double>(prices.Count - 1);
        for (int i = 1; i < prices.Count; i++)
            gaps.Add(prices[i] - prices[i - 1]);
        gaps.Sort();
        return gaps[gaps.Count / 2];
    }
}
```

---

## 3.3 Lifecycle & Rebuilding Architecture

1. **Async Data Loading Event:** Hook into Quantower's `VolumeAnalysisData_Loaded()` event. When fired, verify `progress.State == VolumeAnalysisCalculationState.Finished` and trigger `RebuildProfiles()`.
2. **Pivot Flip Event:** In `UpdateZigZag()`, whenever a new pivot is confirmed, invoke `RebuildProfiles()`.
3. **Real-time Live Bar Updates:** On live incoming ticks, `developingProfile` is updated via `ComputeDevelopingProfile()`, ensuring live visual feedback without polluting historical caches.

