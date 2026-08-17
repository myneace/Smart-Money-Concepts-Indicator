namespace SmartMoneyConcepts;

using System;
using System.Collections.Generic;

public partial class SmartMoneyConceptsIndicator
{
    #region Order block creation

    // Creates an order block zone positioned from swing profile value area / footprint delta.
    private bool CreateOrderBlock(List<OrderBlockZone> list, bool isBullish, double edgePrice, int originOffset, int originAbsIdx, int swingStartAbsIdx = -1)
    {
        if (originOffset < 0 || originOffset >= this.Count)
            return false;

        DateTime originTime = this.Time(originOffset);
        double candleHigh = this.High(originOffset);
        double candleLow  = this.Low(originOffset);
        double height     = candleHigh - candleLow;
        double tickSize   = this.Symbol?.TickSize ?? 0;

        double newTop = candleHigh;
        double newBottom = candleLow;
        double newAvg = (candleHigh + candleLow) / 2.0;

        SwingProfile? profile = null;
        DateTime swingStartTime = DateTime.MinValue;

        if (ObUseSwingValueArea)
        {
            swingStartTime = (swingStartAbsIdx >= 0 && swingStartAbsIdx < this.Count) 
                ? TimeAt(swingStartAbsIdx) 
                : TimeAt(_structureLocIdx);

            profile = GetOrBuildSwingProfile(swingStartTime, originTime);
        }

        bool hasProfile = profile != null && profile.IsValid;
        if (hasProfile && profile != null)
        {
            newTop    = profile.ValueAreaHigh;
            newBottom = profile.ValueAreaLow;
            newAvg    = profile.Vwap;

            // Clamp to swing price boundaries as last-resort guard
            newTop    = Math.Min(newTop, profile.PriceMax);
            newBottom = Math.Max(newBottom, profile.PriceMin);

            if (newTop <= newBottom)
            {
                newTop    = candleHigh;
                newBottom = candleLow;
                newAvg    = (candleHigh + candleLow) / 2.0;
            }
        }
        // No profile: zone uses clean candle OHLC bounds (already initialized above).
        // The old single-candle peak-delta centering logic has been removed per plan §13.

        if (tickSize > 0)
        {
            newTop    = Math.Round(newTop    / tickSize) * tickSize;
            newBottom = Math.Round(newBottom / tickSize) * tickSize;
            newAvg    = Math.Round(newAvg    / tickSize) * tickSize;
        }

        var (bottomThirdDelta, topThirdDelta, totalDelta) = GetMicroDeltaProfile(originOffset, candleLow, candleHigh);
        bool isFortress = false;
        double fortressLevel = double.NaN;

        if (isBullish && totalDelta > 0 && bottomThirdDelta >= totalDelta * (FortressDeltaThresholdPercent / 100.0))
        {
            isFortress = true;
            fortressLevel = candleLow + height / 3.0;
        }
        else if (!isBullish && totalDelta < 0 && Math.Abs(topThirdDelta) >= Math.Abs(totalDelta) * (FortressDeltaThresholdPercent / 100.0))
        {
            isFortress = true;
            fortressLevel = candleHigh - height / 3.0;
        }

        var zone = new OrderBlockZone
        {
            IsBullish       = isBullish,
            Top             = newTop,
            Bottom          = newBottom,
            Avg             = newAvg,
            OriginTime      = originTime,
            SwingStartTime  = swingStartTime,
            Volume          = this.Volume(originOffset),
            CandleDirection = this.Close(originOffset) > this.Open(originOffset) ? 1 : -1,

            IsDeltaRefined  = originOffset > 0 || hasProfile,
            OriginAbsIdx    = originAbsIdx,
            OriginalTop     = newTop,
            OriginalBottom  = newBottom,

            SwingPoc         = profile?.Poc ?? double.NaN,
            SwingVwap        = profile?.Vwap ?? newAvg,
            SwingVah         = profile?.ValueAreaHigh ?? newTop,
            SwingVal         = profile?.ValueAreaLow ?? newBottom,
            SwingPriceMin    = profile?.PriceMin ?? candleLow,
            SwingPriceMax    = profile?.PriceMax ?? candleHigh,
            SwingTotalVolume = profile?.TotalVolume ?? this.Volume(originOffset),
            SwingLvn         = profile?.LVN ?? double.NaN,
            SwingNetDelta    = profile?.NetDelta ?? totalDelta,
            SwingDeltaRatio  = profile?.DeltaRatio ?? (this.Volume(originOffset) > 0 ? totalDelta / this.Volume(originOffset) : 0),
            HasSwingProfile  = hasProfile,

            IsFortressOb    = isFortress,
            FortressLevel   = fortressLevel,
            SessionOrigin   = GetSessionName(originTime)
        };

        list.Insert(0, zone);

        // Safety cap so the list can't grow without bound.
        while (list.Count > 500)
            list.RemoveAt(list.Count - 1);

        return true;
    }

