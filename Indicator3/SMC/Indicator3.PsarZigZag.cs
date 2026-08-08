namespace SmartMoneyConcepts;

// ============================================================================
// PSAR-driven ZigZag engine — embedded into Indicator3 (Smart Money Concepts)
//
// This is a self-contained port of the Parabolic SAR + ZigZag pivot tracker
// from Indicator1 (ZigZagOnParabolicSar), adapted for use as an internal
// swing-pivot supplier to the SMC market structure engine.
//
// KEY DIFFERENCE FROM INDICATOR1:
//   Each confirmed pivot carries a direction flag (IsHigh) so the market
//   structure engine knows whether a high or a low was just confirmed.
//   This lets ProcessMarketStructure() use PSAR-flip-confirmed pivots in
//   place of the raw crossUp/crossDn bar-extreme trackers.
//
// HOW THE SIGNAL WORKS:
//   When the SAR flips from bearish-above to bullish-below, the most recent
//   ZigZag extreme is a confirmed HIGH (price was making highs, SAR finally
//   caught it and flipped).  Similarly a flip from below to above confirms a
//   LOW.  On the tick the flip occurs:
//     _zzNewPivotThisTick = true
//     _zzNewPivotIsHigh   = true/false
//   These are consumed once by ProcessMarketStructure and are NOT sticky across
//   subsequent ticks of the same bar (the Core rollback/commit guard ensures
//   this on multi-tick bars).
// ============================================================================

using System;
using System.Collections.Generic;

/// <summary>
/// One confirmed (or forming) PSAR ZigZag turning point with direction info.
/// </summary>
internal struct PsarPivot
{
    public DateTime Time;
    public double   Price;
    public bool     IsHigh;   // true = swing high, false = swing low

    public PsarPivot(DateTime t, double p, bool isHigh)
    {
        Time   = t;
        Price  = p;
        IsHigh = isHigh;
    }
}

public partial class SmartMoneyConceptsIndicator
{
    // ── PSAR engine state ─────────────────────────────────────────────────────
    private bool   _zzSarInitialized;
    private bool   _zzIsBelow;          // true = SAR is below price (up-trend)
    private double _zzSarResult;
    private double _zzMaxMin;
    private double _zzAcceleration;
    private bool   _zzIsFirstTrendBar;
    private int    _zzPrevDirs;         // +1 or -1, tracks direction flip

    // ── ZigZag pivot tracking ─────────────────────────────────────────────────
    private readonly List<PsarPivot> _zzConfirmedPivots = new();
    private bool     _zzZzInitialized;
    private bool     _zzDirUp;
    private double   _zzExtremeVal;
    private DateTime _zzExtremeTime;
    private double   _zzLastPivotVal;
    private DateTime _zzLastPivotTime;
    private bool     _zzHasPivot;

    // ── Most-recent confirmed pivot by direction ───────────────────────────────
    // Kept as fast-access fields so ProcessMarketStructure doesn't need to
    // scan the full pivot list on every tick.
    private double   _zzLastConfirmedHighPrice = double.NaN;
    private DateTime _zzLastConfirmedHighTime;
    private int      _zzLastConfirmedHighAbsIdx;

    private double   _zzLastConfirmedLowPrice = double.NaN;
    private DateTime _zzLastConfirmedLowTime;
    private int      _zzLastConfirmedLowAbsIdx;

    // ── One-tick new-pivot signal (consumed by ProcessMarketStructure) ────────
    /// <summary>True on exactly the tick a new pivot is confirmed by the SAR flip.</summary>
    private bool _zzNewPivotThisTick;
    /// <summary>When <see cref="_zzNewPivotThisTick"/> is true: the direction of the newly confirmed pivot.</summary>
    private bool _zzNewPivotIsHigh;

    // ── Rollback support (mirrors the pattern in Indicator1.Core.cs) ──────────
    private int              _zzLastBarCount = -1;
    private PsarZigZagState  _zzCommittedState;
    private List<PsarPivot>  _zzCommittedPivots = new();

