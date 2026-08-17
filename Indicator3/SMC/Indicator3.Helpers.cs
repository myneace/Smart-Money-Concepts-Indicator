namespace SmartMoneyConcepts;

using System;
using TradingPlatform.BusinessLayer;
using System.Drawing;

public partial class SmartMoneyConceptsIndicator
{
    #region Helpers — true range / ATR series

    // True range at `offset` bars back (needs the close one bar further back, mirrors ta.tr).
    private double TrueRangeAt(int offset)
    {
        double h = this.High(offset);
        double l = this.Low(offset);
        if (offset + 1 <= this.Count - 1)
        {
            double prevClose = this.Close(offset + 1);
            double range = h - l;
            double a = Math.Abs(h - prevClose);
            double b = Math.Abs(l - prevClose);
            return Math.Max(range, Math.Max(a, b));
        }
        return h - l;
    }

    // Grows the ATR(200) series to the current bar and recomputes its last slot using Wilder's
    // RMA smoothing (equivalent to Pine's ta.atr(200)). Called on every OnUpdate — while the
    // current bar is still forming this recomputes the last slot in place (a "live" estimate,
    // mirroring Pine's default unconfirmed-bar recalculation); once a new bar starts, a fresh
    // slot is appended and the previous one is left as its final, confirmed value.
    private void UpdateAtrSeries()
    {
        while (_atrSeries.Count < this.Count)
            _atrSeries.Add(double.NaN);

        if (_atrSeries.Count > 0 && double.IsNaN(_atrSeries[0]))
            _atrSeries[0] = TrueRangeAt(this.Count - 1);

        int i = this.Count - 1;
        double tr = TrueRangeAt(0);
        double prevAtr = i > 0 ? _atrSeries[i - 1] : double.NaN;

        _atrSeries[i] = double.IsNaN(prevAtr) ? tr : prevAtr + (tr - prevAtr) / AtrPeriod;
    }

    // ATR(200) value at `offset` bars back (Pine's atr[offset]).
    private double AtrAt(int offset)
    {
        int idx = this.Count - 1 - offset;
        if (idx < 0 || idx >= _atrSeries.Count)
            return double.NaN;
        return _atrSeries[idx];
    }

    #endregion

    #region Helpers — pivots, extreme search, bar timing

    // Symmetric-window pivot check, equivalent in spirit to ta.pivothigh(high, len, len):
    // is the bar `len` bars back the (tied-)highest high across the `2*len+1`-bar window
    // centered on it?
    private bool IsPivotHigh(int len)
    {
        if (this.Count < 2 * len + 1)
            return false;

        double candidate = this.High(len);
        for (int i = 0; i <= 2 * len; i++)
        {
            if (i == len) continue;
            if (this.High(i) > candidate)
                return false;
        }
        return true;
    }

    private bool IsPivotLow(int len)
    {
        if (this.Count < 2 * len + 1)
            return false;

        double candidate = this.Low(len);
        for (int i = 0; i <= 2 * len; i++)
        {
            if (i == len) continue;
            if (this.Low(i) < candidate)
                return false;
        }
        return true;
    }

    // Equivalent of the Pine `find()` method (the `sweep` branch is never actually exercised by
    // the original script — every call site passes sweep = false — so this always scans back
    // to `_structureLocIdx`, matching Pine's `ms.loc`-based branch only).
    // Returns the OFFSET (bars back from the current bar) of the most extreme high (useMax) or
    // low (!useMax) since the structure origin, with the original's one-bar "useOb" nudge.
    private int FindExtremeOffset(bool useMax, bool useOb)
    {
        int currentIdx = this.Count - 1;
        int diff = currentIdx - _structureLocIdx;
        int maxOffset = (diff - 1) > 0 ? diff - 1 : diff;
        if (maxOffset < 0) maxOffset = 0;

        double extreme = useMax ? double.MinValue : double.MaxValue;
        int idx = 0;
        for (int i = 0; i <= maxOffset && i <= currentIdx; i++)
        {
            double v = useMax ? this.High(i) : this.Low(i);
            if (useMax ? v > extreme : v < extreme)
            {
                extreme = v;
                idx = i;
            }
        }

        if (useOb)
        {
            int adjOffset = idx + 1;
            if (adjOffset <= currentIdx && adjOffset <= diff)
            {
                double adjacent = useMax ? this.High(adjOffset) : this.Low(adjOffset);
                if ((useMax && adjacent >= extreme) || (!useMax && adjacent <= extreme))
                    idx = adjOffset;
            }
        }

        return idx;
    }