    #region Helpers — live-bar delta re-centring

    // Re-evaluates unconfirmed live-bar order blocks
    private void RefineOrderBlockWithDelta(OrderBlockZone ob)
    {
        if (ob.IsDeltaRefined)
            return;

        int idx = FindBarIndexByTime(ob.OriginTime);
        if (idx < 0)
            return;

        int offset = (this.Count - 1) - idx;
        if (offset < 0 || offset >= this.Count)
            return;

        // For live developing swing order blocks
        if (ObUseSwingValueArea && ob.OriginTime >= _zzLastPivotTime && _developingProfile != null && _developingProfile.IsValid)
        {
            ob.Top             = _developingProfile.ValueAreaHigh;
            ob.Bottom          = _developingProfile.ValueAreaLow;
            ob.Avg             = _developingProfile.Vwap;
            ob.SwingPoc        = _developingProfile.Poc;
            ob.SwingVwap       = _developingProfile.Vwap;
            ob.SwingVah        = _developingProfile.ValueAreaHigh;
            ob.SwingVal        = _developingProfile.ValueAreaLow;
            ob.SwingLvn        = _developingProfile.LVN;
            ob.SwingNetDelta   = _developingProfile.NetDelta;
            ob.SwingDeltaRatio = _developingProfile.DeltaRatio;
            ob.HasSwingProfile = true;

            if (offset > 0)
                ob.IsDeltaRefined = true;
            return;
        }

        // For historical order blocks where footprint data loaded late
        if (ObUseSwingValueArea && ob.OriginTime < _zzLastPivotTime)
        {
            DateTime startTime = ob.SwingStartTime != DateTime.MinValue ? ob.SwingStartTime : ob.OriginTime;
            var histProfile = GetOrBuildSwingProfile(startTime, ob.OriginTime);
            if (histProfile != null && histProfile.IsValid)
            {
                ob.Top             = histProfile.ValueAreaHigh;
                ob.Bottom          = histProfile.ValueAreaLow;
                ob.Avg             = histProfile.Vwap;
                ob.SwingPoc        = histProfile.Poc;
                ob.SwingVwap       = histProfile.Vwap;
                ob.SwingVah        = histProfile.ValueAreaHigh;
                ob.SwingVal        = histProfile.ValueAreaLow;
                ob.SwingLvn        = histProfile.LVN;
                ob.SwingNetDelta   = histProfile.NetDelta;
                ob.SwingDeltaRatio = histProfile.DeltaRatio;
                ob.HasSwingProfile = true;
                ob.IsDeltaRefined  = true;
                return;
            }
        }

        // No profile available yet (footprint still loading) — zone keeps its OHLC
        // bounds from creation. The old single-candle peak-delta centering has been
        // removed per plan §13. Freeze refinement for confirmed bars so we don't
        // re-enter this path on every tick.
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
        double currentAtr = AtrAt(0);
        double atrThreshold = double.IsNaN(currentAtr) ? 0 : 0.5 * currentAtr;

        for (int i = list.Count - 1; i >= 0; i--)
        {
            var ob = list[i];

            // ── Wyckoff Spring / Upthrust (Absorption Trap / Downthrust) ──────────
            // Downthrust / Spring: bullish OB whose bottom is briefly violated but price closes back inside.
            //                      Net selling in breach zone confirmed via footprint (or price action alone).
            // Upthrust: bearish OB whose top is briefly violated but price closes back inside.
            //           Net buying in breach zone confirmed via footprint (or price action alone).
            if (!ob.IsBreaker)
            {
                if (ob.IsBullish)
                {
                    if (this.Low(0) < ob.Bottom && this.Close(0) >= ob.Bottom)
                    {
                        bool hasFootprint = HasFootprintData(0);
                        var (_, _, breachDelta) = GetMicroDeltaProfile(0, this.Low(0), ob.Bottom);
                        // Footprint delta confirms aggressive sellers absorbed, or price-action rejection pinbar
                        if (!hasFootprint || breachDelta <= 0)
                        {
                            ob.IsSpringActive = true;
                            ob.HasSpringTrap = true;
                            ob.SpringTriggeredBarIndex = this.Count - 1;
                            ob.SpringTriggerTime = this.Time(0);
                            ob.SpringTriggerPrice = this.Low(0);
                            ob.SpringBreachingDelta = breachDelta;
                        }
                    }
                }
                else
                {
                    if (this.High(0) > ob.Top && this.Close(0) <= ob.Top)
                    {
                        bool hasFootprint = HasFootprintData(0);
                        var (_, _, breachDelta) = GetMicroDeltaProfile(0, ob.Top, this.High(0));
                        // Footprint delta confirms aggressive buyers absorbed, or price-action rejection pinbar
                        if (!hasFootprint || breachDelta >= 0)
                        {
                            ob.IsSpringActive = true;
                            ob.HasSpringTrap = true;
                            ob.SpringTriggeredBarIndex = this.Count - 1;
                            ob.SpringTriggerTime = this.Time(0);
                            ob.SpringTriggerPrice = this.High(0);
                            ob.SpringBreachingDelta = breachDelta;
                        }
                    }
                }
            }

            // Active breaker-protection window expires after 10 bars, but HasSpringTrap remains true
            if (ob.IsSpringActive && ob.SpringTriggeredBarIndex >= 0 && (this.Count - 1) - ob.SpringTriggeredBarIndex > 10)
                ob.IsSpringActive = false;

            // ── Approach Velocity / Volatility Decay (§10.12) & Approach Combat (§10.6) ──
            if (!ob.IsBreaker && atrThreshold > 0)
            {
                bool inProximity = ob.IsBullish
                    // Demand side: price approaching from above — Low is falling toward the OB Top
                    ? (this.Low(0) <= ob.Top + atrThreshold && this.High(0) >= ob.Bottom - atrThreshold)
                    // Supply side: price approaching from below — High is rising toward the OB Bottom
                    : (this.High(0) >= ob.Bottom - atrThreshold && this.High(0) <= ob.Top + atrThreshold);

                if (inProximity && this.Count >= 4)
                {
                    // Collect per-bar absolute deltas and ranges for the 3 approach bars
                    double[] barAbsDelta = new double[3];
                    double sumAbsDelta = 0;
                    double sumRange = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        var (_, _, barDelta) = GetMicroDeltaProfile(k, this.Low(k), this.High(k));
                        barAbsDelta[k] = Math.Abs(barDelta);
                        sumAbsDelta += barAbsDelta[k];
                        double barRange = this.High(k) - this.Low(k);
                        if (barRange > 0) sumRange += barRange;
                    }

                    if (sumRange > 0)
                    {
                        double approachRatio = sumAbsDelta / sumRange;

                        // Baseline: rolling 10-bar baseline delta density preceding the approach
                        double baselineSumDelta = 0;
                        double baselineSumRange = 0;
                        int lookback = Math.Min(13, this.Count - 1);
                        for (int k = 3; k < lookback; k++)
                        {
                            var (_, _, bDelta) = GetMicroDeltaProfile(k, this.Low(k), this.High(k));
                            baselineSumDelta += Math.Abs(bDelta);
                            double bRange = this.High(k) - this.Low(k);
                            if (bRange > 0) baselineSumRange += bRange;
                        }

                        double baselineRatio = (baselineSumRange > 0 && baselineSumDelta > 0)
                            ? (baselineSumDelta / baselineSumRange)
                            : (ob.HasSwingProfile && ob.SwingTotalVolume > 0 && (ob.SwingPriceMax > ob.SwingPriceMin)
                                ? (Math.Abs(ob.SwingNetDelta) / (ob.SwingPriceMax - ob.SwingPriceMin))
                                : approachRatio);

                        double absorptionThreshold = baselineRatio * AbsorptionRatioSd;
                        double breakerThreshold    = baselineRatio / AbsorptionRatioSd;

                        if (approachRatio > absorptionThreshold)
                        {
                            ob.IsAbsorptionWallActive = true;
                            ob.IsBreakerRiskActive = false;
                            ob.ApproachTriggeredBarIndex = this.Count - 1;
                        }
                        else if (approachRatio < breakerThreshold)
                        {
                            ob.IsBreakerRiskActive = true;
                            ob.IsAbsorptionWallActive = false;
                            ob.ApproachTriggeredBarIndex = this.Count - 1;
                        }

                        // ── §10.6 Approach Combat Metrics (Exhaustion vs. Attack) ──────────
                        // barAbsDelta[0] = most recent bar, [1] = one bar back, [2] = two bars back.
                        // We read time left-to-right as [2] → [1] → [0] (oldest → newest).
                        //
                        // Exhaustion: delta monotonically DECREASING (oldest > middle > newest)
                        //   Condition: bar[2] > bar[1] && bar[1] > bar[0] && bar[2] > 0
                        //   Interpretation: buyers/sellers running out of fuel → OB will hold.
                        //
                        // Attack: delta monotonically INCREASING (oldest < middle < newest)
                        //   Condition: bar[2] < bar[1] && bar[1] < bar[0] && bar[0] > 0
                        //   Interpretation: aggressive accumulation into the zone → OB under pressure.

                        bool exhaustion = barAbsDelta[2] > barAbsDelta[1] && barAbsDelta[1] > barAbsDelta[0]
                                          && barAbsDelta[2] > 0;
                        bool attack     = barAbsDelta[2] < barAbsDelta[1] && barAbsDelta[1] < barAbsDelta[0]
                                          && barAbsDelta[0] > 0;

                        if (exhaustion)
                        {
                            ob.IsApproachExhaustion = true;
                            ob.IsApproachAttack = false;
                            ob.ApproachTriggeredBarIndex = this.Count - 1;
                        }
                        else if (attack)
                        {
                            ob.IsApproachAttack = true;
                            ob.IsApproachExhaustion = false;
                            ob.ApproachTriggeredBarIndex = this.Count - 1;
                        }
                    }
                }

                // Auto-expire approach markers after 15 bars if no longer in proximity
                if (ob.ApproachTriggeredBarIndex >= 0 && (this.Count - 1) - ob.ApproachTriggeredBarIndex > 15)
                {
                    ob.IsAbsorptionWallActive = false;
                    ob.IsBreakerRiskActive = false;
                    ob.IsApproachExhaustion = false;
                    ob.IsApproachAttack = false;
                }
            }

            // ── Mitigation → Breaker Block ────────────────────────────────────────
            // A spring-active OB is protected from mitigation on this bar because
            // the plan treats the breach as confirmed absorption, NOT invalidation.
            if (!ob.IsBreaker)
            {
                bool wouldMitigate = ObMitigationTriggered(ob, testBreakingDown: ob.IsBullish);
                if (wouldMitigate && !ob.IsSpringActive)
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
