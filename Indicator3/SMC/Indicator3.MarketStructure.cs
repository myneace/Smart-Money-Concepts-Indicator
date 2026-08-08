namespace SmartMoneyConcepts;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

public partial class SmartMoneyConceptsIndicator
{
    #region Structure line helpers

    private void TrimSegments(List<StructureSegment> segments)
    {
        int cap = MaxStructureLines + 1;
        while (segments.Count > cap)
            segments.RemoveAt(segments.Count - 1);
    }

    // Plain "push a brand new segment" (Pine's array.unshift with no prior truncation).
    private void AddNewSegment(List<StructureSegment> segments, DateTime x1, DateTime x2, double y, string text, Color color, DashStyle style)
    {
        segments.Insert(0, new StructureSegment
        {
            X1 = x1,
            X2 = x2,
            Y = y,
            Text = text,
            LineColor = color,
            Style = style,
            ShowBubble = ShowBubbles
        });
        TrimSegments(segments);
    }

    // The "sweep" pattern: truncate + dot + relabel-to-"x" the current most-recent segment, then
    // start a fresh one at the new level (Pine's dw.x2/style/txt update followed by a fresh unshift).
    private void MarkSweptAndStartNew(List<StructureSegment> segments, DateTime now, double level, Color color, string newText)
    {
        if (segments.Count > 0)
        {
            segments[0].X2 = now;
            segments[0].Style = DashStyle.Dot;
            segments[0].Text = "x";
        }
        AddNewSegment(segments, now, now, level, newText, color, DashStyle.Dash);
    }

    #endregion

    #region Market structure engine (equivalent of the Pine `structure()` method)