    // Duration of one bar, used to extend still-open zones/lines a little past the current bar
    // (mirrors Pine's `right = time + 1`). Falls back to a zero span until two bars exist.
    private TimeSpan GetBarDuration()
    {
        if (this.Count < 2)
            return TimeSpan.Zero;
        TimeSpan span = this.Time(0) - this.Time(1);
        return span > TimeSpan.Zero ? span : TimeSpan.Zero;
    }

    // Converts an absolute bar index (as stored in _structureLocIdx etc.) back to a DateTime.
    private DateTime TimeAt(int absoluteIdx)
    {
        int offset = (this.Count - 1) - absoluteIdx;
        if (offset < 0) offset = 0;
        if (offset >= this.Count) offset = Math.Max(0, this.Count - 1);
        return this.Time(offset);
    }

    #endregion

    #region Helpers — delta peak price from cluster/footprint data

    // Returns the price level (from this bar's footprint PriceLevels) at which the
    // buy-side (wantPositive = true, positive Delta) or sell-side (wantPositive = false,
    // negative Delta) imbalance was strongest.
    //
    // absoluteBarIdx  – absolute bar index stored in fields like _structureLocIdx;
    //                   converted to a SeekOriginHistory.Begin index via (Count-1 - offset)
    //                   convention.  We store it as Count-1 - offset so we pass it directly.
    //
    // Returns double.NaN when:
    //   • HistoricalData is null / data not yet loaded
    //   • The bar has no PriceLevels (feed does not supply order-flow data)
    //   • No level has a delta in the requested direction
    //
    // In all NaN cases the caller keeps its existing OHLC-derived boundaries.
    private double GetPeakDeltaPrice(int absoluteBarIdx, bool wantPositive)
    {
        if (this.HistoricalData == null || this.Count == 0)
            return double.NaN;

        // absoluteBarIdx is stored in the Pine-style "count from 0" convention;
        // SeekOriginHistory.Begin expects the same index.
        IHistoryItem bar;
        try
        {
            bar = this.HistoricalData[absoluteBarIdx, SeekOriginHistory.Begin];
        }
        catch
        {
            return double.NaN;
        }

        var priceLevels = bar?.VolumeAnalysisData?.PriceLevels;
        if (priceLevels == null || priceLevels.Count == 0)
            return double.NaN;

        double peakDelta = wantPositive ? double.MinValue : double.MaxValue;
        double peakPrice = double.NaN;
        bool found = false;

        foreach (var kvp in priceLevels)
        {
            double delta = kvp.Value.Delta;
            if (wantPositive)
            {
                if (delta > 0 && delta > peakDelta)
                {
                    peakDelta = delta;
                    peakPrice = kvp.Key;
                    found = true;
                }
            }
            else
            {
                if (delta < 0 && delta < peakDelta)
                {
                    peakDelta = delta;
                    peakPrice = kvp.Key;
                    found = true;
                }
            }
        }

        return found ? peakPrice : double.NaN;
    }

