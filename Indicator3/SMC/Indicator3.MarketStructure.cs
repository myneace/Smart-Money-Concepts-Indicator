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
    private void AddNewSegment(List<StructureSegment> segments, DateTime x1, DateTime x2, double y, string text, Color color, DashStyle style, SwingProfile? profile = null, int barCount = 1, string cvdLabel = "")
    {
        var seg = new StructureSegment
        {
            X1 = x1,
            X2 = x2,
            Y = y,
            Text = text,
            LineColor = color,
            Style = style,
            ShowBubble = ShowBubbles,
            BarCount = barCount,
            CvdDivergenceLabel = cvdLabel
        };

        if (profile != null && profile.IsValid)
        {
            seg.SegmentPoc = profile.Poc;
            seg.SegmentVwap = profile.Vwap;
            seg.SegmentNetDelta = profile.NetDelta;
            seg.SegmentDeltaRatio = profile.DeltaRatio;
            seg.HasSegmentProfile = true;
        }

        segments.Insert(0, seg);
        TrimSegments(segments);
    }

    // The "sweep" pattern: truncate + dot + relabel-to-"x" the current most-recent segment, then
    // start a fresh one at the new level (Pine's dw.x2/style/txt update followed by a fresh unshift).
    private void MarkSweptAndStartNew(List<StructureSegment> segments, DateTime now, double level, Color color, string newText, bool isBullishSweep)
    {
        if (segments.Count > 0)
        {
            segments[0].X2 = now;
            segments[0].Style = DashStyle.Dot;
            segments[0].Text = "x";

            // BUG 6 FIX: Evaluate sweep absorption on the wick only, not the full bar.
            // For a bullish sweep (low wick break) use bottomThirdDelta; for bearish use topThirdDelta.
            var (bottomThird, topThird, _) = GetMicroDeltaProfile(0, this.Low(0), this.High(0));
            double wickDelta = isBullishSweep ? bottomThird : topThird;
            if ((isBullishSweep && wickDelta > 0) || (!isBullishSweep && wickDelta < 0))
            {
                segments[0].IsAbsorptionSweep = true;
            }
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

        // --- order block edge candidates, computed up front every bar (mirrors the top of structure()) ---
        int idbull = FindExtremeOffset(useMax: false, useOb: true); // lowest low since structure origin
        int idbear = FindExtremeOffset(useMax: true, useOb: true);  // highest high since structure origin

        double effAtrBear = AtrAt(idbear) * (ObAtrLength / 5.0);
        double effAtrBull = AtrAt(idbull) * (ObAtrLength / 5.0);

        double btmP, topP;
        if (ObConstruction == SmcObConstruction.Length && !double.IsNaN(effAtrBear) && !double.IsNaN(effAtrBull))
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
        bool crossUp, crossDn;

        if (UsePsarZigZag)
        {
            // Use the one-tick signal from UpdatePsarZigZag().
            crossUp = _zzNewPivotThisTick && !_zzNewPivotIsHigh;  // confirmed LOW  → up
            crossDn = _zzNewPivotThisTick &&  _zzNewPivotIsHigh;  // confirmed HIGH → down

            if (!double.IsNaN(_zzLastConfirmedHighPrice)) _swingUp = _zzLastConfirmedHighPrice;
            if (!double.IsNaN(_zzLastConfirmedLowPrice))  _swingDn = _zzLastConfirmedLowPrice;
        }
        else
        {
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
            if (UsePsarZigZag && _zzNewPivotThisTick)
            {
                if (!_zzNewPivotIsHigh && !double.IsNaN(_zzLastConfirmedLowPrice))
                {
                    _chochLevel = _zzLastConfirmedLowPrice;
                    if (draw && _bearSegments.Count > 0)
                        _bearSegments[0].Y = _chochLevel;
                }
                else if (_zzNewPivotIsHigh && !double.IsNaN(_zzLastConfirmedHighPrice))
                {
                    _bosLevel = _zzLastConfirmedHighPrice;
                    if (draw && _bullSegments.Count > 0)
                        _bullSegments[0].Y = _bosLevel;
                }
            }

            if (ShowSweeps && this.Low(0) <= _chochLevel && this.Close(0) >= _chochLevel)
            {
                _chochLevel = this.Low(0);
                if (draw)
                    MarkSweptAndStartNew(_bearSegments, this.Time(0), this.Low(0), dnCss, "CHoCH", isBullishSweep: true);
            }
            else if (ShowSweeps && this.High(0) >= _bosLevel && this.Close(0) <= _bosLevel)
            {
                _bosLevel = this.High(0);
                if (draw)
                    MarkSweptAndStartNew(_bullSegments, this.Time(0), this.High(0), upCss, "CHoCH", isBullishSweep: false);
            }
            else if (this.Close(0) <= _chochLevel)
            {
                // Downside CHoCH → downtrend established → create a Supply Block (Bearish OB)
                // The last swing high before the break is where sellers loaded: that is idbear / btmP
                CreateOrderBlock(_bearishObs, false, btmP, idbear, (this.Count - 1) - idbear);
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
                    if (_bearSegments[0].X1 < _bearSegments[0].X2)
                    {
                        var profile = GetOrBuildSwingProfile(_bearSegments[0].X1, _bearSegments[0].X2);
                        if (profile != null && profile.IsValid)
                        {
                            _bearSegments[0].SegmentPoc = profile.Poc;
                            _bearSegments[0].SegmentVwap = profile.Vwap;
                            _bearSegments[0].SegmentNetDelta = profile.NetDelta;
                            _bearSegments[0].SegmentDeltaRatio = profile.DeltaRatio;
                            _bearSegments[0].HasSegmentProfile = true;
                            _bearSegments[0].BarCount = Math.Max(1, CountBarsBetween(_bearSegments[0].X1, _bearSegments[0].X2));
                        }
                    }
                }
            }
            else if (this.Close(0) >= _bosLevel)
            {
                // Upside CHoCH → uptrend established → create a Demand Block (Bullish OB)
                // The last swing low before the break is where buyers loaded: that is idbull / topP
                CreateOrderBlock(_bullishObs, true, topP, idbull, (this.Count - 1) - idbull);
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
                    if (_bullSegments[0].X1 < _bullSegments[0].X2)
                    {
                        var profile = GetOrBuildSwingProfile(_bullSegments[0].X1, _bullSegments[0].X2);
                        if (profile != null && profile.IsValid)
                        {
                            _bullSegments[0].SegmentPoc = profile.Poc;
                            _bullSegments[0].SegmentVwap = profile.Vwap;
                            _bullSegments[0].SegmentNetDelta = profile.NetDelta;
                            _bullSegments[0].SegmentDeltaRatio = profile.DeltaRatio;
                            _bullSegments[0].HasSegmentProfile = true;
                            _bullSegments[0].BarCount = Math.Max(1, CountBarsBetween(_bullSegments[0].X1, _bullSegments[0].X2));
                        }
                    }
                }
            }
        }

        // --- stage 2: established trend, tracking BOS (continuation) / CHoCH (reversal) ---
        if (_structureStage == 2)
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
            bool bosSignal = UsePsarZigZag
                ? crossUp
                : (crossUp && this.Close(0) > this.Open(0) && this.Close(1) > this.Open(1));

            if (bosSignal)
            {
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
                    // BUG 10 FIX: use _bosLevel as the Y coordinate so the dotted line is
                    // anchored to the actual trigger price, not the raw candle low (which can
                    // differ when the ZigZag confirmed pivot is used as _bosLevel).
                    AddNewSegment(_bearSegments, this.Time(off), this.Time(0), _bosLevel, "BOS", dnCss, DashStyle.Dash);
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
                MarkSweptAndStartNew(_bearSegments, this.Time(0), this.Low(0), dnCss, "BOS", isBullishSweep: true);
        }
        else if (!double.IsNaN(_bosLevel) && this.Close(0) <= _bosLevel)
        {
            // Build preceding swing profile for volume verification & CVD analysis
            DateTime swingStart = TimeAt(_structureLocIdx);
            var profile = GetOrBuildSwingProfile(swingStart, this.Time(0));
            bool volumeConfirmed = !RequireVolumeConfirmation || profile == null || !profile.IsValid || (profile.NetDelta < 0 && this.Close(0) < profile.Vwap);

            if (!volumeConfirmed)
            {
                // BUG 3 FIX: still run the Soft VWAP warning update before returning so
                // a stale warning line is not left on the chart when volume confirmation fails.
                UpdateSoftVwapWarningBearish();
                return;
            }

            int barCount = Math.Max(1, (this.Count - 1) - _structureLocIdx);

            _lastEventType = "bos";
            CreateOrderBlock(_bearishObs, false, btmP, idbear, (this.Count - 1) - idbear, swingStartAbsIdx: _structureLocIdx);

            // CVD divergence check
            string cvdLabel = "";
            if (profile != null && profile.IsValid && _bearSegments.Count > 1)
            {
                StructureSegment? prevSeg = null;
                for (int s = 1; s < _bearSegments.Count; s++)
                {
                    if (_bearSegments[s].Style == DashStyle.Solid && _bearSegments[s].Text == "BOS")
                    {
                        if (!_bearSegments[s].HasSegmentProfile && _bearSegments[s].X1 < _bearSegments[s].X2)
                        {
                            var prevProf = GetOrBuildSwingProfile(_bearSegments[s].X1, _bearSegments[s].X2);
                            if (prevProf != null && prevProf.IsValid)
                            {
                                _bearSegments[s].SegmentPoc = prevProf.Poc;
                                _bearSegments[s].SegmentVwap = prevProf.Vwap;
                                _bearSegments[s].SegmentNetDelta = prevProf.NetDelta;
                                _bearSegments[s].SegmentDeltaRatio = prevProf.DeltaRatio;
                                _bearSegments[s].HasSegmentProfile = true;
                                _bearSegments[s].BarCount = Math.Max(1, CountBarsBetween(_bearSegments[s].X1, _bearSegments[s].X2));
                            }
                        }

                        if (_bearSegments[s].HasSegmentProfile && _bearSegments[s].BarCount > 0)
                        {
                            prevSeg = _bearSegments[s];
                            break;
                        }
                    }
                }

                if (prevSeg != null)
                {
                    double prevNormDelta = prevSeg.SegmentNetDelta / prevSeg.BarCount;
                    double currNormDelta = profile.NetDelta / barCount;
                    // Lower low in price with higher (less negative / positive) normalized delta = Bullish CVD Div
                    if (currNormDelta > prevNormDelta)
                        cvdLabel = "BOS (Bullish CVD Div)";
                }
            }

            int id = FindExtremeOffset(useMax: true, useOb: false);
            _structureLocIdx = (this.Count - 1) - id;
            _bosLevel = double.NaN;
            _chochLevel = this.High(id);

            if (draw)
            {
                if (_bearSegments.Count > 0)
                {
                    _bearSegments[0].X2 = this.Time(0);
                    _bearSegments[0].Style = DashStyle.Solid;
                    _bearSegments[0].CvdDivergenceLabel = cvdLabel;

                    if (profile != null && profile.IsValid)
                    {
                        _bearSegments[0].SegmentPoc = profile.Poc;
                        _bearSegments[0].SegmentVwap = profile.Vwap;
                        _bearSegments[0].SegmentNetDelta = profile.NetDelta;
                        _bearSegments[0].SegmentDeltaRatio = profile.DeltaRatio;
                        _bearSegments[0].HasSegmentProfile = true;
                        _bearSegments[0].BarCount = barCount;
                    }
                }
                if (_bullSegments.Count > 0)
                {
                    _bullSegments[0].X1 = this.Time(id);
                    _bullSegments[0].X2 = this.Time(0);
                    _bullSegments[0].Y = this.High(id);
                }
            }
        }

        // --- CHoCH side (upper level, reversal) ---
        if (ShowSweeps && this.High(0) >= _chochLevel && this.Close(0) <= _chochLevel)
        {
            _chochLevel = this.High(0);
            if (draw)
                MarkSweptAndStartNew(_bullSegments, this.Time(0), this.High(0), upCss, "CHoCH", isBullishSweep: false);
        }
        else if (this.Close(0) >= _chochLevel)
        {
            DateTime swingStart = TimeAt(_structureLocIdx);
            var chochProfile = GetOrBuildSwingProfile(swingStart, this.Time(0));
            bool chochConfirmed = !RequireVolumeConfirmation || chochProfile == null || !chochProfile.IsValid || (chochProfile.NetDelta > 0 && this.Close(0) > chochProfile.Vwap);

            if (!chochConfirmed)
                return;

            _lastEventType = "choch";
            CreateOrderBlock(_bullishObs, true, topP, idbull, (this.Count - 1) - idbull, swingStartAbsIdx: _structureLocIdx);
            int id = FindExtremeOffset(useMax: false, useOb: false);

            if (double.IsNaN(_bosLevel))
            {
                _chochLevel = this.Low(id);
                if (draw)
                {
                    int off = (this.Count - 1) - _tempExtremeIdx;
                    if (off < 0) off = 0;
                    AddNewSegment(_bearSegments, this.Time(off), this.Time(0), _chochLevel, "CHoCH", dnCss, DashStyle.Dash);
                }
            }
            else
            {
                _chochLevel = _bosLevel;
                if (draw && _bearSegments.Count > 0)
                {
                    _bearSegments[0].X2 = this.Time(0);
                    _bearSegments[0].Y = _chochLevel;
                    _bearSegments[0].Text = "CHoCH";
                }
            }

            _bosLevel = double.NaN;
            _mainExtreme = this.High(0);
            _trend = 1;
            _structureLocIdx = this.Count - 1;
            _tempExtremeIdx = _structureLocIdx;

            if (draw)
            {
                // Finalize the broken structure line as a solid confirmed CHoCH
                if (_bullSegments.Count > 0)
                {
                    _bullSegments[0].X2 = this.Time(0);
                    _bullSegments[0].Text = "CHoCH";
                    _bullSegments[0].Style = DashStyle.Solid;
                    if (chochProfile != null && chochProfile.IsValid)
                    {
                        _bullSegments[0].SegmentPoc = chochProfile.Poc;
                        _bullSegments[0].SegmentVwap = chochProfile.Vwap;
                        _bullSegments[0].SegmentNetDelta = chochProfile.NetDelta;
                        _bullSegments[0].SegmentDeltaRatio = chochProfile.DeltaRatio;
                        _bullSegments[0].HasSegmentProfile = true;
                        _bullSegments[0].BarCount = Math.Max(1, CountBarsBetween(_bullSegments[0].X1, _bullSegments[0].X2));
                    }
                }
            }
        }

        // Soft VWAP warning check (bearish trend: warning if price bounces above swing VWAP before CHoCH)
        UpdateSoftVwapWarningBearish();
    }

    private void UpdateSoftVwapWarningBearish()
    {
        if (!ShowVwapWarning) return;
        double swingVwap = _developingProfile != null && _developingProfile.IsValid
            ? _developingProfile.Vwap
            : (_bearSegments.Count > 0 && _bearSegments[0].HasSegmentProfile ? _bearSegments[0].SegmentVwap : double.NaN);

        if (!double.IsNaN(swingVwap) && this.Close(0) > swingVwap && this.Close(0) < _chochLevel)
        {
            if (double.IsNaN(_softVwapWarningLevel) || _softVwapWarningTime == DateTime.MinValue)
                _softVwapWarningTime = this.Time(0);
            _softVwapWarningLevel = swingVwap;
        }
        else if (this.Close(0) <= swingVwap || this.Close(0) >= _chochLevel)
        {
            _softVwapWarningLevel = double.NaN;
            _softVwapWarningTime = DateTime.MinValue;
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
            bool bosSignal = UsePsarZigZag
                ? crossDn
                : (crossDn && this.Close(0) < this.Open(0) && this.Close(1) < this.Open(1));

            if (bosSignal)
            {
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
                    // BUG 10 FIX: use _bosLevel as the Y coordinate so the dotted line is
                    // anchored to the actual trigger price, not the raw candle high (which can
                    // differ when the ZigZag confirmed pivot is used as _bosLevel).
                    AddNewSegment(_bullSegments, this.Time(off), this.Time(0), _bosLevel, "BOS", upCss, DashStyle.Dash);
                }
            }
        }

        // Adjusted Points: prefer ZigZag-confirmed pivot low as the CHoCH anchor when
        // UsePsarZigZag is active; fall back to the traditional SwingLength-period pivot.
        if (UsePsarZigZag)
        {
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
                MarkSweptAndStartNew(_bullSegments, this.Time(0), this.High(0), upCss, "BOS", isBullishSweep: false);
        }
        else if (!double.IsNaN(_bosLevel) && this.Close(0) >= _bosLevel)
        {
            DateTime swingStart = TimeAt(_structureLocIdx);
            var profile = GetOrBuildSwingProfile(swingStart, this.Time(0));
            bool volumeConfirmed = !RequireVolumeConfirmation || profile == null || !profile.IsValid || (profile.NetDelta > 0 && this.Close(0) > profile.Vwap);

            if (!volumeConfirmed)
            {
                // BUG 3 FIX: still run the Soft VWAP warning update before returning.
                UpdateSoftVwapWarningBullish();
                return;
            }

            int barCount = Math.Max(1, (this.Count - 1) - _structureLocIdx);

            _lastEventType = "bos";
            CreateOrderBlock(_bullishObs, true, topP, idbull, (this.Count - 1) - idbull, swingStartAbsIdx: _structureLocIdx);

            // CVD divergence check
            string cvdLabel = "";
            if (profile != null && profile.IsValid && _bullSegments.Count > 1)
            {
                StructureSegment? prevSeg = null;
                for (int s = 1; s < _bullSegments.Count; s++)
                {
                    if (_bullSegments[s].Style == DashStyle.Solid && _bullSegments[s].Text == "BOS")
                    {
                        if (!_bullSegments[s].HasSegmentProfile && _bullSegments[s].X1 < _bullSegments[s].X2)
                        {
                            var prevProf = GetOrBuildSwingProfile(_bullSegments[s].X1, _bullSegments[s].X2);
                            if (prevProf != null && prevProf.IsValid)
                            {
                                _bullSegments[s].SegmentPoc = prevProf.Poc;
                                _bullSegments[s].SegmentVwap = prevProf.Vwap;
                                _bullSegments[s].SegmentNetDelta = prevProf.NetDelta;
                                _bullSegments[s].SegmentDeltaRatio = prevProf.DeltaRatio;
                                _bullSegments[s].HasSegmentProfile = true;
                                _bullSegments[s].BarCount = Math.Max(1, CountBarsBetween(_bullSegments[s].X1, _bullSegments[s].X2));
                            }
                        }

                        if (_bullSegments[s].HasSegmentProfile && _bullSegments[s].BarCount > 0)
                        {
                            prevSeg = _bullSegments[s];
                            break;
                        }
                    }
                }

                if (prevSeg != null)
                {
                    double prevNormDelta = prevSeg.SegmentNetDelta / prevSeg.BarCount;
                    double currNormDelta = profile.NetDelta / barCount;
                    // Higher high in price with lower (or negative) normalized delta = Bearish CVD Div
                    if (currNormDelta < prevNormDelta)
                        cvdLabel = "BOS (Bearish CVD Div)";
                }
            }

            int id = FindExtremeOffset(useMax: false, useOb: false);
            _structureLocIdx = (this.Count - 1) - id;
            _bosLevel = double.NaN;
            _chochLevel = this.Low(id);

            if (draw)
            {
                if (_bullSegments.Count > 0)
                {
                    _bullSegments[0].X2 = this.Time(0);
                    _bullSegments[0].Style = DashStyle.Solid;
                    _bullSegments[0].CvdDivergenceLabel = cvdLabel;

                    if (profile != null && profile.IsValid)
                    {
                        _bullSegments[0].SegmentPoc = profile.Poc;
                        _bullSegments[0].SegmentVwap = profile.Vwap;
                        _bullSegments[0].SegmentNetDelta = profile.NetDelta;
                        _bullSegments[0].SegmentDeltaRatio = profile.DeltaRatio;
                        _bullSegments[0].HasSegmentProfile = true;
                        _bullSegments[0].BarCount = barCount;
                    }
                }
                if (_bearSegments.Count > 0)
                {
                    _bearSegments[0].X1 = this.Time(id);
                    _bearSegments[0].X2 = this.Time(0);
                    _bearSegments[0].Y = this.Low(id);
                }
            }
        }

        // --- CHoCH side (lower level, reversal) ---
        if (ShowSweeps && this.Low(0) <= _chochLevel && this.Close(0) >= _chochLevel)
        {
            _chochLevel = this.Low(0);
            if (draw)
                MarkSweptAndStartNew(_bearSegments, this.Time(0), this.Low(0), dnCss, "CHoCH", isBullishSweep: true);
        }
        else if (this.Close(0) <= _chochLevel)
        {
            DateTime swingStart = TimeAt(_structureLocIdx);
            var chochProfile = GetOrBuildSwingProfile(swingStart, this.Time(0));
            bool chochConfirmed = !RequireVolumeConfirmation || chochProfile == null || !chochProfile.IsValid || (chochProfile.NetDelta < 0 && this.Close(0) < chochProfile.Vwap);

            if (!chochConfirmed)
                return;

            _lastEventType = "choch";
            CreateOrderBlock(_bearishObs, false, btmP, idbear, (this.Count - 1) - idbear, swingStartAbsIdx: _structureLocIdx);
            int id = FindExtremeOffset(useMax: true, useOb: false);

            if (double.IsNaN(_bosLevel))
            {
                _chochLevel = this.High(id);
                if (draw)
                {
                    int off = (this.Count - 1) - _tempExtremeIdx;
                    if (off < 0) off = 0;
                    AddNewSegment(_bullSegments, this.Time(off), this.Time(0), _chochLevel, "CHoCH", upCss, DashStyle.Dash);
                }
            }
            else
            {
                _chochLevel = _bosLevel;
                if (draw && _bullSegments.Count > 0)
                {
                    _bullSegments[0].X2 = this.Time(0);
                    _bullSegments[0].Y = _chochLevel;
                    _bullSegments[0].Text = "CHoCH";
                }
            }

            _bosLevel = double.NaN;
            _mainExtreme = this.Low(0);
            _trend = -1;
            _structureLocIdx = this.Count - 1;
            _tempExtremeIdx = _structureLocIdx;

            if (draw)
            {
                // Finalize the broken structure line as a solid confirmed CHoCH
                if (_bearSegments.Count > 0)
                {
                    _bearSegments[0].X2 = this.Time(0);
                    _bearSegments[0].Text = "CHoCH";
                    _bearSegments[0].Style = DashStyle.Solid;
                    if (chochProfile != null && chochProfile.IsValid)
                    {
                        _bearSegments[0].SegmentPoc = chochProfile.Poc;
                        _bearSegments[0].SegmentVwap = chochProfile.Vwap;
                        _bearSegments[0].SegmentNetDelta = chochProfile.NetDelta;
                        _bearSegments[0].SegmentDeltaRatio = chochProfile.DeltaRatio;
                        _bearSegments[0].HasSegmentProfile = true;
                        _bearSegments[0].BarCount = Math.Max(1, CountBarsBetween(_bearSegments[0].X1, _bearSegments[0].X2));
                    }
                }
            }
        }

        // Soft VWAP warning check (bullish trend: warning if price pulls below swing VWAP before CHoCH)
        UpdateSoftVwapWarningBullish();
    }

    private void UpdateSoftVwapWarningBullish()
    {
        if (!ShowVwapWarning) return;
        double swingVwap = _developingProfile != null && _developingProfile.IsValid
            ? _developingProfile.Vwap
            : (_bullSegments.Count > 0 && _bullSegments[0].HasSegmentProfile ? _bullSegments[0].SegmentVwap : double.NaN);

        if (!double.IsNaN(swingVwap) && this.Close(0) < swingVwap && this.Close(0) > _chochLevel)
        {
            if (double.IsNaN(_softVwapWarningLevel) || _softVwapWarningTime == DateTime.MinValue)
                _softVwapWarningTime = this.Time(0);
            _softVwapWarningLevel = swingVwap;
        }
        else if (this.Close(0) >= swingVwap || this.Close(0) <= _chochLevel)
        {
            _softVwapWarningLevel = double.NaN;
            _softVwapWarningTime = DateTime.MinValue;
        }
    }

    #endregion
}