    private void ProcessMarketStructure()
    {
        bool draw = ShowSwingStructure;
        Color upCss = BullishStructureColor;
        Color dnCss = BearishStructureColor;

        // Bug fix: stage transitions and OB creation must only happen on a confirmed
        // (closed) bar. Tick updates may cause mid-bar close fluctuations that would
        // otherwise produce duplicate order blocks from a single price bar.
        // _barConfirmedForStructure is set in OnUpdate before this call.
        bool barConfirmed = _barConfirmedForStructure;

        // --- order block edge candidates, computed up front every bar (mirrors the top of structure()) ---
        int idbull = FindExtremeOffset(useMax: false, useOb: true); // lowest low since structure origin
        int idbear = FindExtremeOffset(useMax: true, useOb: true);  // highest high since structure origin

        // NOTE ON THE ATR USED HERE: the source script declares an *outer*, length-scaled ATR
        // (ta.atr(200) * ObAtrLength/5) that is otherwise unreferenced, and a same-named *inner*
        // raw ta.atr(200) local later in the same function. Pine's scoping makes it ambiguous
        // which one the order-block edge math actually sees. We use the length-scaled version,
        // since that's the only reading under which the exposed "ATR Divisor Length" input has
        // any effect at all — see the accompanying notes for the full explanation.
        double effAtrBear = AtrAt(idbear) * (ObAtrLength / 5.0);
        double effAtrBull = AtrAt(idbull) * (ObAtrLength / 5.0);

        double btmP, topP;
        if (ObConstruction == SmcObConstruction.Length)
        {
            double candBtm = this.High(idbear) - effAtrBear;
            btmP = candBtm < this.Low(idbear) ? this.Low(idbear) : candBtm;
            double candTop = this.Low(idbull) + effAtrBull;
            topP = candTop > this.High(idbull) ? this.High(idbull) : candTop;
        }
        else
        {
            btmP = this.Low(idbear);
            topP = this.High(idbull);
        }

        // --- swing extreme tracking (feeds crossUp / crossDn) ---
        // When UsePsarZigZag is enabled the cross signals come from confirmed PSAR ZigZag
        // pivot flips rather than the raw bar-extreme tracker.  This produces fewer, higher-
        // quality structural breaks anchored at PSAR-confirmed turning points.
        //
        // Mapping:
        //   A newly confirmed ZigZag LOW  (SAR flipped bullish) → crossUp  signal
        //     (price was falling, SAR caught the low, signals potential upswing start)
        //   A newly confirmed ZigZag HIGH (SAR flipped bearish) → crossDn signal
        //     (price was rising, SAR caught the high, signals potential downswing start)
        bool crossUp, crossDn;

        if (UsePsarZigZag)
        {
            // Use the one-tick signal from UpdatePsarZigZag().
            // _zzNewPivotThisTick is true only on the exact tick a SAR flip occurs.
            crossUp = _zzNewPivotThisTick && !_zzNewPivotIsHigh;  // confirmed LOW  → up
            crossDn = _zzNewPivotThisTick &&  _zzNewPivotIsHigh;  // confirmed HIGH → down

            // Keep the legacy _swingUp/_swingDn fields in sync with the ZigZag extremes
            // so any code that might reference them stays coherent.
            if (!double.IsNaN(_zzLastConfirmedHighPrice)) _swingUp = _zzLastConfirmedHighPrice;
            if (!double.IsNaN(_zzLastConfirmedLowPrice))  _swingDn = _zzLastConfirmedLowPrice;
        }
        else
        {
            // Original raw bar-extreme crossover (fallback / legacy mode).
            if (double.IsNaN(_swingUp)) _swingUp = this.High(0);
            if (double.IsNaN(_swingDn)) _swingDn = this.Low(0);

            crossUp = false;
            crossDn = false;
            if (this.High(0) > _swingUp)
            {
                _swingUp = this.High(0);
                _swingDn = this.Low(0);
                crossUp = true;
            }
            if (this.Low(0) < _swingDn)
            {
                _swingUp = this.High(0);
                _swingDn = this.Low(0);
                crossDn = true;
            }
        }

        // --- stage 0: first-ever initialization ---
        if (_structureStage == 0)
        {
            _structureLocIdx = this.Count - 1;
            _tempExtremeIdx  = this.Count - 1;

            // Seed the initial BOS/CHoCH levels.
            // With PSAR ZigZag: prefer the first confirmed high/low if already available
            // (they may already be set by the time stage-0 runs on bar > 2).  Fall back
            // to the current bar's raw high/low, same as the original.
            double initBos   = (UsePsarZigZag && !double.IsNaN(_zzLastConfirmedHighPrice))
                                   ? _zzLastConfirmedHighPrice : this.High(0);
            double initChoch = (UsePsarZigZag && !double.IsNaN(_zzLastConfirmedLowPrice))
                                   ? _zzLastConfirmedLowPrice  : this.Low(0);

            _bosLevel   = initBos;
            _chochLevel = initChoch;
            _trend      = 0;
            _structureStage = 1;

            if (draw)
            {
                AddNewSegment(_bullSegments, this.Time(0), this.Time(0), initBos,   "CHoCH", upCss, DashStyle.Dash);
                AddNewSegment(_bearSegments, this.Time(0), this.Time(0), initChoch, "CHoCH", dnCss, DashStyle.Dash);
            }
        }

        // --- stage 1: waiting for the first break to establish an initial trend ---
        if (_structureStage == 1)
        {
            // Update the initial levels when a new PSAR pivot arrives (stage-1 only).
            // This keeps the seeded BOS/CHoCH levels fresh while price is still
            // discovering the first trend direction.
            if (UsePsarZigZag && _zzNewPivotThisTick)
            {
                if (!_zzNewPivotIsHigh && !double.IsNaN(_zzLastConfirmedLowPrice))
                {
                    // New confirmed low → update the CHoCH (support) seed.
                    _chochLevel = _zzLastConfirmedLowPrice;
                    if (draw && _bearSegments.Count > 0)
                        _bearSegments[0].Y = _chochLevel;
                }
                else if (_zzNewPivotIsHigh && !double.IsNaN(_zzLastConfirmedHighPrice))
                {
                    // New confirmed high → update the BOS (resistance) seed.
                    _bosLevel = _zzLastConfirmedHighPrice;
                    if (draw && _bullSegments.Count > 0)
                        _bullSegments[0].Y = _bosLevel;
                }
            }

            if (ShowSweeps && this.Low(0) <= _chochLevel && this.Close(0) >= _chochLevel)
            {
                _chochLevel = this.Low(0);
                if (draw)
                    MarkSweptAndStartNew(_bearSegments, this.Time(0), this.Low(0), dnCss, "CHoCH");
            }
            else if (ShowSweeps && this.High(0) >= _bosLevel && this.Close(0) <= _bosLevel)
            {
                _bosLevel = this.High(0);
                if (draw)
                    MarkSweptAndStartNew(_bullSegments, this.Time(0), this.High(0), upCss, "CHoCH");
            }
            // Bug fix: only create OB + advance stage on a confirmed bar, not on mid-tick closes.
            else if (barConfirmed && this.Close(0) <= _chochLevel)
            {
                CreateOrderBlock(_bullishObs, true, topP, idbull, (this.Count - 1) - idbull);
                _lastEventType = "choch";
                _trend = -1;
                _chochLevel = _bosLevel;
                _bosLevel = double.NaN;
                _structureStage = 2;
                _structureLocIdx = this.Count - 1;
                _mainExtreme = this.Low(0);
                _tempExtremeIdx = _structureLocIdx;

                if (draw && _bearSegments.Count > 0)
                {
                    _bearSegments[0].X2 = this.Time(0);
                    _bearSegments[0].Style = DashStyle.Solid;
                }
            }
            else if (barConfirmed && this.Close(0) >= _bosLevel)
            {
                CreateOrderBlock(_bearishObs, false, btmP, idbear, (this.Count - 1) - idbear);
                _lastEventType = "choch";
                _trend = 1;
                _bosLevel = double.NaN;
                _structureStage = 2;
                _structureLocIdx = this.Count - 1;
                _mainExtreme = this.High(0);
                _tempExtremeIdx = _structureLocIdx;

                if (draw && _bullSegments.Count > 0)
                {
                    _bullSegments[0].X2 = this.Time(0);
                    _bullSegments[0].Style = DashStyle.Solid;
                }
            }
        }

        // --- stage 2: established trend, tracking BOS (continuation) / CHoCH (reversal) ---
        // Bug fix: only run the trend engine on a confirmed bar to prevent duplicate OBs.
        if (_structureStage == 2 && barConfirmed)
        {
            if (_trend == -1)
                ProcessBearishTrend(draw, upCss, dnCss, idbull, idbear, topP, btmP, crossUp);
            else if (_trend == 1)
                ProcessBullishTrend(draw, upCss, dnCss, idbull, idbear, topP, btmP, crossDn);
        }
    }

