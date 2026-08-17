namespace SmartMoneyConcepts;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using TradingPlatform.BusinessLayer;

public partial class SmartMoneyConceptsIndicator
{
    // ── Volume Profile storage & cache ────────────────────────────────────────
    private SwingProfile? _developingProfile;
    private readonly ConcurrentDictionary<string, SwingProfile> _swingProfileCache = new();

    // ── Volume Profile computation ────────────────────────────────────────────
    // Profiles are rebuilt whenever:
    //   • The platform signals VolumeAnalysisData_Loaded() (async load done), or
    //   • A new pivot flip is confirmed in UpdatePsarZigZag() and data is ready.

    private bool IsVolumeAnalysisCalculating()
    {
        if (this.HistoricalData == null)
            return true;
        var progress = this.HistoricalData.VolumeAnalysisCalculationProgress;
        return progress != null && progress.State != VolumeAnalysisCalculationState.Finished;
    }

    /// <summary>
    /// Rebuilds all zigzag swing profiles from scratch using confirmed pivots.
    /// Safe to call any time after VolumeAnalysisData_Loaded.
    /// </summary>
    internal void RebuildProfiles()
    {
        if (this.HistoricalData == null || IsVolumeAnalysisCalculating())
            return;

        // _zzConfirmedPivots is a flat list of confirmed turning points
        for (int i = 0; i + 1 < _zzConfirmedPivots.Count; i++)
        {
            var p1 = new Pivot(_zzConfirmedPivots[i].Time, _zzConfirmedPivots[i].Price);
            var p2 = new Pivot(_zzConfirmedPivots[i + 1].Time, _zzConfirmedPivots[i + 1].Price);

            var profile = ComputeProfile(p1, p2);
            if (profile != null && profile.IsValid)
            {
                string key = GetProfileCacheKey(p1.Time, p2.Time);
                _swingProfileCache[key] = profile;
            }
        }

        _developingProfile = ComputeDevelopingProfile();
    }

    /// <summary>
    /// Dynamically updates the volume profile of the currently active developing swing leg.
    /// Called per-tick during ongoing swings to ensure live OB bounds and VWAP warnings
    /// reflect real-time volume flow.
    /// </summary>
    internal void UpdateDevelopingProfile()
    {
        if (this.HistoricalData == null || IsVolumeAnalysisCalculating() || !_zzHasPivot)
            return;

        _developingProfile = ComputeDevelopingProfile();
    }

