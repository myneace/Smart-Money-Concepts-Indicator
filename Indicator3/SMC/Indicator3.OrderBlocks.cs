namespace SmartMoneyConcepts;

using System;
using System.Collections.Generic;

public partial class SmartMoneyConceptsIndicator
{
    #region Order block creation

    // Creates an order block zone positioned entirely from footprint delta data.
    // Mirrors Indicator2's hard-require pattern: if the cluster/footprint data for
    // the origin candle is not available (feed has no order-flow data, or data has
    // not finished loading yet), the OB is NOT created — there is no OHLC fallback.
    //
    // originAbsIdx  – absolute bar index (SeekOriginHistory.Begin) of the origin candle.
    // originOffset  – bars-back offset from the current bar (for OHLC candle sizing only).
    private bool CreateOrderBlock(List<OrderBlockZone> list, bool isBullish, double edgePrice, int originOffset, int originAbsIdx)
    {
        // Resolve the peak delta price first. Without it we have no valid zone.
        int idx = FindBarIndexByTime(this.Time(originOffset));
        if (idx < 0)
            return false;

        double peakDeltaPrice = GetPeakDeltaPrice(idx, wantPositive: isBullish);
        if (double.IsNaN(peakDeltaPrice))
            return false; // No delta data available — do not create an OHLC-derived fallback block.

        // Use the OHLC candle range solely to determine the zone HEIGHT,
        // then centre that height on the real delta peak price.
        double candleHigh = this.High(originOffset);
        double candleLow  = this.Low(originOffset);
        double height     = candleHigh - candleLow;

        double tickSize = this.Symbol?.TickSize ?? 0;
        if (tickSize > 0)
        {
            height = Math.Round(height / tickSize) * tickSize;
            if (height < tickSize) height = tickSize;
        }

        double newTop    = peakDeltaPrice + height / 2.0;
        double newBottom = peakDeltaPrice - height / 2.0;

        if (tickSize > 0)
        {
            newTop    = Math.Round(newTop    / tickSize) * tickSize;
            newBottom = Math.Round(newBottom / tickSize) * tickSize;
        }

        // Clamp to the candle's actual wick range.
        if (newTop - newBottom > candleHigh - candleLow)
        {
            newTop    = candleHigh;
            newBottom = candleLow;
        }
        else
        {
            if (newTop > candleHigh) { newTop = candleHigh; newBottom = candleHigh - height; }
            else if (newBottom < candleLow) { newBottom = candleLow; newTop = candleLow + height; }

            if (tickSize > 0)
            {
                newTop    = Math.Round(newTop    / tickSize) * tickSize;
                newBottom = Math.Round(newBottom / tickSize) * tickSize;
            }
        }

        var zone = new OrderBlockZone
        {
            IsBullish       = isBullish,
            Top             = newTop,
            Bottom          = newBottom,
            Avg             = (newTop + newBottom) / 2.0,
            OriginTime      = this.Time(originOffset),
            Volume          = this.Volume(originOffset),
            CandleDirection = this.Close(originOffset) > this.Open(originOffset) ? 1 : -1,

            // The zone is already delta-positioned. Mark as refined only when the
            // origin bar is confirmed (offset > 0); keep false for the live bar so
            // it continues to track delta updates tick-by-tick.
            IsDeltaRefined  = originOffset > 0,
            OriginAbsIdx    = originAbsIdx,
            OriginalTop     = newTop,
            OriginalBottom  = newBottom
        };

        list.Insert(0, zone);

        // Safety cap so the list can't grow without bound.
        while (list.Count > 500)
            list.RemoveAt(list.Count - 1);

        return true;
    }

    #region Helpers — live-bar delta re-centring (confirmed bars only, no OHLC fallback)