    // trend == -1 branch of the Pine switch (mirrors ProcessBullishTrend with sides swapped).
    private void ProcessBearishTrend(bool draw, Color upCss, Color dnCss, int idbull, int idbear, double topP, double btmP, bool crossUp)
    {
        if (this.Low(0) <= _mainExtreme)
        {
            _mainExtreme = this.Low(0);
            _tempExtremeIdx = this.Count - 1;
        }

        // Adjusted Points: prefer ZigZag-confirmed pivot high as the CHoCH anchor when
        // UsePsarZigZag is active; fall back to the traditional SwingLength-period pivot.
        if (UsePsarZigZag)
        {
            // A newly confirmed ZigZag HIGH while in a bearish trend can tighten the
            // CHoCH level to a fresher, PSAR-confirmed resistance point.
            if (_zzNewPivotThisTick && _zzNewPivotIsHigh
                && !double.IsNaN(_zzLastConfirmedHighPrice)
                && !double.IsNaN(_bosLevel)
                && _zzLastConfirmedHighPrice < _chochLevel)
            {
                _chochLevel = _zzLastConfirmedHighPrice;
                _structureLocIdx = _zzLastConfirmedHighAbsIdx >= 0
                    ? _zzLastConfirmedHighAbsIdx : _structureLocIdx;
                _tempExtremeIdx  = _structureLocIdx;

                if (draw && _bullSegments.Count > 0)
                {
                    _bullSegments[0].X1 = _zzLastConfirmedHighTime;
                    _bullSegments[0].X2 = this.Time(0);
                    _bullSegments[0].Y  = _zzLastConfirmedHighPrice;
                }
            }
        }
        else if ((this.Count - 1) % SwingLength == 0)
        {
            if (!double.IsNaN(_bosLevel) && StructureAlgorithm == SmcStructureAlgorithm.AdjustedPoints && _pivotHighPrice.HasValue)
            {
                if (_pivotHighPrice.Value < _chochLevel)
                {
                    _chochLevel = _pivotHighPrice.Value;
                    _structureLocIdx = _pivotHighAbsIdx;
                    _tempExtremeIdx = _pivotHighAbsIdx;

                    if (draw && _bullSegments.Count > 0)
                    {
                        _bullSegments[0].X1 = _pivotHighTime;
                        _bullSegments[0].X2 = this.Time(0);
                        _bullSegments[0].Y = _pivotHighPrice.Value;
                    }
                }
            }
        }

        if (double.IsNaN(_bosLevel))
        {
            // crossUp == true when a ZigZag LOW is confirmed (PSAR mode) or when
            // a new raw-bar high extreme is printed (legacy mode).
            // In PSAR mode we also require the low to be confirmed (the crossUp signal
            // IS the pivot confirmation — no additional candle-color filter needed
            // because PSAR already smooths out single-candle noise).
            bool bosSignal = UsePsarZigZag
                ? crossUp   // pure PSAR flip confirmation
                : (crossUp && this.Close(0) > this.Open(0) && this.Close(1) > this.Open(1));

            if (bosSignal)
            {
                // Anchor BOS at the PSAR-confirmed low (ZigZag mode) or raw extreme (legacy).
                _bosLevel = UsePsarZigZag && !double.IsNaN(_zzLastConfirmedLowPrice)
                    ? _zzLastConfirmedLowPrice
                    : _mainExtreme;

                if (UsePsarZigZag && _zzLastConfirmedLowAbsIdx >= 0)
                    _structureLocIdx = _zzLastConfirmedLowAbsIdx;
                else
                    _structureLocIdx = _tempExtremeIdx;

                if (draw)
                {
                    int off = (this.Count - 1) - _structureLocIdx;
                    if (off < 0) off = 0;
                    AddNewSegment(_bearSegments, this.Time(off), this.Time(0), this.Low(off), "BOS", dnCss, DashStyle.Dash);
                }
            }
        }

        if (!double.IsNaN(_bosLevel) && draw && _bearSegments.Count > 0)
            _bearSegments[0].X2 = this.Time(0);
        if (draw && _bullSegments.Count > 0)
            _bullSegments[0].X2 = this.Time(0);

        // --- BOS side (lower level, continuation) ---
        if (ShowSweeps && !double.IsNaN(_bosLevel) && this.Low(0) <= _bosLevel && this.Close(0) >= _bosLevel)
        {
            _bosLevel = this.Low(0);
            if (draw)
                MarkSweptAndStartNew(_bearSegments, this.Time(0), this.Low(0), dnCss, "BOS");
        }
        else if (!double.IsNaN(_bosLevel) && this.Close(0) <= _bosLevel)
        {
            _lastEventType = "bos";
            CreateOrderBlock(_bearishObs, false, btmP, idbear, (this.Count - 1) - idbear);
            int id = FindExtremeOffset(useMax: true, useOb: false);
            _structureLocIdx = (this.Count - 1) - id;
            _bosLevel = double.NaN;
            _chochLevel = this.High(id);

            if (draw)
            {
                if (_bearSegments.Count > 0) { _bearSegments[0].X2 = this.Time(0); _bearSegments[0].Style = DashStyle.Solid; }
                if (_bullSegments.Count > 0) { _bullSegments[0].X1 = this.Time(id); _bullSegments[0].X2 = this.Time(0); _bullSegments[0].Y = this.High(id); }
            }
        }

        // --- CHoCH side (upper level, reversal) ---
        if (ShowSweeps && this.High(0) >= _chochLevel && this.Close(0) <= _chochLevel)
        {
            _chochLevel = this.High(0);
            if (draw)
                MarkSweptAndStartNew(_bullSegments, this.Time(0), this.High(0), upCss, "CHoCH");
        }
        else if (this.Close(0) >= _chochLevel)
        {
            _lastEventType = "choch";
            CreateOrderBlock(_bullishObs, true, topP, idbull, (this.Count - 1) - idbull);
            int id = FindExtremeOffset(useMax: false, useOb: false);

            if (double.IsNaN(_bosLevel))
            {
                _chochLevel = this.Low(id);
                if (draw)
                {
                    AddNewSegment(_bullSegments, this.Time(0), this.Time(0), this.Low(0), "BOS", dnCss, DashStyle.Dash);
                    if (_bearSegments.Count > 0)
                        _bearSegments[0].X1 = TimeAt(_tempExtremeIdx);
                }
            }
            else
            {
                _chochLevel = _bosLevel;
            }

            _bosLevel = double.NaN;
            _mainExtreme = this.High(0);
            _trend = 1;
            _structureLocIdx = this.Count - 1;
            _tempExtremeIdx = _structureLocIdx;

            if (draw)
            {
                if (_bullSegments.Count > 0)
                {
                    _bullSegments[0].X2 = this.Time(0);
                    _bullSegments[0].Text = "CHoCH";
                    _bullSegments[0].Style = DashStyle.Solid;
                }
                if (_bearSegments.Count > 0)
                {
                    _bearSegments[0].X2 = this.Time(0);
                    _bearSegments[0].Y = _chochLevel;
                    _bearSegments[0].Text = "CHoCH";
                }
            }
        }
    }

