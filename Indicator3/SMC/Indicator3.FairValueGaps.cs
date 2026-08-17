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
        double minGap = (FvgThreshold > 0 && !double.IsNaN(thresholdAtr)) ? thresholdAtr * FvgThreshold : 0.0;

        double bullGap = this.Low(1) - this.High(3);
        double bearGap = this.Low(3) - this.High(1);

        bool upFvg = bullGap > minGap && bullGap > 0;
        bool dnFvg = bearGap > minGap && bearGap > 0;

        DateTime swingStart = TimeAt(_structureLocIdx);
        var profile = GetOrBuildSwingProfile(swingStart, this.Time(1));

        if (upFvg)
            CreateFairValueGap(_bullishFvgs, bottom: this.High(3), top: this.Low(1), originTime: this.Time(2), swingStartTime: swingStart, profile: profile, isBullish: true);
        if (dnFvg)
            CreateFairValueGap(_bearishFvgs, bottom: this.High(1), top: this.Low(3), originTime: this.Time(2), swingStartTime: swingStart, profile: profile, isBullish: false);
    }

    private void CreateFairValueGap(List<FairValueGapZone> list, double bottom, double top, DateTime originTime, DateTime swingStartTime, SwingProfile? profile, bool isBullish)
    {
        double gapMid = (top + bottom) / 2.0;
        double gapRatio = 0;
        double vwap = double.NaN;
        bool isPrem = false;
        bool isLvnVacuum = false;    // Gap overlaps a topological LVN zone
        bool isVolumeVacuum = false; // Gap contains an unusually small fraction of swing volume
        double targetHvn = double.NaN;
        double lvnMid = double.NaN;

        if (profile != null && profile.IsValid)
        {
            vwap = profile.Vwap;
            isPrem = isBullish ? (gapMid > profile.Vwap) : (gapMid < profile.Vwap);

            double gapVol = 0;
            foreach (var kvp in profile.PriceLevels)
            {
                if (kvp.Key >= bottom && kvp.Key <= top)
                    gapVol += kvp.Value;
            }

            gapRatio = profile.TotalVolume > 0 ? (gapVol / profile.TotalVolume) : 0;

            // LVN overlap: gap sits inside a topologically-identified low-volume node zone.
            if (!double.IsNaN(profile.LVN) && bottom <= profile.LvnZoneHigh && top >= profile.LvnZoneLow)
            {
                lvnMid = profile.LVN;
                isLvnVacuum = true;
            }

            // Volume vacuum: independently, the gap captured very little of the swing's volume.
            if (gapRatio <= (FvgVacuumVolumeThresholdPercent / 100.0))
                isVolumeVacuum = true;

            targetHvn = profile.Poc;
        }

        var fvg = new FairValueGapZone
        {
            Top            = top,
            Bottom         = bottom,
            OriginTime     = originTime,
            SwingStartTime = swingStartTime,
            GapVolumeRatio = gapRatio,
            SwingVwap      = vwap,
            IsPremium      = isPrem,
            IsLvnVacuum    = isLvnVacuum,
            IsVolumeVacuum = isVolumeVacuum,
            TargetHvnPrice = targetHvn,
            GapLvnMidpoint = lvnMid
        };

        list.Insert(0, fvg);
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
                }
            }
            else
            {
                if (FvgMitigationTriggered(fvg, testBreakingDown: !isBullishList))
                    list.RemoveAt(i);
            }
        }
    }

    internal static bool RangesOverlap(double top1, double btm1, double top2, double btm2)
    {
        double high1 = Math.Max(top1, btm1);
        double low1  = Math.Min(top1, btm1);
        double high2 = Math.Max(top2, btm2);
        double low2  = Math.Min(top2, btm2);

        return high1 >= low2 && low1 <= high2;
    }

    private void HideOverlappingFvgs()
    {
        bool keepRecent = FvgOverlapPreference == SmcOverlapPreference.KeepRecent;
        RemoveSelfOverlapsFvg(_bullishFvgs, keepRecent);
        RemoveSelfOverlapsFvg(_bearishFvgs, keepRecent);
    }

    internal static void RemoveSelfOverlapsFvg(List<FairValueGapZone> list, bool keepRecent)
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

    #endregion
}