    // ── State snapshot struct (for rollback on multi-tick bars) ───────────────
    private struct PsarZigZagState
    {
        // SAR
        public bool   SarInitialized;
        public bool   IsBelow;
        public double SarResult;
        public double MaxMin;
        public double Acceleration;
        public bool   IsFirstTrendBar;
        public int    PrevDirs;
        // ZigZag
        public bool     ZzInitialized;
        public bool     ZzDirUp;
        public double   ZzExtremeVal;
        public DateTime ZzExtremeTime;
        public double   ZzLastPivotVal;
        public DateTime ZzLastPivotTime;
        public bool     ZzHasPivot;
        // Latest pivot refs
        public double   LastHighPrice;
        public DateTime LastHighTime;
        public int      LastHighAbsIdx;
        public double   LastLowPrice;
        public DateTime LastLowTime;
        public int      LastLowAbsIdx;
        // Signal
        public bool     NewPivotThisTick;
        public bool     NewPivotIsHigh;
    }

    // ── Main entry point — called each OnUpdate tick ──────────────────────────

    /// <summary>
    /// Runs the PSAR engine and ZigZag pivot tracker for the current bar/tick.
    /// After this call, <see cref="_zzNewPivotThisTick"/> and
    /// <see cref="_zzNewPivotIsHigh"/> reflect whether a new pivot was just confirmed.
    /// </summary>
    private void UpdatePsarZigZag()
    {
        if (this.Count < 2)
        {
            _zzNewPivotThisTick = false;
            return;
        }

        // ── Rollback / commit for multi-tick real-time bars (mirrors Indicator1) ──
        if (this.Count > _zzLastBarCount)
        {
            // New bar opened: commit current state.
            SavePsarZigZagState(ref _zzCommittedState);
            _zzCommittedPivots = _zzLastBarCount == -1
                ? new List<PsarPivot>()
                : new List<PsarPivot>(_zzConfirmedPivots);
            _zzLastBarCount = this.Count;
        }
        else
        {
            // Same bar, new tick: roll back to committed state before recomputing.
            LoadPsarZigZagState(ref _zzCommittedState);
            _zzConfirmedPivots.Clear();
            _zzConfirmedPivots.AddRange(_zzCommittedPivots);
        }

        // Reset the one-tick signal before computing this tick.
        _zzNewPivotThisTick = false;
        _zzNewPivotIsHigh   = false;

        // ── 1. Parabolic SAR (same algorithm as Indicator1.Core.cs) ──────────
        if (!_zzSarInitialized)
        {
            _zzIsBelow         = this.Close(0) > this.Close(1);
            _zzMaxMin          = _zzIsBelow ? this.High(0) : this.Low(0);
            _zzSarResult       = _zzIsBelow ? this.Low(1)  : this.High(1);
            _zzAcceleration    = ZzSarStart;
            _zzIsFirstTrendBar = true;
            _zzSarInitialized  = true;
        }
        else
        {
            _zzIsFirstTrendBar = false;
            _zzSarResult = _zzSarResult + _zzAcceleration * (_zzMaxMin - _zzSarResult);

            if (_zzIsBelow)
            {
                if (_zzSarResult > this.Low(0))
                {
                    _zzIsFirstTrendBar = true;
                    _zzIsBelow         = false;
                    _zzSarResult       = Math.Max(this.High(0), _zzMaxMin);
                    _zzMaxMin          = this.Low(0);
                    _zzAcceleration    = ZzSarStart;
                }
            }
            else
            {
                if (_zzSarResult < this.High(0))
                {
                    _zzIsFirstTrendBar = true;
                    _zzIsBelow         = true;
                    _zzSarResult       = Math.Min(this.Low(0), _zzMaxMin);
                    _zzMaxMin          = this.High(0);
                    _zzAcceleration    = ZzSarStart;
                }
            }

            if (!_zzIsFirstTrendBar)
            {
                if (_zzIsBelow)
                {
                    if (this.High(0) > _zzMaxMin)
                    {
                        _zzMaxMin       = this.High(0);
                        _zzAcceleration = Math.Min(_zzAcceleration + ZzSarIncrement, ZzSarMaximum);
                    }
                }
                else
                {
                    if (this.Low(0) < _zzMaxMin)
                    {
                        _zzMaxMin       = this.Low(0);
                        _zzAcceleration = Math.Min(_zzAcceleration + ZzSarIncrement, ZzSarMaximum);
                    }
                }
            }

            _zzSarResult = _zzIsBelow
                ? Math.Min(_zzSarResult, this.Low(1))
                : Math.Max(_zzSarResult, this.High(1));
        }

        int dirs = _zzSarResult < this.Close(0) ? 1 : -1;

        // ── 2. ZigZag pivot tracker ────────────────────────────────────────────
        // trendUp == true  means SAR is below price (isBelow = true): bullish leg.
        // On a bullish leg the ZigZag tracks highs; a flip to bearish confirms a HIGH.
        // On a bearish leg the ZigZag tracks lows; a flip to bullish confirms a LOW.
        UpdateZzInternal(_zzIsBelow);

        _zzPrevDirs = dirs;
    }

