namespace SmartMoneyConcepts;

using System;
using System.Collections.Generic;

public partial class SmartMoneyConceptsIndicator
{
    #region Order block creation

    // Equivalent of the Pine `fnOB()` method.
    //
    // originAbsIdx  – absolute bar index (Count-1 style) of the origin candle, used to
    //                 look up per-price cluster data so the zone can be re-centred on the
    //                 real demand (positive delta) or supply (negative delta) price level.
    //                 When cluster data is unavailable the zone falls back to OHLC boundaries.
    private void CreateOrderBlock(List<OrderBlockZone> list, bool isBullish, double edgePrice, int originOffset, int originAbsIdx)
    {
        // --- OHLC-derived boundaries (baseline / fallback) ---
        double top    = isBullish ? edgePrice : this.High(originOffset);
        double bottom = isBullish ? this.Low(originOffset) : edgePrice;

        var zone = new OrderBlockZone
        {
            IsBullish       = isBullish,
            Top             = top,
            Bottom          = bottom,
            Avg             = (top + bottom) / 2.0,
            OriginTime      = this.Time(originOffset),
            Volume          = this.Volume(originOffset),
            CandleDirection = this.Close(originOffset) > this.Open(originOffset) ? 1 : -1,

            // Refinement properties
            IsDeltaRefined  = false,
            OriginAbsIdx    = originAbsIdx,
            OriginalTop     = top,
            OriginalBottom  = bottom
        };

        // Try immediate delta refinement (if footprint is already loaded)
        RefineOrderBlockWithDelta(zone);

        list.Insert(0, zone);

        // Safety cap so the internal list can't grow without bound over years of history even
        // when order blocks aren't being displayed (Pine's original has no such cap).
        while (list.Count > 500)
            list.RemoveAt(list.Count - 1);
    }

    #region Helpers — delta peak price refinement

    // Lazily or immediately shifts the order block price range so it is centred around the
    // peak footprint delta price level, preserving the original height of the block and
    // aligning the boundaries to the instrument's tick size. Clamps the shifted zone to fit
    // inside the origin candle's High/Low range.
    private void RefineOrderBlockWithDelta(OrderBlockZone ob)
    {
        if (ob.IsDeltaRefined)
            return;

        // Dynamically find the bar index by Time instead of relying on volatile absolute index
        int idx = FindBarIndexByTime(ob.OriginTime);
        if (idx < 0)
            return;

        double peakDeltaPrice = GetPeakDeltaPrice(idx, wantPositive: ob.IsBullish);
        if (double.IsNaN(peakDeltaPrice))
            return;

        double height = ob.OriginalTop - ob.OriginalBottom;
        int offset = (this.Count - 1) - idx;
        if (offset < 0 || offset >= this.Count)
            return; // Out of bounds safety check

        double candleHigh = this.High(offset);
        double candleLow  = this.Low(offset);

        // Align height to nearest tick size
        double tickSize = this.Symbol?.TickSize ?? 0;
        if (tickSize > 0)
        {
            height = Math.Round(height / tickSize) * tickSize;
            if (height < tickSize) height = tickSize;
        }

        // Re-centre target
        double newTop = peakDeltaPrice + height / 2.0;
        double newBottom = peakDeltaPrice - height / 2.0;

        if (tickSize > 0)
        {
            newTop = Math.Round(newTop / tickSize) * tickSize;
            newBottom = Math.Round(newBottom / tickSize) * tickSize;
        }

        // If the height exceeds the entire candle range, clamp it to candle wicks
        if (newTop - newBottom > (candleHigh - candleLow))
        {
            ob.Top = candleHigh;
            ob.Bottom = candleLow;
        }
        else
        {
            // Shift the block to stay fully within the candle's wicks
            if (newTop > candleHigh)
            {
                newBottom = candleHigh - height;
                newTop = candleHigh;
            }
            else if (newBottom < candleLow)
            {
                newTop = candleLow + height;
                newBottom = candleLow;
            }

            if (tickSize > 0)
            {
                newTop = Math.Round(newTop / tickSize) * tickSize;
                newBottom = Math.Round(newBottom / tickSize) * tickSize;
            }

            ob.Top = newTop;
            ob.Bottom = newBottom;
        }

        ob.Avg = (ob.Top + ob.Bottom) / 2.0;

        // Only freeze refinement if the bar is completed (offset > 0).
        // For the current bar 0, keep ob.IsDeltaRefined = false so it continues to update
        // dynamically as new ticks arrive until the bar is completed.
        if (offset > 0)
        {
            ob.IsDeltaRefined = true;
        }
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
        for (int i = list.Count - 1; i >= 1; i--)
        {
            if (i >= list.Count) continue;
            var stuff = list[i];
            var current = list[0];
            if (RangesOverlap(stuff.Top, stuff.Bottom, current.Top, current.Bottom))
            {
                int v = keepRecent ? i : 0;
                if (v < list.Count) list.RemoveAt(v);
            }
        }
    }

    private void RemoveCrossOverlapsOb(List<OrderBlockZone> victim, List<OrderBlockZone> other, bool keepRecent)
    {
        for (int i = victim.Count - 1; i >= 0; i--)
        {
            if (other.Count == 0 || i >= victim.Count) continue;
            var stuff = victim[i];
            var current = other[0];
            if (RangesOverlap(stuff.Top, stuff.Bottom, current.Top, current.Bottom))
            {
                int v = keepRecent ? 0 : i;
                if (v < victim.Count) victim.RemoveAt(v);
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