    /// <summary>
    /// Retroactively enriches existing historical order blocks, fair value gaps,
    /// and structure segments with their corresponding swing profiles once
    /// Quantower finishes background VolumeAnalysisData loading.
    /// </summary>
    internal void RefreshZonesWithFootprintData()
    {
        if (this.HistoricalData == null || IsVolumeAnalysisCalculating())
            return;

        // 1. Refresh Order Blocks
        void RefreshObList(List<OrderBlockZone> list)
        {
            foreach (var ob in list)
            {
                DateTime startTime = ob.SwingStartTime != DateTime.MinValue ? ob.SwingStartTime : ob.OriginTime;
                var profile = GetOrBuildSwingProfile(startTime, ob.OriginTime);
                if (profile != null && profile.IsValid)
                {
                    ob.SwingPoc        = profile.Poc;
                    ob.SwingVwap       = profile.Vwap;
                    ob.SwingVah        = profile.ValueAreaHigh;
                    ob.SwingVal         = profile.ValueAreaLow;
                    ob.SwingPriceMin    = profile.PriceMin;
                    ob.SwingPriceMax    = profile.PriceMax;
                    ob.SwingTotalVolume = profile.TotalVolume;
                    ob.SwingLvn         = profile.LVN;
                    ob.SwingNetDelta    = profile.NetDelta;
                    ob.SwingDeltaRatio  = profile.DeltaRatio;
                    ob.HasSwingProfile  = true;

                    if (ObUseSwingValueArea)
                    {
                        ob.Top    = profile.ValueAreaHigh;
                        ob.Bottom = profile.ValueAreaLow;
                        ob.Avg    = profile.Vwap;

                        // Clamp to swing bounds
                        ob.Top    = Math.Min(ob.Top, profile.PriceMax);
                        ob.Bottom = Math.Max(ob.Bottom, profile.PriceMin);
                        if (ob.Top <= ob.Bottom)
                        {
                            ob.Top    = ob.OriginalTop;
                            ob.Bottom = ob.OriginalBottom;
                        }
                    }

                    // BUG 1 FIX: resolve the bar offset from the stored origin timestamp rather than
                    // the stale OriginAbsIdx, which becomes incorrect after historical data is prepended.
                    int originAbsIdxLive = FindBarIndexByTime(ob.OriginTime);
                    int offset = originAbsIdxLive >= 0 ? (this.Count - 1) - originAbsIdxLive : -1;
                    if (offset >= 0 && offset < this.Count)
                    {
                        var (b3, t3, tot) = GetMicroDeltaProfile(offset, this.Low(offset), this.High(offset));
                        double h = this.High(offset) - this.Low(offset);
                        if (ob.IsBullish && tot > 0 && b3 >= tot * (FortressDeltaThresholdPercent / 100.0))
                        {
                            ob.IsFortressOb = true;
                            ob.FortressLevel = this.Low(offset) + h / 3.0;
                        }
                        else if (!ob.IsBullish && tot < 0 && t3 <= 0 && Math.Abs(t3) >= Math.Abs(tot) * (FortressDeltaThresholdPercent / 100.0))
                        {
                            ob.IsFortressOb = true;
                            ob.FortressLevel = this.High(offset) - h / 3.0;
                        }
                    }

                    ob.IsDeltaRefined = true;
                }
            }
        }

        RefreshObList(_bullishObs);
        RefreshObList(_bearishObs);

        // 2. Refresh Fair Value Gaps
        void RefreshFvgList(List<FairValueGapZone> list, bool isBullish)
        {
            foreach (var fvg in list)
            {
                DateTime startTime = fvg.SwingStartTime != DateTime.MinValue ? fvg.SwingStartTime : fvg.OriginTime;
                if (startTime == fvg.OriginTime)
                    continue;

                DateTime t1 = startTime < fvg.OriginTime ? startTime : fvg.OriginTime;
                DateTime t2 = startTime < fvg.OriginTime ? fvg.OriginTime : startTime;

                var profile = GetOrBuildSwingProfile(t1, t2);
                if (profile != null && profile.IsValid)
                {
                    double gapMid = (fvg.Top + fvg.Bottom) / 2.0;
                    fvg.SwingVwap = profile.Vwap;
                    fvg.IsPremium = isBullish ? (gapMid > profile.Vwap) : (gapMid < profile.Vwap);

                    double gapVol = 0;
                    foreach (var kvp in profile.PriceLevels)
                    {
                        if (kvp.Key >= fvg.Bottom && kvp.Key <= fvg.Top)
                            gapVol += kvp.Value;
                    }
                    fvg.GapVolumeRatio = profile.TotalVolume > 0 ? (gapVol / profile.TotalVolume) : 0;

                    if (!double.IsNaN(profile.LVN) && fvg.Bottom <= profile.LvnZoneHigh && fvg.Top >= profile.LvnZoneLow)
                    {
                        fvg.GapLvnMidpoint = profile.LVN;
                        fvg.IsLvnVacuum = true;
                    }
                    if (fvg.GapVolumeRatio <= (FvgVacuumVolumeThresholdPercent / 100.0))
                        fvg.IsVolumeVacuum = true;

                    fvg.TargetHvnPrice = profile.Poc;
                }
            }
        }

        RefreshFvgList(_bullishFvgs, true);
        RefreshFvgList(_bearishFvgs, false);

        // 3. Refresh Structure Segments
        void RefreshSegments(List<StructureSegment> segments, bool isBullish)
        {
            for (int i = segments.Count - 1; i >= 0; i--)
            {
                var seg = segments[i];
                if (seg.X1 >= seg.X2)
                    continue;

                var profile = GetOrBuildSwingProfile(seg.X1, seg.X2);
                if (profile != null && profile.IsValid)
                {
                    seg.SegmentPoc        = profile.Poc;
                    seg.SegmentVwap       = profile.Vwap;
                    seg.SegmentNetDelta   = profile.NetDelta;
                    seg.SegmentDeltaRatio = profile.DeltaRatio;
                    seg.HasSegmentProfile = true;
                    seg.BarCount          = Math.Max(1, CountBarsBetween(seg.X1, seg.X2));
                }
            }

            // Evaluate CVD Divergences across confirmed historical structure legs (solid BOS breaks only)
            for (int i = 0; i < segments.Count; i++)
            {
                var curr = segments[i];
                if (curr.Style != DashStyle.Solid || curr.Text != "BOS" || !curr.HasSegmentProfile || curr.BarCount <= 0)
                    continue;

                StructureSegment? prev = null;
                for (int j = i + 1; j < segments.Count; j++)
                {
                    if (segments[j].Style == DashStyle.Solid && segments[j].Text == "BOS" &&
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

                    if (isBullish)
                    {
                        // Higher high in price with lower normalized buying aggression = Bearish CVD Div
                        if (currNormDelta < prevNormDelta)
                            curr.CvdDivergenceLabel = $"{curr.Text} (Bearish CVD Div)";
                        else
                            curr.CvdDivergenceLabel = "";
                    }
                    else
                    {
                        // Lower low in price with higher (less negative) normalized aggression = Bullish CVD Div
                        if (currNormDelta > prevNormDelta)
                            curr.CvdDivergenceLabel = $"{curr.Text} (Bullish CVD Div)";
                        else
                            curr.CvdDivergenceLabel = "";
                    }
                }
                else
                {
                    curr.CvdDivergenceLabel = "";
                }
            }
        }

        RefreshSegments(_bullSegments, true);
        RefreshSegments(_bearSegments, false);
    }

    /// <summary>
    /// Computes the volume profile for the active developing leg
    /// from the last confirmed pivot to the latest available bar.
    /// </summary>
    internal SwingProfile? ComputeDevelopingProfile()
    {
        if (!_zzHasPivot || this.HistoricalData == null || this.HistoricalData.Count == 0 || IsVolumeAnalysisCalculating())
            return null;

        DateTime latestTime = this.Count > 0
            ? this.Time(0)
            : this.HistoricalData[this.HistoricalData.Count - 1, SeekOriginHistory.Begin].TimeLeft;

        var startPivot = new Pivot(_zzLastPivotTime, _zzLastPivotVal);
        var endPivot   = new Pivot(latestTime, _zzExtremeVal);

        var profile = ComputeProfile(startPivot, endPivot);
        if (profile != null)
        {
            profile.TimeEnd = latestTime;
        }

        return profile;
    }

    private static string GetProfileCacheKey(DateTime t1, DateTime t2)
    {
        DateTime start = t1 < t2 ? t1 : t2;
        DateTime end   = t1 < t2 ? t2 : t1;
        return $"{start.Ticks}_{end.Ticks}";
    }

    /// <summary>
    /// Retrieves a cached swing profile or builds one for the specified time range.
    /// </summary>
    internal SwingProfile? GetOrBuildSwingProfile(DateTime tStart, DateTime tEnd, double pMin = double.NaN, double pMax = double.NaN)
    {
        string key = GetProfileCacheKey(tStart, tEnd);
        if (_swingProfileCache.TryGetValue(key, out var cached) && cached != null && cached.IsValid)
            return cached;

        if (this.HistoricalData == null || IsVolumeAnalysisCalculating())
            return null;

        if (double.IsNaN(pMin) || double.IsNaN(pMax))
        {
            // Auto-resolve price min/max from bars in range
            pMin = double.MaxValue;
            pMax = double.MinValue;
            DateTime start = tStart < tEnd ? tStart : tEnd;
            DateTime end   = tStart < tEnd ? tEnd : tStart;

            int count = this.HistoricalData.Count;
            int idx1 = FindBarIndexByTime(start);
            int idx2 = FindBarIndexByTime(end);

            int minIdx = idx1 >= 0 ? idx1 : 0;
            int maxIdx = idx2 >= 0 ? idx2 : count - 1;
            if (minIdx > maxIdx) { int tmp = minIdx; minIdx = maxIdx; maxIdx = tmp; }

            for (int idx = minIdx; idx <= maxIdx; idx++)
            {
                IHistoryItem bar;
                try { bar = this.HistoricalData[idx, SeekOriginHistory.Begin]; } catch { continue; }
                if (bar.TimeLeft >= start && bar.TimeLeft <= end)
                {
                    double low = bar is HistoryItemBar b ? b.Low : bar[PriceType.Low];
                    double high = bar is HistoryItemBar b2 ? b2.High : bar[PriceType.High];
                    if (low < pMin) pMin = low;
                    if (high > pMax) pMax = high;
                }
            }
            if (pMin == double.MaxValue || pMax == double.MinValue)
                return null;
        }

        var profile = ComputeProfile(new Pivot(tStart, pMin), new Pivot(tEnd, pMax));
        if (profile != null && profile.IsValid)
        {
            _swingProfileCache[key] = profile;
        }
        return profile;
    }

    /// <summary>
    /// Aggregates per-price-level volume and delta between two pivots,
    /// calculates chronological A-VWAP + StdDev series, POC, Value Area (VAH/VAL),
    /// and performs Gaussian KDE + topological valley scanning for LVN detection.
    /// </summary>
    private SwingProfile? ComputeProfile(Pivot a, Pivot b)
    {
        DateTime tStart = a.Time < b.Time ? a.Time : b.Time;
        DateTime tEnd   = a.Time < b.Time ? b.Time : a.Time;
        double   pMin   = Math.Min(a.Price, b.Price);
        double   pMax   = Math.Max(a.Price, b.Price);

        var levels = new SortedDictionary<double, double>();
        var deltaLevels = new SortedDictionary<double, double>();
        var barList = new List<IHistoryItem>();

        // Walk HistoricalData in chronological order (bounded by binary search).
        int count = this.HistoricalData.Count;
        int idx1 = FindBarIndexByTime(tStart);
        int idx2 = FindBarIndexByTime(tEnd);
        int minIdx = idx1 >= 0 ? idx1 : 0;
        int maxIdx = idx2 >= 0 ? idx2 : count - 1;
        if (minIdx > maxIdx) { int tmp = minIdx; minIdx = maxIdx; maxIdx = tmp; }

        for (int idx = minIdx; idx <= maxIdx; idx++)
        {
            IHistoryItem bar;
            try { bar = this.HistoricalData[idx, SeekOriginHistory.Begin]; } catch { continue; }
            DateTime barTime = bar.TimeLeft;

            if (barTime < tStart || barTime > tEnd)
                continue;

            // Session filtering (Time of Day context)
            if (EnableSessionFiltering && !IsBarInAllowedSessions(barTime))
                continue;

            barList.Add(bar);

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
            double bHigh = bar is HistoryItemBar hib1 ? hib1.High : bar[PriceType.High];
            double bLow  = bar is HistoryItemBar hib2 ? hib2.Low  : bar[PriceType.Low];
            double bClose = bar is HistoryItemBar hib3 ? hib3.Close : bar[PriceType.Close];
            double typicalPrice = (bHigh + bLow + bClose) / 3.0;
            double vol = 0;

            if (bar.VolumeAnalysisData?.Total != null)
                vol = bar.VolumeAnalysisData.Total.Volume;
            else if (bar is HistoryItemBar hb)
                vol = hb.Volume;
            else
                vol = bar[PriceType.Volume];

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
        var prices = new List<double>(levels.Keys); // sorted ascending
        int pocIdx = prices.IndexOf(poc);
        var (valIdx, vahIdx) = ComputeValueArea(prices, levels, pocIdx, totalVol, ValueAreaPercent);

        double val = prices[valIdx];
        double vah = prices[vahIdx];
        double finalVwap = cumVolume > 0 ? (cumPriceVol / cumVolume) : (pMin + pMax) / 2.0;

        // ── KDE smoothing + robust topological LVN detection ─────────────────
        var smoothed  = ComputeSmoothedProfile(prices, levels, LvnKdeBandwidth);
        var lvnResult = DetectLvn(prices, smoothed, valIdx, vahIdx, poc, LvnProminenceFraction, LvnMinWidthTicks);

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

    internal static (int valIdx, int vahIdx) ComputeValueArea(
        List<double> prices,
        SortedDictionary<double, double> levels,
        int pocIdx,
        double totalVol,
        double valueAreaPercent)
    {
        if (prices.Count == 0 || pocIdx < 0 || pocIdx >= prices.Count)
            return (0, 0);

        double targetVol = totalVol * (valueAreaPercent / 100.0);
        double maxVol = levels[prices[pocIdx]];
        double accumulatedVol = maxVol;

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

        int valIdx = Math.Max(0, downIdx + 1);
        int vahIdx = Math.Min(prices.Count - 1, upIdx - 1);
        return (valIdx, vahIdx);
    }

    // ── Layer 1: Gaussian KDE smoothing ──────────────────────────────────────
    internal static List<(double Price, double SmoothedVol)> ComputeSmoothedProfile(
        List<double>                     prices,
        SortedDictionary<double, double> levels,
        double                           kdeBandwidth = 2.0)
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

        double sigmaIdx = Math.Max(1.0, Math.Min(kdeBandwidth, n / 3.0));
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
    internal static (double midpoint, double zoneLow, double zoneHigh) DetectLvn(
        List<double>                             prices,
        List<(double Price, double SmoothedVol)> smoothed,
        int    valIdx,
        int    vahIdx,
        double poc,
        double prominenceFraction = 0.25,
        int    minWidthTicks = 3)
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

        double maxAllowedFloor = prominenceFraction * maxSmoothed;
        double minRequiredProm = prominenceFraction * maxSmoothed;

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
            while (start > 0 && smoothed[start - 1].SmoothedVol <= zoneThreshold)
                start--;

            int end = i;
            while (end < n - 1 && smoothed[end + 1].SmoothedVol <= zoneThreshold)
                end++;

            valleys.Add((i, prominence, start, end));
        }

        int bestStart = -1, bestEnd = -1;
        double bestScore = -1;

        foreach (var valley in valleys)
        {
            int width = valley.endIdx - valley.startIdx + 1;
            if (width < minWidthTicks)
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

    internal static double EstimateMedianTickSpacing(List<double> prices)
    {
        if (prices.Count < 2) return 1.0;
        var gaps = new List<double>(prices.Count - 1);
        for (int i = 1; i < prices.Count; i++)
            gaps.Add(prices[i] - prices[i - 1]);
        gaps.Sort();
        return gaps[gaps.Count / 2];
    }

    // ── Micro-structure & Session Helpers ─────────────────────────────────────

    /// <summary>
    /// Evaluates the delta profile across the origin candle divided into thirds.
    /// </summary>
    internal (double bottomThirdDelta, double topThirdDelta, double totalDelta) GetMicroDeltaProfile(int originOffset, double candleLow, double candleHigh)
    {
        if (originOffset < 0 || originOffset >= this.Count)
            return (0, 0, 0);

        double height = candleHigh - candleLow;
        if (height <= 0)
            return (0, 0, 0);

        IHistoryItem? bar = null;
        if (this.HistoricalData != null)
        {
            int idx = FindBarIndexByTime(this.Time(originOffset));
            if (idx >= 0)
            {
                try { bar = this.HistoricalData[idx, SeekOriginHistory.Begin]; } catch { }
            }
        }

        var priceLevels = bar?.VolumeAnalysisData?.PriceLevels;
        if (priceLevels != null && priceLevels.Count > 0)
        {
            double tickSize = this.Symbol?.TickSize ?? 0;
            double tol = tickSize > 0 ? tickSize * 0.5 : 1e-6;

            double oneThird = height / 3.0;
            double bottomBoundary = candleLow + oneThird;
            double topBoundary = candleHigh - oneThird;

            double bottomThirdDelta = 0;
            double topThirdDelta = 0;
            double totalDelta = 0;

            foreach (var kvp in priceLevels)
            {
                double price = kvp.Key;
                if (price < candleLow - tol || price > candleHigh + tol)
                    continue;

                double delta = kvp.Value.Delta * (InvertDeltaSign ? -1.0 : 1.0);
                totalDelta += delta;

                if (price <= bottomBoundary)
                    bottomThirdDelta += delta;
                else if (price >= topBoundary)
                    topThirdDelta += delta;
            }

            return (bottomThirdDelta, topThirdDelta, totalDelta);
        }

        // Fallback: If granular PriceLevels dictionary is not yet computed, check bar-level Total delta or volume
        double barDelta = 0;
        if (bar?.VolumeAnalysisData?.Total != null)
        {
            barDelta = bar.VolumeAnalysisData.Total.Delta * (InvertDeltaSign ? -1.0 : 1.0);
        }
        else
        {
            double bRange = this.High(originOffset) - this.Low(originOffset);
            if (bRange > 0)
            {
                double dir = (this.Close(originOffset) - this.Open(originOffset)) / bRange;
                barDelta = dir * this.Volume(originOffset) * (InvertDeltaSign ? -1.0 : 1.0);
            }
        }

        double half = barDelta * 0.5;
        return (half, half, barDelta);
    }

    /// <summary>
    /// Returns true if granular footprint PriceLevels exist for the bar at originOffset.
    /// </summary>
    internal bool HasFootprintData(int originOffset)
    {
        if (originOffset < 0 || originOffset >= this.Count || this.HistoricalData == null)
            return false;
        try
        {
            int idx = FindBarIndexByTime(this.Time(originOffset));
            if (idx < 0) return false;
            var bar = this.HistoricalData[idx, SeekOriginHistory.Begin];
            var priceLevels = bar?.VolumeAnalysisData?.PriceLevels;
            return priceLevels != null && priceLevels.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Checks whether a given UTC bar time falls within the configured trading sessions.
    /// </summary>
    internal bool IsBarInAllowedSessions(DateTime barTime)
    {
        if (!EnableSessionFiltering)
            return true;

        TimeSpan t = barTime.TimeOfDay;
        return IsTimeInWindow(t, SessionAsianHours)
            || IsTimeInWindow(t, SessionLondonHours)
            || IsTimeInWindow(t, SessionNyAmHours)
            || IsTimeInWindow(t, SessionNyPmHours);
    }

    /// <summary>
    /// Resolves the session tag name for a given bar time.
    /// </summary>
    internal string GetSessionName(DateTime barTime)
    {
        TimeSpan t = barTime.TimeOfDay;
        if (IsTimeInWindow(t, SessionNyAmHours)) return "NY AM";
        if (IsTimeInWindow(t, SessionNyPmHours)) return "NY PM";
        if (IsTimeInWindow(t, SessionLondonHours)) return "London";
        if (IsTimeInWindow(t, SessionAsianHours)) return "Asia";
        return "";
    }

    private static readonly string[] SessionTimeFormats = { @"hh\:mm", @"h\:mm", @"hh\:mm\:ss", @"h\:mm\:ss" };

    internal static bool TryParseSessionTime(string s, out TimeSpan time)
    {
        s = s.Trim();
        if (s == "24:00" || s == "24:00:00")
        {
            time = TimeSpan.FromHours(24);
            return true;
        }

        if (TimeSpan.TryParseExact(s, SessionTimeFormats, CultureInfo.InvariantCulture, out time))
            return true;

        if (TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out time))
            return true;

        return false;
    }

    internal static bool IsTimeInWindow(TimeSpan t, string windowStr)
    {
        if (string.IsNullOrWhiteSpace(windowStr))
            return false;

        var parts = windowStr.Split('-');
        if (parts.Length != 2)
            return false;

        if (TryParseSessionTime(parts[0], out var start) &&
            TryParseSessionTime(parts[1], out var end))
        {
            if (start <= end)
                return t >= start && t <= end;
            else
                return t >= start || t <= end; // Wraps midnight
        }

        return false;
    }
}
