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

    private static void FillZone(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY,
        DateTime x1, DateTime x2, double priceA, double priceB, Color color)
    {
        if (color.A == 0) return;
        float px1 = toX(x1), px2 = toX(x2);
        float py1 = toY(priceA), py2 = toY(priceB);

        float left = Math.Min(px1, px2);
        float width = Math.Max(1f, Math.Abs(px2 - px1));
        float top = Math.Min(py1, py2);
        float height = Math.Max(1f, Math.Abs(py2 - py1));

        using var brush = new SolidBrush(color);
        gr.FillRectangle(brush, left, top, width, height);
    }

    private static void OutlineZone(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY,
        DateTime x1, DateTime x2, double priceA, double priceB, Color color, float penWidth)
    {
        float px1 = toX(x1), px2 = toX(x2);
        float py1 = toY(priceA), py2 = toY(priceB);

        float left = Math.Min(px1, px2);
        float width = Math.Max(1f, Math.Abs(px2 - px1));
        float top = Math.Min(py1, py2);
        float height = Math.Max(1f, Math.Abs(py2 - py1));

        using var pen = new Pen(color, penWidth);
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
        using var metricFont = new Font("Segoe UI", 8f);
        using var metricFmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };

        for (int i = 0; i < shown; i++)
        {
            var ob = list[i];
            RefineOrderBlockWithDelta(ob);
            DateTime segmentEnd = ob.IsBreaker ? ob.BreakerTime : rightEdge;

            FillZone(gr, toX, toY, ob.OriginTime, segmentEnd, ob.Top, ob.Bottom, baseColor);

            if (ob.IsBreaker && ShowBreakerBlocks)
            {
                Color breakerFill = WithAlpha(baseColor, Math.Min(255, baseColor.A + 30));
                FillZone(gr, toX, toY, ob.BreakerTime, rightEdge, ob.Top, ob.Bottom, breakerFill);
                OutlineZone(gr, toX, toY, ob.BreakerTime, rightEdge, ob.Top, ob.Bottom, Opaque(baseColor), 2f);
            }

            if (ShowObActivity && ob.HasActivityEdges && !ob.IsBreaker)
            {
                DateTime primaryEnd = ClampTime(ob.PrimaryEdgeTime, ob.OriginTime, segmentEnd);
                DateTime secondaryEnd = ClampTime(ob.SecondaryEdgeTime, ob.OriginTime, segmentEnd);
                FillZone(gr, toX, toY, ob.OriginTime, primaryEnd, ob.Top, ob.Avg, ObActivityBullColor);
                FillZone(gr, toX, toY, ob.OriginTime, secondaryEnd, ob.Avg, ob.Bottom, ObActivityBearColor);
            }

            if (ShowObMidLine)
            {
                float x1 = toX(ob.OriginTime), x2 = toX(segmentEnd), y = toY(ob.Avg);
                gr.DrawLine(midPen, x1, y, x2, y);
            }

            if (ShowObMetrics)
            {
                double pct = totalVolume > 0 ? Math.Floor(ob.Volume / totalVolume * 100) : 0;
                string text = $"{FormatVolume(ob.Volume)} ({pct:0}%)";
                float x = toX(this.Time(0));
                float y = toY(ob.Avg);
                using var brush = new SolidBrush(Opaque(baseColor));
                gr.DrawString(text, metricFont, brush, x + 4, y, metricFmt);
            }
        }
    }

    private void DrawFvgZones(Graphics gr, Func<DateTime, float> toX, Func<double, float> toY,
        List<FairValueGapZone> list, Color baseColor, DateTime rightEdge, DateTime extendedEdge)
    {
        int shown = Math.Min(Math.Max(FvgCount, 0), list.Count);
        if (shown == 0) return;

        using var midPen = new Pen(Opaque(baseColor), 1) { DashStyle = DashStyle.Dash };

        for (int i = 0; i < shown; i++)
        {
            var fvg = list[i];
            DateTime naturalEnd = fvg.IsBreaker ? fvg.BreakerTime : (ExtendFvg ? extendedEdge : rightEdge);

            FillZone(gr, toX, toY, fvg.OriginTime, naturalEnd, fvg.Top, fvg.Bottom, baseColor);

            if (fvg.IsBreaker && FvgDisplayMode == SmcFvgDisplayMode.Breakers)
            {
                Color breakerFill = WithAlpha(baseColor, Math.Min(255, baseColor.A + 30));
                FillZone(gr, toX, toY, fvg.BreakerTime, rightEdge, fvg.Top, fvg.Bottom, breakerFill);
                OutlineZone(gr, toX, toY, fvg.BreakerTime, rightEdge, fvg.Top, fvg.Bottom, Opaque(baseColor), 2f);
            }

            if (ShowFvgMidLine)
            {
                float x1 = toX(fvg.OriginTime), x2 = toX(naturalEnd);
                float y = toY((fvg.Top + fvg.Bottom) / 2.0);
                gr.DrawLine(midPen, x1, y, x2, y);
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

            using (var pen = new Pen(seg.LineColor, 1) { DashStyle = seg.Style })
                gr.DrawLine(pen, x1, y, x2, y);

            if (seg.ShowBubble)
            {
                using var bubbleBrush = new SolidBrush(WithAlpha(seg.LineColor, 60));
                const float r = 3f;
                gr.FillEllipse(bubbleBrush, x1 - r, y - r, r * 2, r * 2);
            }

            if (!string.IsNullOrEmpty(seg.Text))
            {
                float midX = (x1 + x2) / 2f;
                float ty = labelAbove ? y - 14 : y + 4;
                using var brush = new SolidBrush(seg.LineColor);
                gr.DrawString(seg.Text, font, brush, midX, ty, fmt);
            }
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
                DrawFvgZones(gr, toX, toY, _bullishFvgs, BullishFvgColor, rightEdge, extendedEdge);
                DrawFvgZones(gr, toX, toY, _bearishFvgs, BearishFvgColor, rightEdge, extendedEdge);
            }

            if (ShowSwingStructure)
            {
                DrawStructureSegments(gr, toX, toY, _bullSegments, labelAbove: true);
                DrawStructureSegments(gr, toX, toY, _bearSegments, labelAbove: false);
            }
        }
        catch
        {
            // A paint-time exception must never take the whole chart down; fail silently.
        }
    }

    #endregion
}