    // Re-centres the zone on the latest footprint delta peak for the origin bar.
    // Called only for the live (unconfirmed) bar, where delta continues to change
    // tick-by-tick until bar close.
    //
    // If footprint data is not yet available (returns NaN), the method returns without
    // touching the zone — the existing delta-derived position is kept as-is, and the
    // next call (next tick or next VolumeAnalysisData_Loaded repaint) will retry.
    // There is NO fallback to OHLC boundaries.
    private void RefineOrderBlockWithDelta(OrderBlockZone ob)
    {
        if (ob.IsDeltaRefined)
            return;

        int idx = FindBarIndexByTime(ob.OriginTime);
        if (idx < 0)
            return;

        double peakDeltaPrice = GetPeakDeltaPrice(idx, wantPositive: ob.IsBullish);
        if (double.IsNaN(peakDeltaPrice))
            return; // Delta not yet available — keep current position, retry next tick/repaint.

        double height = ob.OriginalTop - ob.OriginalBottom;
        int offset = (this.Count - 1) - idx;
        if (offset < 0 || offset >= this.Count)
            return;

        double candleHigh = this.High(offset);
        double candleLow  = this.Low(offset);

        double tickSize = this.Symbol?.TickSize ?? 0;
        if (tickSize > 0)
        {
            height = Math.Round(height / tickSize) * tickSize;
            if (height < tickSize) height = tickSize;
        }

        double newTop    = peakDeltaPrice + height / 2.0;
        double newBottom = peakDeltaPrice - height / 2.0;

        if (tickSize > 0)
        {
            newTop    = Math.Round(newTop    / tickSize) * tickSize;
            newBottom = Math.Round(newBottom / tickSize) * tickSize;
        }

        if (newTop - newBottom > (candleHigh - candleLow))
        {
            ob.Top    = candleHigh;
            ob.Bottom = candleLow;
        }
        else
        {
            if (newTop > candleHigh)
            {
                newBottom = candleHigh - height;
                newTop    = candleHigh;
            }
            else if (newBottom < candleLow)
            {
                newTop    = candleLow + height;
                newBottom = candleLow;
            }

            if (tickSize > 0)
            {
                newTop    = Math.Round(newTop    / tickSize) * tickSize;
                newBottom = Math.Round(newBottom / tickSize) * tickSize;
            }

            ob.Top    = newTop;
            ob.Bottom = newBottom;
        }

        ob.Avg = (ob.Top + ob.Bottom) / 2.0;

        // Freeze refinement once the bar is confirmed (offset > 0).
        if (offset > 0)
            ob.IsDeltaRefined = true;
    }

    #endregion

    #endregion

    #region Order block mitigation, overlap, activity shading

    private bool ObMitigationTriggered(OrderBlockZone ob, bool testBreakingDown)
    {
        switch (ObMitigationMethod)
        {
            case SmcMitigationSource.Wick:
                return testBreakingDown ? this.Low(0) < ob.Bottom : this.High(0) > ob.Top;
            case SmcMitigationSource.Average:
                return testBreakingDown ? this.Low(0) < ob.Avg : this.High(0) > ob.Avg;
            default:
                return testBreakingDown
                    ? Math.Min(this.Close(0), this.Open(0)) < ob.Bottom
                    : Math.Max(this.Close(0), this.Open(0)) > ob.Top;
        }
    }

