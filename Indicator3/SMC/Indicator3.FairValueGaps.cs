namespace SmartMoneyConcepts;

using System;
using System.Collections.Generic;

public partial class SmartMoneyConceptsIndicator
{
    #region Fair value gaps (equivalent of the Pine `dFVG()` function)

    // NOTE: the original detects the 3-candle gap the instant a new bar opens (using that bar's
    // opening tick as a stand-in for its low/high) and only *materializes* the box one full bar
    // later using the now-closed bar's final values — a realtime-only stabilization trick.
    // Quantower's historical replay hands bars over already closed, so there is no equivalent
    // "opening tick" to sample; this evaluates the same three candles' final values in one step
    // once the newer bar is confirmed, which lands on identical bars/thresholds to the original's
    // delayed consumption (see the accompanying notes for the full derivation).
    private void CreateNewFairValueGaps()
    {
        if (this.Count < 5) return;

        double thresholdAtr = AtrAt(2);
        double blth = this.Low(2) + thresholdAtr * FvgThreshold;
        double brth = this.High(2) - thresholdAtr * FvgThreshold;

        bool upFvg = this.Low(1) > this.High(3) && this.Close(2) > blth;
        bool dnFvg = this.Low(3) > this.High(1) && this.Close(2) < brth;

        if (upFvg)
            CreateFairValueGap(_bullishFvgs, bottom: this.High(3), top: this.Low(1), originTime: this.Time(3));
        if (dnFvg)
            CreateFairValueGap(_bearishFvgs, bottom: this.High(1), top: this.Low(3), originTime: this.Time(3));
    }

    private void CreateFairValueGap(List<FairValueGapZone> list, double bottom, double top, DateTime originTime)
    {
        list.Insert(0, new FairValueGapZone { Top = top, Bottom = bottom, OriginTime = originTime });
        while (list.Count > 500)
            list.RemoveAt(list.Count - 1);
    }

    private bool FvgMitigationTriggered(FairValueGapZone fvg, bool testBreakingDown)
    {
        switch (FvgMitigationMethod)
        {
            case SmcMitigationSource.Wick:
                return testBreakingDown ? this.Low(0) < fvg.Bottom : this.High(0) > fvg.Top;
            case SmcMitigationSource.Average:
                double mid = (fvg.Top + fvg.Bottom) / 2.0;
                return testBreakingDown ? this.Low(0) < mid : this.High(0) > mid;
            default:
                return testBreakingDown
                    ? Math.Min(this.Close(0), this.Open(0)) < fvg.Bottom
                    : Math.Max(this.Close(0), this.Open(0)) > fvg.Top;
        }
    }

    private void MitigateFvgList(List<FairValueGapZone> list, bool isBullishList)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var fvg = list[i];
            if (!fvg.IsBreaker)
            {
                if (FvgMitigationTriggered(fvg, testBreakingDown: isBullishList))
                {
                    fvg.IsBreaker = true;
                    fvg.BreakerTime = this.Time(0);
                    if (FvgDisplayMode == SmcFvgDisplayMode.FairValueGap)
                        list.RemoveAt(i);
                }
            }
            else
            {
                if (FvgMitigationTriggered(fvg, testBreakingDown: !isBullishList) && FvgDisplayMode == SmcFvgDisplayMode.Breakers)
                    list.RemoveAt(i);
            }
        }
    }

    private static bool RangesOverlap(double stuffTop, double stuffBtm, double currentTop, double currentBtm)
    {
        if (stuffBtm > currentBtm && stuffBtm < currentTop) return true;
        if (stuffTop < currentTop && stuffBtm > currentBtm) return true;
        if (stuffTop > currentTop && stuffBtm < currentBtm) return true;
        if (stuffTop < currentTop && stuffTop > currentBtm) return true;
        return false;
    }

    private void HideOverlappingFvgs()
    {
        RemoveSelfOverlapsFvg(_bullishFvgs);
        RemoveSelfOverlapsFvg(_bearishFvgs);
        if (_bullishFvgs.Count > 0 && _bearishFvgs.Count > 0)
            RemoveCrossOverlapsFvg(_bullishFvgs, _bearishFvgs);
        if (_bullishFvgs.Count > 0 && _bearishFvgs.Count > 0)
            RemoveCrossOverlapsFvg(_bearishFvgs, _bullishFvgs);
    }

    private void RemoveSelfOverlapsFvg(List<FairValueGapZone> list)
    {
        if (list.Count <= 1) return;
        for (int i = list.Count - 1; i >= 1; i--)
        {
            if (i >= list.Count) continue;
            if (RangesOverlap(list[i].Top, list[i].Bottom, list[0].Top, list[0].Bottom))
                list.RemoveAt(i);
        }
    }

    private void RemoveCrossOverlapsFvg(List<FairValueGapZone> victim, List<FairValueGapZone> other)
    {
        for (int i = victim.Count - 1; i >= 0; i--)
        {
            if (other.Count == 0 || i >= victim.Count) continue;
            var current = other[0];
            if (RangesOverlap(victim[i].Top, victim[i].Bottom, current.Top, current.Bottom))
                victim.RemoveAt(i);
        }
    }

    #endregion
}