    // Mirrors Indicator1's UpdateZigZag but also sets _zzLastConfirmedHigh/Low
    // and the one-tick signal on each pivot confirmation.
    private void UpdateZzInternal(bool trendUp)
    {
        DateTime t = this.Time(0);

        if (!_zzZzInitialized)
        {
            _zzDirUp        = trendUp;
            _zzExtremeVal   = trendUp ? this.High(0) : this.Low(0);
            _zzExtremeTime  = t;
            _zzLastPivotVal  = _zzExtremeVal;
            _zzLastPivotTime = t;
            _zzHasPivot      = true;
            _zzZzInitialized = true;
            return;
        }

        // Extend the current extreme in the direction of the active leg.
        if (_zzDirUp)
        {
            if (this.High(0) > _zzExtremeVal)
            {
                _zzExtremeVal  = this.High(0);
                _zzExtremeTime = t;
            }
        }
        else
        {
            if (this.Low(0) < _zzExtremeVal)
            {
                _zzExtremeVal  = this.Low(0);
                _zzExtremeTime = t;
            }
        }

        bool flip = trendUp != _zzDirUp;
        if (flip)
        {
            // The just-ended leg's extreme is a confirmed pivot.
            // _zzDirUp == true means the ending leg was BULLISH → the extreme was a HIGH.
            bool endedLegIsHigh = _zzDirUp;

            if (_zzHasPivot)
            {
                // Add the previous pivot first (start of the ending leg).
                _zzConfirmedPivots.Add(new PsarPivot(_zzLastPivotTime, _zzLastPivotVal, !endedLegIsHigh));
                // Then the extreme that just got confirmed.
                _zzConfirmedPivots.Add(new PsarPivot(_zzExtremeTime, _zzExtremeVal, endedLegIsHigh));
                if (_zzConfirmedPivots.Count > 400)
                    _zzConfirmedPivots.RemoveRange(0, _zzConfirmedPivots.Count - 400);
            }

            // Update fast-access latest-pivot-by-direction fields.
            if (endedLegIsHigh)
            {
                _zzLastConfirmedHighPrice  = _zzExtremeVal;
                _zzLastConfirmedHighTime   = _zzExtremeTime;
                _zzLastConfirmedHighAbsIdx = FindAbsIdxByTime(_zzExtremeTime);
            }
            else
            {
                _zzLastConfirmedLowPrice  = _zzExtremeVal;
                _zzLastConfirmedLowTime   = _zzExtremeTime;
                _zzLastConfirmedLowAbsIdx = FindAbsIdxByTime(_zzExtremeTime);
            }

            // Emit the one-tick signal.
            _zzNewPivotThisTick = true;
            _zzNewPivotIsHigh   = endedLegIsHigh;

            // Start the new leg.
            _zzLastPivotVal  = _zzExtremeVal;
            _zzLastPivotTime = _zzExtremeTime;
            _zzDirUp         = trendUp;
            _zzExtremeVal    = trendUp ? this.High(0) : this.Low(0);
            _zzExtremeTime   = t;
        }
    }

    // ── Time → absolute bar index helper (O(log n) binary search) ────────────

    private int FindAbsIdxByTime(DateTime time)
    {
        // Walk backward from the current bar — the pivot was recently confirmed so
        // it is almost always within the last few dozen bars.  Linear scan bounded
        // by MaxStructureLines * 2 is fast enough for this use-case.
        int limit = Math.Min(this.Count, MaxStructureLines * 2 + 50);
        for (int off = 0; off < limit; off++)
        {
            if (this.Time(off) == time)
                return (this.Count - 1) - off;
        }
        // Fallback: current bar index.
        return this.Count - 1;
    }

    // ── State save / restore ──────────────────────────────────────────────────