    // Helper to find the index of a bar in HistoricalData using its unique timestamp.
    // This is robust against scrolling, sub-bar timestamp offsets, and dynamically prepended chart history.
    private int FindBarIndexByTime(DateTime time)
    {
        if (this.HistoricalData == null)
            return -1;

        int count = this.HistoricalData.Count;
        int low = 0;
        int high = count - 1;
        int floorIdx = -1;

        while (low <= high)
        {
            int mid = low + (high - low) / 2;
            IHistoryItem midBar;
            try
            {
                midBar = this.HistoricalData[mid, SeekOriginHistory.Begin];
            }
            catch
            {
                return -1;
            }

            if (midBar == null)
                return -1;

            DateTime midTimeLeft = midBar.TimeLeft;

            if (midTimeLeft == time)
                return mid;

            if (midTimeLeft < time)
            {
                floorIdx = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return floorIdx >= 0 ? floorIdx : (count > 0 ? 0 : -1);
    }

    private int CountBarsBetween(DateTime t1, DateTime t2)
    {
        if (this.HistoricalData == null || this.Count == 0)
            return 1;

        int idx1 = FindBarIndexByTime(t1);
        int idx2 = FindBarIndexByTime(t2);

        if (idx1 >= 0 && idx2 >= 0)
            return Math.Max(1, Math.Abs(idx2 - idx1));

        TimeSpan dur = GetBarDuration();
        if (dur > TimeSpan.Zero)
        {
            double bars = Math.Abs((t2 - t1).TotalSeconds / dur.TotalSeconds);
            return Math.Max(1, (int)Math.Round(bars));
        }

        return 1;
    }

    #endregion

    #region Helpers — mitigation source

    private double MitigationTestPrice(SmcMitigationSource source, bool testingUpperBreak)
    {
        // testingUpperBreak = true  -> price testing UP through a level (use High/Close-max side)
        // testingUpperBreak = false -> price testing DOWN through a level (use Low/Close-min side)
        return source switch
        {
            SmcMitigationSource.Wick => testingUpperBreak ? this.High(0) : this.Low(0),
            SmcMitigationSource.Close => testingUpperBreak
                ? Math.Max(this.Close(0), this.Open(0))
                : Math.Min(this.Close(0), this.Open(0)),
            _ => double.NaN // Average handled by the caller since it needs the zone's own avg
        };
    }

    #endregion

    #region Bar timing / pivot bookkeeping / candle coloring

    // Once-per-new-bar equivalent of the ph/pl unshift + invalidation logic. Only index 0 of the
    // Pine pivot arrays is ever read anywhere in the source, so a single "most recent valid
    // pivot" slot per side is behaviourally equivalent to the original arrays.
    private void UpdatePivots()
    {
        if (IsPivotHigh(SwingLength))
        {
            _pivotHighAbsIdx = (this.Count - 1) - SwingLength;
            _pivotHighTime = this.Time(SwingLength);
            _pivotHighPrice = this.High(SwingLength);
        }
        if (IsPivotLow(SwingLength))
        {
            _pivotLowAbsIdx = (this.Count - 1) - SwingLength;
            _pivotLowTime = this.Time(SwingLength);
            _pivotLowPrice = this.Low(SwingLength);
        }

        if (_pivotHighPrice.HasValue && this.High(0) > _pivotHighPrice.Value)
            _pivotHighPrice = null;
        if (_pivotLowPrice.HasValue && this.Low(0) < _pivotLowPrice.Value)
            _pivotLowPrice = null;
    }

    private void ApplyCandleColor()
    {
        if (!ColorCandlesByTrend || _trend == 0)
            return;

        Color baseColor = _trend == 1 ? BullishStructureColor : BearishStructureColor;
        Color final = _lastEventType == "bos" ? baseColor : DarkenColor(baseColor, 0.3);
        this.SetBarColor(final, 0);
    }

    private static Color DarkenColor(Color c, double factor)
    {
        int r = (int)Math.Round(c.R * (1 - factor));
        int g = (int)Math.Round(c.G * (1 - factor));
        int b = (int)Math.Round(c.B * (1 - factor));
        return Color.FromArgb(255, Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255));
    }

    #endregion
}