    // trend == 1 branch — mirror of ProcessBearishTrend with bull/bear sides swapped.
    private void ProcessBullishTrend(bool draw, Color upCss, Color dnCss, int idbull, int idbear, double topP, double btmP, bool crossDn)
    {
        if (this.High(0) >= _mainExtreme)
        {
            _mainExtreme = this.High(0);
            _tempExtremeIdx = this.Count - 1;
        }

        if (double.IsNaN(_bosLevel))
        {
            // crossDn == true when a ZigZag HIGH is confirmed (PSAR mode) or when
            // a new raw-bar low extreme is printed (legacy mode).
            bool bosSignal = UsePsarZigZag
                ? crossDn   // pure PSAR flip confirmation
                : (crossDn && this.Close(0) < this.Open(0) && this.Close(1) < this.Open(1));

            if (bosSignal)
            {
                // Anchor BOS at the PSAR-confirmed high (ZigZag mode) or raw extreme (legacy).
                _bosLevel = UsePsarZigZag && !double.IsNaN(_zzLastConfirmedHighPrice)
                    ? _zzLastConfirmedHighPrice
                    : _mainExtreme;

                if (UsePsarZigZag && _zzLastConfirmedHighAbsIdx >= 0)
                    _structureLocIdx = _zzLastConfirmedHighAbsIdx;
                else
                    _structureLocIdx = _tempExtremeIdx;

                if (draw)
                {
                    int off = (this.Count - 1) - _structureLocIdx;
                    if (off < 0) off = 0;
                    AddNewSegment(_bullSegments, this.Time(off), this.Time(0), this.High(off), "BOS", upCss, DashStyle.Dash);
                }
            }
        }

        // Adjusted Points: prefer ZigZag-confirmed pivot low as the CHoCH anchor when
        // UsePsarZigZag is active; fall back to the traditional SwingLength-period pivot.
        if (UsePsarZigZag)
        {
            // A newly confirmed ZigZag LOW while in a bullish trend can tighten the
            // CHoCH level to a fresher, PSAR-confirmed support point.
            if (_zzNewPivotThisTick && !_zzNewPivotIsHigh
                && !double.IsNaN(_zzLastConfirmedLowPrice)
                && !double.IsNaN(_bosLevel)
                && _zzLastConfirmedLowPrice > _chochLevel)
            {
                _chochLevel = _zzLastConfirmedLowPrice;
                _structureLocIdx = _zzLastConfirmedLowAbsIdx >= 0
                    ? _zzLastConfirmedLowAbsIdx : _structureLocIdx;
                _tempExtremeIdx  = _structureLocIdx;

                if (draw && _bearSegments.Count > 0)
                {
                    _bearSegments[0].X1 = _zzLastConfirmedLowTime;
                    _bearSegments[0].X2 = this.Time(0);
                    _bearSegments[0].Y  = _zzLastConfirmedLowPrice;
                }
            }
        }
        else if ((this.Count - 1) % SwingLength == 0)
        {
            if (!double.IsNaN(_bosLevel) && StructureAlgorithm == SmcStructureAlgorithm.AdjustedPoints && _pivotLowPrice.HasValue)
            {
                if (_pivotLowPrice.Value > _chochLevel)
                {
                    _chochLevel = _pivotLowPrice.Value;
                    _structureLocIdx = _pivotLowAbsIdx;
                    _tempExtremeIdx = _pivotLowAbsIdx;

                    if (draw && _bearSegments.Count > 0)
                    {
                        _bearSegments[0].X1 = _pivotLowTime;
                        _bearSegments[0].X2 = this.Time(0);
                        _bearSegments[0].Y = _pivotLowPrice.Value;
                    }
                }
            }
        }

        if (!double.IsNaN(_bosLevel) && draw && _bullSegments.Count > 0)
            _bullSegments[0].X2 = this.Time(0);
        if (draw && _bearSegments.Count > 0)
            _bearSegments[0].X2 = this.Time(0);

        // --- BOS side (upper level, continuation) ---
        if (ShowSweeps && !double.IsNaN(_bosLevel) && this.High(0) >= _bosLevel && this.Close(0) <= _bosLevel)
        {
            _bosLevel = this.High(0);
            if (draw)
                MarkSweptAndStartNew(_bullSegments, this.Time(0), this.High(0), upCss, "BOS");
        }
        else if (!double.IsNaN(_bosLevel) && this.Close(0) >= _bosLevel)
        {
            _lastEventType = "bos";
            CreateOrderBlock(_bullishObs, true, topP, idbull, (this.Count - 1) - idbull);
            int id = FindExtremeOffset(useMax: false, useOb: false);
            _structureLocIdx = (this.Count - 1) - id;
            _bosLevel = double.NaN;
            _chochLevel = this.Low(id);

            if (draw)
            {
                if (_bullSegments.Count > 0) { _bullSegments[0].X2 = this.Time(0); _bullSegments[0].Style = DashStyle.Solid; }
                if (_bearSegments.Count > 0) { _bearSegments[0].X1 = this.Time(id); _bearSegments[0].X2 = this.Time(0); _bearSegments[0].Y = this.Low(id); }
            }
        }

        // --- CHoCH side (lower level, reversal) ---
        if (ShowSweeps && this.Low(0) <= _chochLevel && this.Close(0) >= _chochLevel)
        {
            _chochLevel = this.Low(0);
            if (draw)
                MarkSweptAndStartNew(_bearSegments, this.Time(0), this.Low(0), dnCss, "CHoCH");
        }
        else if (this.Close(0) <= _chochLevel)
        {
            _lastEventType = "choch";
            CreateOrderBlock(_bearishObs, false, btmP, idbear, (this.Count - 1) - idbear);
            int id = FindExtremeOffset(useMax: true, useOb: false);

            if (double.IsNaN(_bosLevel))
            {
                _chochLevel = this.High(id);
                if (draw)
                {
                    AddNewSegment(_bullSegments, this.Time(0), this.Time(0), this.High(0), "BOS", upCss, DashStyle.Dash);
                    if (_bullSegments.Count > 0)
                        _bullSegments[0].X1 = TimeAt(_tempExtremeIdx);
                }
            }
            else
            {
                _chochLevel = _bosLevel;
            }

            _bosLevel = double.NaN;
            _mainExtreme = this.Low(0);
            _trend = -1;
            _structureLocIdx = this.Count - 1;
            _tempExtremeIdx = _structureLocIdx;

            if (draw)
            {
                if (_bearSegments.Count > 0)
                {
                    _bearSegments[0].X2 = this.Time(0);
                    _bearSegments[0].Text = "CHoCH";
                    _bearSegments[0].Style = DashStyle.Solid;
                }
                if (_bullSegments.Count > 0)
                {
                    _bullSegments[0].Y = _chochLevel;
                    _bullSegments[0].X2 = this.Time(0);
                    _bullSegments[0].Text = "CHoCH";
                }
            }
        }
    }

    #endregion
}
