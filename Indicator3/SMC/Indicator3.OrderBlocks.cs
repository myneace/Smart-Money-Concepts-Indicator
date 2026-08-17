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
        else if (!isBullish && totalDelta < 0 && topThirdDelta <= 0 && Math.Abs(topThirdDelta) >= Math.Abs(totalDelta) * (FortressDeltaThresholdPercent / 100.0))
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

            // BUG 7 FIX: only mark as refined eagerly for historical bars (offset > 0).
            // For the live forming bar (offset == 0) keep IsDeltaRefined = false so
            // RefineOrderBlockWithDelta can update it again on subsequent ticks as the
            // developing profile becomes more accurate.
            IsDeltaRefined  = originOffset > 0,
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
            double top = _developingProfile.ValueAreaHigh;
            double btm = _developingProfile.ValueAreaLow;
            double avg = _developingProfile.Vwap;

            top = Math.Min(top, _developingProfile.PriceMax);
            btm = Math.Max(btm, _developingProfile.PriceMin);

            if (top <= btm)
            {
                top = ob.OriginalTop;
                btm = ob.OriginalBottom;
                avg = (top + btm) / 2.0;
            }

            ob.Top              = top;
            ob.Bottom           = btm;
            ob.Avg              = avg;
            ob.SwingPoc         = _developingProfile.Poc;
            ob.SwingVwap        = _developingProfile.Vwap;
            ob.SwingVah         = _developingProfile.ValueAreaHigh;
            ob.SwingVal         = _developingProfile.ValueAreaLow;
            ob.SwingPriceMin    = _developingProfile.PriceMin;
            ob.SwingPriceMax    = _developingProfile.PriceMax;
            ob.SwingTotalVolume = _developingProfile.TotalVolume;
            ob.SwingLvn         = _developingProfile.LVN;
            ob.SwingNetDelta    = _developingProfile.NetDelta;
            ob.SwingDeltaRatio  = _developingProfile.DeltaRatio;
            ob.HasSwingProfile  = true;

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
                double top = histProfile.ValueAreaHigh;
                double btm = histProfile.ValueAreaLow;
                double avg = histProfile.Vwap;

                top = Math.Min(top, histProfile.PriceMax);
                btm = Math.Max(btm, histProfile.PriceMin);

                if (top <= btm)
                {
                    top = ob.OriginalTop;
                    btm = ob.OriginalBottom;
                    avg = (top + btm) / 2.0;
                }

                ob.Top              = top;
                ob.Bottom           = btm;
                ob.Avg              = avg;
                ob.SwingPoc         = histProfile.Poc;
                ob.SwingVwap        = histProfile.Vwap;
                ob.SwingVah         = histProfile.ValueAreaHigh;
                ob.SwingVal         = histProfile.ValueAreaLow;
                ob.SwingPriceMin    = histProfile.PriceMin;
                ob.SwingPriceMax    = histProfile.PriceMax;
                ob.SwingTotalVolume = histProfile.TotalVolume;
                ob.SwingLvn         = histProfile.LVN;
                ob.SwingNetDelta    = histProfile.NetDelta;
                ob.SwingDeltaRatio  = histProfile.DeltaRatio;
                ob.HasSwingProfile  = true;
                ob.IsDeltaRefined   = true;
                return;
            }
        }

        // No profile available yet (footprint still loading) — zone keeps its OHLC
        // bounds from creation. Freeze refinement only if we are NOT waiting on VolumeAnalysis
        if (offset > 0 && !IsVolumeAnalysisCalculating())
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
                double mid = (ob.Top + ob.Bottom) / 2.0;
                return testBreakingDown ? this.Low(0) < mid : this.High(0) > mid;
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
                bool inProximity = (this.High(0) >= ob.Bottom - atrThreshold && this.Low(0) <= ob.Top + atrThreshold);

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
                                          // BUG 9 FIX: also require the newest bar > 0 so a near-zero
                                          // newest bar (all conviction gone) can't trigger exhaustion.
                                          && barAbsDelta[2] > 0 && barAbsDelta[0] > 0;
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

        // BUG 6 FIX: run both cross-overlap directions in one pass using a symmetric comparison,
        // then remove victims from both lists. The old two-pass approach left bearish OBs alive
        // after their overlapping bullish counterpart was deleted in the first pass.
        if (_bullishObs.Count > 0 && _bearishObs.Count > 0)
        {
            var bullToRemove = new System.Collections.Generic.HashSet<int>();
            var bearToRemove = new System.Collections.Generic.HashSet<int>();

            for (int i = 0; i < _bullishObs.Count; i++)
            {
                for (int j = 0; j < _bearishObs.Count; j++)
                {
                    if (!RangesOverlap(_bullishObs[i].Top, _bullishObs[i].Bottom, _bearishObs[j].Top, _bearishObs[j].Bottom))
                        continue;

                    bool removeVictim;
                    if (_bullishObs[i].OriginTime != _bearishObs[j].OriginTime)
                    {
                        bool bullIsOlder = _bullishObs[i].OriginTime < _bearishObs[j].OriginTime;
                        // keepRecent: remove the older one
                        removeVictim = keepRecent ? bullIsOlder : !bullIsOlder;
                    }
                    else
                    {
                        // Same timestamp: prefer bullish (remove bearish)
                        removeVictim = false;
                    }

                    if (removeVictim)
                        bullToRemove.Add(i);
                    else
                        bearToRemove.Add(j);
                }
            }

            // Remove in reverse-index order to preserve positions
            var sortedBull = new System.Collections.Generic.List<int>(bullToRemove);
            sortedBull.Sort((a, b) => b.CompareTo(a));
            foreach (int idx in sortedBull)
                if (idx < _bullishObs.Count) _bullishObs.RemoveAt(idx);

            var sortedBear = new System.Collections.Generic.List<int>(bearToRemove);
            sortedBear.Sort((a, b) => b.CompareTo(a));
            foreach (int idx in sortedBear)
                if (idx < _bearishObs.Count) _bearishObs.RemoveAt(idx);
        }
    }

    private void RemoveSelfOverlapsOb(List<OrderBlockZone> list, bool keepRecent)
    {
        if (list.Count <= 1) return;
        var toRemove = new HashSet<int>();

        if (keepRecent)
        {
            // Index 0 is newest. If index i (newer) overlaps with index j (older, j > i), remove j.
            for (int i = 0; i < list.Count; i++)
            {
                if (toRemove.Contains(i)) continue;
                for (int j = i + 1; j < list.Count; j++)
                {
                    if (toRemove.Contains(j)) continue;
                    if (RangesOverlap(list[i].Top, list[i].Bottom, list[j].Top, list[j].Bottom))
                        toRemove.Add(j);
                }
            }
        }
        else
        {
            // Keep older (higher index). If index i (newer) overlaps with index j (older, j > i), remove i.
            for (int j = list.Count - 1; j >= 0; j--)
            {
                if (toRemove.Contains(j)) continue;
                for (int i = j - 1; i >= 0; i--)
                {
                    if (toRemove.Contains(i)) continue;
                    if (RangesOverlap(list[i].Top, list[i].Bottom, list[j].Top, list[j].Bottom))
                        toRemove.Add(i);
                }
            }
        }

        if (toRemove.Count > 0)
        {
            var sortedIndices = new List<int>(toRemove);
            sortedIndices.Sort((a, b) => b.CompareTo(a));
            foreach (int idx in sortedIndices)
            {
                if (idx < list.Count)
                    list.RemoveAt(idx);
            }
        }
    }

    // BUG 2 FIX: Only advance activity tick counters on a confirmed new bar.
    // On intra-bar ticks, RollbackCollections restores the committed clone so
    // the counter would reset then immediately increment again, stalling progress.
    private void UpdateOrderBlockActivity(List<OrderBlockZone> list)
    {
        if (this.Count < 3) return;

        TimeSpan barSpan = this.Time(0) - this.Time(1);
        // BUG 9 FIX: strict equality against the previous bar's duration fails on every
        // non-time-based chart (volume, tick, range, Renko) and after overnight session gaps.
        // Any positive barSpan is sufficient to project edge times from the OB origin.
        bool regularSpacing = barSpan > TimeSpan.Zero;

        foreach (var ob in list)
        {
            if (ob.CandleDirection == 1)
            {
                switch (ob.MoveState)
                {
                    case 1: ob.PrimaryTicks++; ob.MoveState = 2; break;
                    case 2: ob.PrimaryTicks++; ob.MoveState = 3; break;
                    case 3: ob.SecondaryTicks++; ob.MoveState = 1; break;
                    default: ob.MoveState = 1; break;
                }
            }
            else
            {
                switch (ob.MoveState)
                {
                    case 1: ob.SecondaryTicks++; ob.MoveState = 2; break;
                    case 2: ob.SecondaryTicks++; ob.MoveState = 3; break;
                    case 3: ob.PrimaryTicks++; ob.MoveState = 1; break;
                    default: ob.MoveState = 1; break;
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