    private void SavePsarZigZagState(ref PsarZigZagState s)
    {
        s.SarInitialized   = _zzSarInitialized;
        s.IsBelow          = _zzIsBelow;
        s.SarResult        = _zzSarResult;
        s.MaxMin           = _zzMaxMin;
        s.Acceleration     = _zzAcceleration;
        s.IsFirstTrendBar  = _zzIsFirstTrendBar;
        s.PrevDirs         = _zzPrevDirs;

        s.ZzInitialized    = _zzZzInitialized;
        s.ZzDirUp          = _zzDirUp;
        s.ZzExtremeVal     = _zzExtremeVal;
        s.ZzExtremeTime    = _zzExtremeTime;
        s.ZzLastPivotVal   = _zzLastPivotVal;
        s.ZzLastPivotTime  = _zzLastPivotTime;
        s.ZzHasPivot       = _zzHasPivot;

        s.LastHighPrice    = _zzLastConfirmedHighPrice;
        s.LastHighTime     = _zzLastConfirmedHighTime;
        s.LastHighAbsIdx   = _zzLastConfirmedHighAbsIdx;
        s.LastLowPrice     = _zzLastConfirmedLowPrice;
        s.LastLowTime      = _zzLastConfirmedLowTime;
        s.LastLowAbsIdx    = _zzLastConfirmedLowAbsIdx;

        s.NewPivotThisTick = _zzNewPivotThisTick;
        s.NewPivotIsHigh   = _zzNewPivotIsHigh;
    }

    private void LoadPsarZigZagState(ref PsarZigZagState s)
    {
        _zzSarInitialized  = s.SarInitialized;
        _zzIsBelow         = s.IsBelow;
        _zzSarResult       = s.SarResult;
        _zzMaxMin          = s.MaxMin;
        _zzAcceleration    = s.Acceleration;
        _zzIsFirstTrendBar = s.IsFirstTrendBar;
        _zzPrevDirs        = s.PrevDirs;

        _zzZzInitialized   = s.ZzInitialized;
        _zzDirUp           = s.ZzDirUp;
        _zzExtremeVal      = s.ZzExtremeVal;
        _zzExtremeTime     = s.ZzExtremeTime;
        _zzLastPivotVal    = s.ZzLastPivotVal;
        _zzLastPivotTime   = s.ZzLastPivotTime;
        _zzHasPivot        = s.ZzHasPivot;

        _zzLastConfirmedHighPrice  = s.LastHighPrice;
        _zzLastConfirmedHighTime   = s.LastHighTime;
        _zzLastConfirmedHighAbsIdx = s.LastHighAbsIdx;
        _zzLastConfirmedLowPrice   = s.LastLowPrice;
        _zzLastConfirmedLowTime    = s.LastLowTime;
        _zzLastConfirmedLowAbsIdx  = s.LastLowAbsIdx;

        _zzNewPivotThisTick = s.NewPivotThisTick;
        _zzNewPivotIsHigh   = s.NewPivotIsHigh;
    }

    /// <summary>
    /// Resets all PSAR ZigZag state to the initial condition.
    /// Called from <see cref="SmartMoneyConceptsIndicator.OnInit"/>.
    /// </summary>
    private void ResetPsarZigZag()
    {
        _zzSarInitialized  = false;
        _zzIsBelow         = false;
        _zzSarResult       = 0;
        _zzMaxMin          = 0;
        _zzAcceleration    = ZzSarStart;
        _zzIsFirstTrendBar = false;
        _zzPrevDirs        = 0;

        _zzZzInitialized   = false;
        _zzDirUp           = false;
        _zzExtremeVal      = 0;
        _zzExtremeTime     = DateTime.MinValue;
        _zzLastPivotVal    = 0;
        _zzLastPivotTime   = DateTime.MinValue;
        _zzHasPivot        = false;

        _zzLastConfirmedHighPrice  = double.NaN;
        _zzLastConfirmedHighTime   = DateTime.MinValue;
        _zzLastConfirmedHighAbsIdx = -1;
        _zzLastConfirmedLowPrice   = double.NaN;
        _zzLastConfirmedLowTime    = DateTime.MinValue;
        _zzLastConfirmedLowAbsIdx  = -1;

        _zzNewPivotThisTick = false;
        _zzNewPivotIsHigh   = false;

        _zzLastBarCount    = -1;
        _zzCommittedState  = default;
        _zzCommittedPivots.Clear();
        _zzConfirmedPivots.Clear();
    }
}
