namespace SmartMoneyConcepts;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using TradingPlatform.BusinessLayer;

public partial class SmartMoneyConceptsIndicator
{
    #region Drawing utilities

    private static bool IsValidCoordinate(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    private static bool IsValidPoint(float x, float y) => IsValidCoordinate(x) && IsValidCoordinate(y);
    private static bool IsValidLine(float x1, float y1, float x2, float y2) => IsValidPoint(x1, y1) && IsValidPoint(x2, y2);

    private static Color Opaque(Color c) => Color.FromArgb(255, c.R, c.G, c.B);
    private static Color WithAlpha(Color c, int alpha) => Color.FromArgb(Math.Clamp(alpha, 0, 255), c.R, c.G, c.B);

    private static DateTime ClampTime(DateTime v, DateTime lo, DateTime hi)
    {
        if (v < lo) return lo;
        if (v > hi) return hi;
        return v;
    }

    private static string FormatVolume(double v)
    {
        double av = Math.Abs(v);
        if (av >= 1_000_000_000) return (v / 1_000_000_000).ToString("0.###", CultureInfo.InvariantCulture) + "B";
        if (av >= 1_000_000) return (v / 1_000_000).ToString("0.###", CultureInfo.InvariantCulture) + "M";
        if (av >= 1_000) return (v / 1_000).ToString("0.###", CultureInfo.InvariantCulture) + "K";
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private new string FormatPrice(double p)
    {
        if (double.IsNaN(p)) return "";
        return this.Symbol != null ? this.Symbol.FormatPrice(p) : p.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static void FillZone(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY,
        DateTime x1, DateTime x2, double priceA, double priceB, Color color)
    {
        if (color.A == 0 || double.IsNaN(priceA) || double.IsNaN(priceB)) return;
        float px1 = toX(x1), px2 = toX(x2);
        float py1 = toY(priceA), py2 = toY(priceB);
        if (!IsValidCoordinate(px1) || !IsValidCoordinate(px2) || !IsValidCoordinate(py1) || !IsValidCoordinate(py2)) return;

        float left = Math.Min(px1, px2);
        float width = Math.Max(1f, Math.Abs(px2 - px1));
        float top = Math.Min(py1, py2);
        float height = Math.Max(1f, Math.Abs(py2 - py1));

        using var brush = new SolidBrush(color);
        gr.FillRectangle(brush, left, top, width, height);
    }

    private static void OutlineZone(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY,
        DateTime x1, DateTime x2, double priceA, double priceB, Color color, float penWidth, DashStyle style = DashStyle.Solid)
    {
        if (double.IsNaN(priceA) || double.IsNaN(priceB)) return;
        float px1 = toX(x1), px2 = toX(x2);
        float py1 = toY(priceA), py2 = toY(priceB);
        if (!IsValidCoordinate(px1) || !IsValidCoordinate(px2) || !IsValidCoordinate(py1) || !IsValidCoordinate(py2)) return;

        float left = Math.Min(px1, px2);
        float width = Math.Max(1f, Math.Abs(px2 - px1));
        float top = Math.Min(py1, py2);
        float height = Math.Max(1f, Math.Abs(py2 - py1));

        using var pen = new Pen(color, penWidth) { DashStyle = style };
        gr.DrawRectangle(pen, left, top, width, height);
    }

    #endregion

    #region Zone / segment rendering

    private void DrawOrderBlocks(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY,
        List<OrderBlockZone> list, Color baseColor, DateTime rightEdge)
    {
        int shown = Math.Min(Math.Max(OrderBlocksCount, 0), list.Count);
        if (shown == 0) return;

        double totalVolume = 0;
        for (int i = 0; i < shown; i++) totalVolume += list[i].Volume;

        using var midPen = new Pen(Opaque(baseColor), 1) { DashStyle = DashStyle.Dash };
        using var pocPen = new Pen(Opaque(baseColor), 1.5f) { DashStyle = DashStyle.Solid };
        using var lvnPen = new Pen(WithAlpha(baseColor, 160), 1f) { DashStyle = DashStyle.Dot };
        using var fortressPen = new Pen(Opaque(baseColor), 2.5f) { DashStyle = DashStyle.Solid };

        using var metricFont = new Font("Segoe UI", 7.5f);
        using var tagFont = new Font("Segoe UI", 7f, FontStyle.Bold);
        using var metricFmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };

        for (int i = 0; i < shown; i++)
        {
            var ob = list[i];
            RefineOrderBlockWithDelta(ob);
            DateTime segmentEnd = ob.IsBreaker ? ob.BreakerTime : rightEdge;
            float boxX1 = toX(ob.OriginTime);
            float boxX2 = toX(segmentEnd);
            if (!IsValidCoordinate(boxX1) || !IsValidCoordinate(boxX2)) continue;
            float labelX = boxX2 + 4;

            // Layer 1: Base Value Area fill (graded by Delta Ratio if enabled)
            int alpha = ObGradeOpacityByDelta
                ? (int)Math.Clamp(25 + Math.Abs(ob.SwingDeltaRatio) * 200, 20, 240)
                : baseColor.A;
            Color gradedColor = WithAlpha(baseColor, alpha);

            FillZone(gr, toX, toY, ob.OriginTime, segmentEnd, ob.Top, ob.Bottom, gradedColor);

            // Layer 2: Solid POC line
            if (ShowObPocLine && !double.IsNaN(ob.SwingPoc) && ob.SwingPoc >= ob.Bottom && ob.SwingPoc <= ob.Top)
            {
                float yPoc = toY(ob.SwingPoc);
                if (IsValidCoordinate(yPoc))
                    gr.DrawLine(pocPen, boxX1, yPoc, boxX2, yPoc);
            }

            // Layer 3: Dashed Swing VWAP midline
            if (ShowObMidLine && !double.IsNaN(ob.Avg))
            {
                float yMid = toY(ob.Avg);
                if (IsValidCoordinate(yMid))
                    gr.DrawLine(midPen, boxX1, yMid, boxX2, yMid);
            }

            // Layer 4: Dotted LVN line
            if (ShowObLvnLine && !double.IsNaN(ob.SwingLvn) && ob.SwingLvn >= ob.Bottom && ob.SwingLvn <= ob.Top)
            {
                float yLvn = toY(ob.SwingLvn);
                if (IsValidCoordinate(yLvn))
                    gr.DrawLine(lvnPen, boxX1, yLvn, boxX2, yLvn);
            }

            // Layer 5: Fortress sniper entry level
            if (ob.IsFortressOb && !double.IsNaN(ob.FortressLevel))
            {
                float yFort = toY(ob.FortressLevel);
                if (IsValidCoordinate(yFort))
                    gr.DrawLine(fortressPen, boxX1, yFort, boxX2, yFort);
            }

            // Wyckoff Spring / Downthrust & Upthrust trap double border & label
            if (ShowSpringUpthrust && (ob.IsSpringActive || ob.HasSpringTrap))
            {
                OutlineZone(gr, toX, toY, ob.OriginTime, segmentEnd, ob.Top, ob.Bottom, Opaque(baseColor), 1f);
                float py1 = toY(ob.Top), py2 = toY(ob.Bottom);
                if (IsValidCoordinate(py1) && IsValidCoordinate(py2))
                {
                    float l = Math.Min(boxX1, boxX2) + 2;
                    float w = Math.Max(1f, Math.Abs(boxX2 - boxX1) - 4);
                    float t = Math.Min(py1, py2) + 2;
                    float h = Math.Max(1f, Math.Abs(py2 - py1) - 4);
                    using var springPen = new Pen(ob.IsBullish ? Color.LimeGreen : Color.OrangeRed, 1.5f);
                    gr.DrawRectangle(springPen, l, t, w, h);

                    string springTag = ob.IsBullish ? "🟢 Downthrust (Delta Div)" : "🔴 Upthrust (Delta Div)";
                    using var springBrush = new SolidBrush(ob.IsBullish ? Color.LimeGreen : Color.OrangeRed);

                    float trigX = l + 4;
                    float trigY = ob.IsBullish ? Math.Max(py1, py2) + 2 : Math.Min(py1, py2) - 12;

                    if (ob.SpringTriggerTime != DateTime.MinValue)
                    {
                        float calculatedTrigX = toX(ob.SpringTriggerTime);
                        if (IsValidCoordinate(calculatedTrigX))
                            trigX = calculatedTrigX - 10;

                        if (!double.IsNaN(ob.SpringTriggerPrice))
                        {
                            float calculatedTrigY = toY(ob.SpringTriggerPrice);
                            if (IsValidCoordinate(calculatedTrigY))
                                trigY = ob.IsBullish ? calculatedTrigY + 3 : calculatedTrigY - 14;
                        }
                    }

                    if (IsValidPoint(trigX, trigY))
                        gr.DrawString(springTag, tagFont, springBrush, trigX, trigY);
                }
            }

            // Breaker block transition
            if (ob.IsBreaker && ShowBreakerBlocks)
            {
                Color breakerFill = WithAlpha(baseColor, Math.Min(255, baseColor.A + 30));
                FillZone(gr, toX, toY, ob.BreakerTime, rightEdge, ob.Top, ob.Bottom, breakerFill);
                OutlineZone(gr, toX, toY, ob.BreakerTime, rightEdge, ob.Top, ob.Bottom, Opaque(baseColor), 2f);
            }

            // Shading activity
            if (ShowObActivity && ob.HasActivityEdges && !ob.IsBreaker)
            {
                DateTime primaryEnd = ClampTime(ob.PrimaryEdgeTime, ob.OriginTime, segmentEnd);
                DateTime secondaryEnd = ClampTime(ob.SecondaryEdgeTime, ob.OriginTime, segmentEnd);
                FillZone(gr, toX, toY, ob.OriginTime, primaryEnd, ob.Top, ob.Avg, ObActivityBullColor);
                FillZone(gr, toX, toY, ob.OriginTime, secondaryEnd, ob.Avg, ob.Bottom, ObActivityBearColor);
            }

            // Badges: Absorption Wall / Breaker Risk / Approach Combat (§10.6, §10.12)
            float pyTop = toY(ob.Top), pyBtm = toY(ob.Bottom);
            if (IsValidCoordinate(pyTop) && IsValidCoordinate(pyBtm))
            {
                float boxTopY = Math.Min(pyTop, pyBtm);
                float boxHeight = Math.Abs(pyBtm - pyTop);
                float boxBotY = Math.Max(pyTop, pyBtm);
                float boxLeft = Math.Min(boxX1, boxX2);
                float boxWidth = Math.Max(1f, Math.Abs(boxX2 - boxX1));
                float badgeX = boxLeft + 6;

                if (ShowApproachBadges)
                {
                    if (ob.IsAbsorptionWallActive && !ob.IsBreaker)
                    {
                        OutlineZone(gr, toX, toY, ob.OriginTime, segmentEnd, ob.Top, ob.Bottom, Color.FromArgb(240, 0, 230, 118), 2f);
                        using var absBrush = new SolidBrush(Color.FromArgb(240, 0, 230, 118));
                        gr.DrawString("🛡️ Absorption Wall", tagFont, absBrush, badgeX, boxTopY - 13);
                    }
                    else if (ob.IsBreakerRiskActive && !ob.IsBreaker)
                    {
                        using var brkPen = new Pen(Color.FromArgb(220, 255, 171, 0), 1.5f) { DashStyle = DashStyle.Dash };
                        gr.DrawRectangle(brkPen, boxLeft, boxTopY, boxWidth, boxHeight);
                        using var brkBrush = new SolidBrush(Color.FromArgb(220, 255, 171, 0));
                        gr.DrawString("⚠️ Breaker Risk", tagFont, brkBrush, badgeX, boxTopY - 13);
                    }

                    if (ob.IsApproachExhaustion && !ob.IsBreaker)
                    {
                        // Teal dashed outline: calm, fading momentum → OB expected to hold
                        using var exhPen = new Pen(Color.FromArgb(200, 0, 200, 200), 1.5f) { DashStyle = DashStyle.Dash };
                        gr.DrawRectangle(exhPen, boxLeft, boxTopY, boxWidth, boxHeight);
                        using var exhBrush = new SolidBrush(Color.FromArgb(200, 0, 200, 200));
                        gr.DrawString("📉 Exhaustion", tagFont, exhBrush, badgeX, boxBotY + 2);
                    }
                    else if (ob.IsApproachAttack && !ob.IsBreaker)
                    {
                        // Crimson solid outline: aggressive acceleration into zone → OB under pressure
                        using var atkPen = new Pen(Color.FromArgb(230, 220, 38, 38), 2f);
                        gr.DrawRectangle(atkPen, boxLeft, boxTopY, boxWidth, boxHeight);
                        using var atkBrush = new SolidBrush(Color.FromArgb(230, 220, 38, 38));
                        gr.DrawString("⚡ Attack", tagFont, atkBrush, badgeX, boxBotY + 2);
                    }
                }

                // Metrics Label
                if (ShowObMetrics)
                {
                    double boxHeightPx = Math.Abs(pyBtm - pyTop);
                    float y = toY(ob.Avg);
                    if (IsValidCoordinate(y) && IsValidCoordinate(labelX))
                    {
                        using var brush = new SolidBrush(Opaque(baseColor));

                        string sessionPrefix = string.IsNullOrEmpty(ob.SessionOrigin) ? "" : $"[{ob.SessionOrigin}] ";

                        if (ObMetricsMode == SmcObMetricsMode.Legacy || !ob.HasSwingProfile)
                        {
                            double pct = totalVolume > 0 ? Math.Floor(ob.Volume / totalVolume * 100) : 0;
                            string text = $"{sessionPrefix}{FormatVolume(ob.Volume)} ({pct:0}%)";
                            gr.DrawString(text, metricFont, brush, labelX, y, metricFmt);
                        }
                        else if (boxHeightPx >= 12 && boxHeightPx < 26 || ObMetricsMode == SmcObMetricsMode.Compact)
                        {
                            string compact = $"{sessionPrefix}Δ{ob.SwingDeltaRatio:+0%;-0%;0%}  POC {FormatPrice(ob.SwingPoc)}";
                            gr.DrawString(compact, metricFont, brush, labelX, y, metricFmt);
                        }
                        else if (boxHeightPx >= 26 && ObMetricsMode == SmcObMetricsMode.Full)
                        {
                            string line1 = $"{sessionPrefix}POC {FormatPrice(ob.SwingPoc)}  VWAP {FormatPrice(ob.SwingVwap)}";
                            string line2 = $"Δ {FormatVolume(ob.SwingNetDelta)} ({ob.SwingDeltaRatio:+0%;-0%;0%})";
                            gr.DrawString(line1, metricFont, brush, labelX, y - 7, metricFmt);
                            gr.DrawString(line2, metricFont, brush, labelX, y + 7, metricFmt);
                        }
                        else
                        {
                            string compact = $"{sessionPrefix}Δ{ob.SwingDeltaRatio:+0%;-0%;0%}  POC {FormatPrice(ob.SwingPoc)}";
                            gr.DrawString(compact, metricFont, brush, labelX, y, metricFmt);
                        }
                    }
                }
            }
        }
    }

    private void DrawFvgZones(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY,
        List<FairValueGapZone> list, Color baseColor, DateTime rightEdge, DateTime extendedEdge, Rectangle clipRect)
    {
        int shown = Math.Min(Math.Max(FvgCount, 0), list.Count);
        if (shown == 0) return;

        using var midPen = new Pen(Opaque(baseColor), 1) { DashStyle = DashStyle.Dash };
        using var targetPen = new Pen(WithAlpha(baseColor, 180), 1f) { DashStyle = DashStyle.Dot };
        using var tagFont = new Font("Segoe UI", 7f, FontStyle.Bold);

        for (int i = 0; i < shown; i++)
        {
            var fvg = list[i];
            DateTime naturalEnd = fvg.IsBreaker ? fvg.BreakerTime : (ExtendFvg ? extendedEdge : rightEdge);

            if (FvgDisplayMode == SmcFvgDisplayMode.FairValueGap)
            {
                FillZone(gr, toX, toY, fvg.OriginTime, naturalEnd, fvg.Top, fvg.Bottom, baseColor);
                OutlineZone(gr, toX, toY, fvg.OriginTime, naturalEnd, fvg.Top, fvg.Bottom, WithAlpha(baseColor, Math.Min(255, baseColor.A + 80)), 1f);

                if (ShowFvgMidLine)
                {
                    float x1 = toX(fvg.OriginTime), x2 = toX(naturalEnd);
                    double midVal = (fvg.Top + fvg.Bottom) / 2.0;
                    float y = toY(midVal);
                    if (IsValidLine(x1, y, x2, y))
                    {
                        gr.DrawLine(midPen, x1, y, x2, y);

                        if (!double.IsNaN(fvg.SwingVwap))
                        {
                            string bias = fvg.IsPremium ? "Prem" : "Disc";
                            using var tagBrush = new SolidBrush(WithAlpha(baseColor, 200));
                            gr.DrawString(bias, tagFont, tagBrush, x1 + 4, y - 10);
                        }
                    }
                }

                // LVN-to-HVN bridging projected target arrow
                if (fvg.IsVacuumFvg && !double.IsNaN(fvg.TargetHvnPrice) && !fvg.IsBreaker)
                {
                    float x1 = toX(fvg.OriginTime);
                    float x2 = toX(naturalEnd);
                    float yTarget = toY(fvg.TargetHvnPrice);
                    float lineEnd = Math.Min(x2 + 30, (float)clipRect.Right - 90);

                    if (IsValidLine(x1, yTarget, lineEnd, yTarget) && lineEnd > x1)
                    {
                        gr.DrawLine(targetPen, x1, yTarget, lineEnd, yTarget);
                        using var hvnBrush = new SolidBrush(WithAlpha(baseColor, 220));
                        gr.DrawString($"HVN Target: {FormatPrice(fvg.TargetHvnPrice)}", tagFont, hvnBrush, lineEnd + 4, yTarget - 6);
                    }
                }
            }
            else if (FvgDisplayMode == SmcFvgDisplayMode.Breakers && fvg.IsBreaker)
            {
                Color breakerFill = WithAlpha(baseColor, Math.Min(255, baseColor.A + 30));
                FillZone(gr, toX, toY, fvg.BreakerTime, rightEdge, fvg.Top, fvg.Bottom, breakerFill);
                OutlineZone(gr, toX, toY, fvg.BreakerTime, rightEdge, fvg.Top, fvg.Bottom, Opaque(baseColor), 1.5f);
            }
        }
    }

    private void DrawStructureSegments(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY,
        List<StructureSegment> segments, bool labelAbove)
    {
        using var font = new Font("Segoe UI", 8f, FontStyle.Bold);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center };

        foreach (var seg in segments)
        {
            float x1 = toX(seg.X1), x2 = toX(seg.X2), y = toY(seg.Y);
            if (!IsValidLine(x1, y, x2, y))
                continue;

            using (var pen = new Pen(seg.LineColor, 1) { DashStyle = seg.Style })
                gr.DrawLine(pen, x1, y, x2, y);

            if (seg.IsAbsorptionSweep)
            {
                // Filled, vibrant bubble for absorbed liquidity sweeps at the sweep event (x2, y)
                using var bubbleBrush = new SolidBrush(seg.LineColor);
                const float r = 4.5f;
                gr.FillEllipse(bubbleBrush, x2 - r, y - r, r * 2, r * 2);
            }
            else if (seg.ShowBubble)
            {
                // Standard translucent bubble (for sweeps draw at x2, for structure breaks draw at x1)
                float bx = seg.Text == "x" ? x2 : x1;
                if (IsValidCoordinate(bx))
                {
                    using var bubbleBrush = new SolidBrush(WithAlpha(seg.LineColor, 60));
                    const float r = 3f;
                    gr.FillEllipse(bubbleBrush, bx - r, y - r, r * 2, r * 2);
                }
            }

            string displayText = seg.Text;
            Color textColor = seg.LineColor;

            if (!string.IsNullOrEmpty(seg.CvdDivergenceLabel))
            {
                displayText = seg.CvdDivergenceLabel;
                if (displayText.Contains("Bearish"))
                    textColor = Color.FromArgb(255, 255, 68, 68);
                else if (displayText.Contains("Bullish"))
                    textColor = Color.FromArgb(255, 0, 230, 118);
            }
            else if (ShowSwingDeltaLabel && seg.HasSegmentProfile && seg.Text != "x")
            {
                displayText = $"{seg.Text}  Δ{seg.SegmentDeltaRatio:+0%;-0%;0%}";
            }

            if (!string.IsNullOrEmpty(displayText))
            {
                float midX = (x1 + x2) / 2f;
                float ty = labelAbove ? y - 14 : y + 4;
                if (IsValidPoint(midX, ty))
                {
                    using var brush = new SolidBrush(textColor);
                    gr.DrawString(displayText, font, brush, midX, ty, fmt);
                }
            }
        }
    }

    private void DrawSoftVwapWarning(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY, DateTime rightEdge)
    {
        if (!ShowVwapWarning || double.IsNaN(_softVwapWarningLevel) || _softVwapWarningTime == DateTime.MinValue)
            return;

        float x1 = toX(_softVwapWarningTime);
        float x2 = toX(rightEdge);
        float y = toY(_softVwapWarningLevel);

        if (!IsValidLine(x1, y, x2, y))
            return;

        using var vwapPen = new Pen(Color.FromArgb(220, 255, 215, 0), 1f) { DashStyle = DashStyle.Dash };
        gr.DrawLine(vwapPen, x1, y, x2, y);

        using var warningFont = new Font("Segoe UI", 7.5f, FontStyle.Bold);
        using var warningBrush = new SolidBrush(Color.FromArgb(255, 255, 215, 0));
        gr.DrawString("⚠ Soft VWAP", warningFont, warningBrush, x2 + 4, y - 6);
    }

    private void DrawPsarPivots(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY, Rectangle clipRect)
    {
        if (!ZzDrawPivots || !UsePsarZigZag || _zzConfirmedPivots.Count == 0)
            return;

        const float r = 3.5f;
        using var highBrush = new SolidBrush(Color.FromArgb(220, 255, 68, 68));
        using var lowBrush  = new SolidBrush(Color.FromArgb(220, 0, 230, 118));

        for (int i = 0; i < _zzConfirmedPivots.Count; i++)
        {
            var p = _zzConfirmedPivots[i];
            float px = toX(p.Time);
            float py = toY(p.Price);

            if (!IsValidPoint(px, py))
                continue;

            if (px < clipRect.Left - 10 || px > clipRect.Right + 10)
                continue;

            gr.FillEllipse(p.IsHigh ? highBrush : lowBrush, px - r, py - r, r * 2, r * 2);
        }
    }

    #endregion

    #region Paint entry point

    public override void OnPaintChart(PaintChartEventArgs args)
    {
        if (this.CurrentChart == null || this.Count == 0)
            return;

        try
        {
            Graphics gr = args.Graphics;
            var converter = this.CurrentChart.Windows[args.WindowIndex].CoordinatesConverter;
            Func<DateTime, float> toX = t => (float)converter.GetChartX(t);
            Func<double, float> toY = p => (float)converter.GetChartY(p);

            gr.SetClip(args.Rectangle);
            gr.SmoothingMode = SmoothingMode.AntiAlias;

            DateTime rightEdge = this.Time(0) + GetBarDuration();
            DateTime viewEdge = converter.GetTime(args.Rectangle.Right);
            DateTime extendedEdge = viewEdge > rightEdge ? viewEdge : rightEdge;

            if (ShowOrderBlocks)
            {
                DrawOrderBlocks(gr, toX, toY, _bullishObs, BullishObColor, rightEdge);
                DrawOrderBlocks(gr, toX, toY, _bearishObs, BearishObColor, rightEdge);
            }

            if (ShowFvg)
            {
                DrawFvgZones(gr, toX, toY, _bullishFvgs, BullishFvgColor, rightEdge, extendedEdge, args.Rectangle);
                DrawFvgZones(gr, toX, toY, _bearishFvgs, BearishFvgColor, rightEdge, extendedEdge, args.Rectangle);
            }

            if (ShowSwingStructure)
            {
                DrawStructureSegments(gr, toX, toY, _bullSegments, labelAbove: true);
                DrawStructureSegments(gr, toX, toY, _bearSegments, labelAbove: false);
            }

            if (ShowVwapWarning)
            {
                DrawSoftVwapWarning(gr, toX, toY, rightEdge);
            }

            if (ZzDrawPivots && UsePsarZigZag)
            {
                DrawPsarPivots(gr, toX, toY, args.Rectangle);
            }
        }
        catch (Exception ex)
        {
            // A paint-time exception must never take the whole chart down; log for debugging.
            System.Diagnostics.Debug.WriteLine($"[SMC Paint Error] {ex}");
        }
    }

    #endregion
}

