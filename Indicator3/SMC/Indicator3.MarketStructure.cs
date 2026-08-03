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

        // --- swing extreme tracking (feeds crossUp/crossDn) ---
        if (double.IsNaN(_swingUp)) _swingUp = this.High(0);
        if (double.IsNaN(_swingDn)) _swingDn = this.Low(0);

        bool crossUp = false, crossDn = false;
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

        // --- stage 0: first-ever initialization ---
        if (_structureStage == 0)
        {
            _structureLocIdx = this.Count - 1;
            _tempExtremeIdx = this.Count - 1;
            _bosLevel = this.High(0);
            _chochLevel = this.Low(0);
            _trend = 0;
            _structureStage = 1;

            if (draw)
            {
                AddNewSegment(_bullSegments, this.Time(0), this.Time(0), this.High(0), "CHoCH", upCss, DashStyle.Dash);
                AddNewSegment(_bearSegments, this.Time(0), this.Time(0), this.Low(0), "CHoCH", dnCss, DashStyle.Dash);
            }
        }

        // --- stage 1: waiting for the first break to establish an initial trend ---
        if (_structureStage == 1)
        {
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

        if ((this.Count - 1) % SwingLength == 0)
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
            if (crossUp && this.Close(0) > this.Open(0) && this.Close(1) > this.Open(1))
            {
                _bosLevel = _mainExtreme;
                _structureLocIdx = _tempExtremeIdx;

                if (draw)
                {
                    int off = (this.Count - 1) - _structureLocIdx;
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
            if (crossDn && this.Close(0) < this.Open(0) && this.Close(1) < this.Open(1))
            {
                _bosLevel = _mainExtreme;
                _structureLocIdx = _tempExtremeIdx;

                if (draw)
                {
                    int off = (this.Count - 1) - _structureLocIdx;
                    AddNewSegment(_bullSegments, this.Time(off), this.Time(0), this.High(off), "BOS", upCss, DashStyle.Dash);
                }
            }
        }

        if ((this.Count - 1) % SwingLength == 0)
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