    private void MitigateOrderBlocks(List<OrderBlockZone> list)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var ob = list[i];
            if (!ob.IsBreaker)
            {
                if (ObMitigationTriggered(ob, testBreakingDown: ob.IsBullish))
                {
                    ob.IsBreaker = true;
                    ob.BreakerTime = this.Time(0);
                    if (!ShowBreakerBlocks)
                        list.RemoveAt(i);
                }
            }
            else
            {
                if (ObMitigationTriggered(ob, testBreakingDown: !ob.IsBullish))
                    list.RemoveAt(i);
            }
        }
    }

    private void HideOverlappingOrderBlocks()
    {
        bool keepRecent = ObOverlapPreference == SmcOverlapPreference.KeepRecent;

        RemoveSelfOverlapsOb(_bullishObs, keepRecent);
        RemoveSelfOverlapsOb(_bearishObs, keepRecent);

        if (_bullishObs.Count > 0 && _bearishObs.Count > 0)
            RemoveCrossOverlapsOb(_bullishObs, _bearishObs, keepRecent);
        if (_bullishObs.Count > 0 && _bearishObs.Count > 0)
            RemoveCrossOverlapsOb(_bearishObs, _bullishObs, keepRecent);
    }

    private void RemoveSelfOverlapsOb(List<OrderBlockZone> list, bool keepRecent)
    {
        if (list.Count <= 1) return;
        // Bug fix: was hardcoded to always compare against list[0] (newest),
        // so old overlapping blocks were never removed. Full O(n²) sweep now.
        for (int i = list.Count - 1; i >= 1; i--)
        {
            if (i >= list.Count) continue;
            for (int j = i - 1; j >= 0; j--)
            {
                if (j >= list.Count || i >= list.Count) break;
                if (RangesOverlap(list[i].Top, list[i].Bottom, list[j].Top, list[j].Bottom))
                {
                    // keepRecent: index 0 is newest, so remove the older one (higher index)
                    int v = keepRecent ? i : j;
                    list.RemoveAt(v);
                    break; // restart outer iteration after removal
                }
            }
        }
    }

    private void RemoveCrossOverlapsOb(List<OrderBlockZone> victim, List<OrderBlockZone> other, bool keepRecent)
    {
        // Bug fix: was hardcoded to only check against other[0] (newest of the other type),
        // so old cross-type overlapping blocks were never pruned. Full cross-sweep now.
        for (int i = victim.Count - 1; i >= 0; i--)
        {
            if (i >= victim.Count || other.Count == 0) continue;
            var stuff = victim[i];
            for (int j = other.Count - 1; j >= 0; j--)
            {
                if (j >= other.Count) break;
                if (RangesOverlap(stuff.Top, stuff.Bottom, other[j].Top, other[j].Bottom))
                {
                    // keepRecent removes the victim entry (older side loses)
                    if (keepRecent)
                        victim.RemoveAt(i);
                    else
                        other.RemoveAt(j);
                    break;
                }
            }
        }
    }

    // Equivalent of the Pine `umt()` method — a deterministic 2:1-paced split of each block's
    // shading between its "primary" (bull-labelled) and "secondary" (bear-labelled) edge as bars
    // pass. This is a fixed pacing pattern in the source (not a reaction to actual subsequent
    // price action) — see the accompanying notes.
    private void UpdateOrderBlockActivity(List<OrderBlockZone> list)
    {
        if (this.Count < 3) return;

        TimeSpan barSpan = this.Time(0) - this.Time(1);
        bool regularSpacing = barSpan == (this.Time(1) - this.Time(2));

        foreach (var ob in list)
        {
            if (ob.CandleDirection == 1)
            {
                switch (ob.MoveState)
                {
                    case 1: ob.PrimaryTicks++; ob.MoveState = 2; break;
                    case 2: ob.PrimaryTicks++; ob.MoveState = 3; break;
                    default: ob.SecondaryTicks++; ob.MoveState = 1; break;
                }
            }
            else
            {
                switch (ob.MoveState)
                {
                    case 1: ob.SecondaryTicks++; ob.MoveState = 2; break;
                    case 2: ob.SecondaryTicks++; ob.MoveState = 3; break;
                    default: ob.PrimaryTicks++; ob.MoveState = 1; break;
                }
            }

            if (regularSpacing)
            {
                ob.PrimaryEdgeTime = ob.OriginTime + TimeSpan.FromTicks(barSpan.Ticks * ob.PrimaryTicks);
                ob.SecondaryEdgeTime = ob.OriginTime + TimeSpan.FromTicks(barSpan.Ticks * ob.SecondaryTicks);
                ob.HasActivityEdges = true;
            }
        }
    }

    #endregion
}
