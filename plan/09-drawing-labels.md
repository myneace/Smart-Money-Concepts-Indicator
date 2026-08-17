# Phase 4 · Drawing & Label Improvements

> **Back:** [08 — Fair Value Gaps](08-fair-value-gaps.md) · **Next:** [10 — Advanced Horizons](10-advanced-horizons.md)

**File:** [`SMC/Indicator3.Drawing.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Indicator3.Drawing.cs)

---

## 9.1 Multi-Layer OB Rendering

Inside `DrawOrderBlocks`, after filling the base zone:

```
Layer 1 (bottom):  FillZone(VAH, VAL)            ← Value Area fill (graded by Delta Ratio)
Layer 2 (core):    DrawLine at ob.SwingPoc       ← POC line (solid, full opacity)
Layer 3 (mid):     DrawLine at ob.Avg (VWAP)    ← Swing VWAP dashed line
Layer 4 (void):    DrawLine at ob.SwingLvn       ← LVN line (dotted, muted void marker)
Layer 5 (fortress):DrawLine at ob.FortressLevel  ← Fortress sniper entry (thick solid line, if active)
```

---

## 9.2 Delta-Graded Opacity

The fill alpha of the OB base zone is mapped to `abs(ob.SwingDeltaRatio)`:

```csharp
int alpha = (int)(25 + abs(ob.SwingDeltaRatio) * 200); // 25 (weak) to 225 (institutional)
Color gradedColor = WithAlpha(baseColor, alpha);
FillZone(gr, toX, toY, ob.OriginTime, segmentEnd, ob.Top, ob.Bottom, gradedColor);
```

---

## 9.3 Metrics Label — Adaptive Mode (micro / compact / full)

Drawing POC, VWAP, Delta, Delta Ratio, VAH, and VAL simultaneously inside a narrow OB box causes text overlap and clipping on low timeframes (1m/5m). Label rendering must be gated on the OB box's pixel height and the global chart zoom/density scale to prevent visual walls of text when zoomed out.

```csharp
if (ShowObMetrics && ob.HasSwingProfile)
{
    // Global Zoom Threshold: Suppress metrics if bar spacing is too dense (zoomed out far)
    // or if the pixel distance between swings is below a threshold.
    double barWidthPx = this.ChartInfo?.BarsWidth ?? 5.0; // Quantower bar width in pixels
    if (barWidthPx < 2.0)
    {
        // Suppress rendering completely when zoomed out far
        return;
    }

    // Convert price height of the OB zone to screen-space pixels.
    double boxHeightPx = (ob.Top - ob.Bottom) / PriceToPixelRatio;

    if (boxHeightPx < 12)
    {
        // Micro-mode: box too narrow for any text.
        // Draw a single 1-px POC tick mark on the zone border only if chart is not dense
        if (barWidthPx >= 4.0)
            DrawPocTickMark(gr, ob.SwingPoc);
    }
    else if (boxHeightPx < 28)
    {
        // Compact-mode: one line — Delta Ratio + POC price only.
        string compact = $"Δ{ob.SwingDeltaRatio:+0%;-0%}  POC {FormatPrice(ob.SwingPoc)}";
        DrawLabel(gr, compact, ob.Top, ob.Bottom);
    }
    else
    {
        // Full-mode: two lines — matches ObMetricsMode.Full setting.
        string line1 = $"POC {FormatPrice(ob.SwingPoc)}  VWAP {FormatPrice(ob.SwingVwap)}";
        string line2 = $"Δ {FormatDelta(ob.SwingNetDelta)}  ({ob.SwingDeltaRatio:+0%;-0%})";
        // Draw line1 above ob.Avg, line2 below ob.Avg.
        DrawLabelTwoLine(gr, line1, line2, ob.Avg);
    }
}
```


> [!IMPORTANT]
> **Delta Sign Convention.** The delta value used in all labels and strength calculations assumes:
> `Delta = AskVolume − BidVolume` (positive = net aggressive buying pressure).
> This matches the convention used internally by Quantower's `PriceLevels.Delta` property.
> If a specific broker feed inverts the sign, apply the guard:
> ```csharp
> [InputParameter("OB - Invert Delta Sign", 123)]
> public bool InvertDeltaSign = false;
> ```
> Apply `delta *= InvertDeltaSign ? -1 : 1` inside the `BuildSwingProfile` accumulation loop.

---

## 9.4 Structure Segment Labels — Delta Suffix

In `DrawStructureSegments`:

```csharp
string display = seg.HasSegmentProfile
    ? $"{seg.Text}  Δ{seg.SegmentDeltaRatio:+0%;-0%}"
    : seg.Text;
```

---

## 9.5 Wyckoff Spring & Fortress OB Drawing

**If `ob.IsSpringActive`:**
- Draw double-border outlines on the OB fill zone (`PenStyle.Solid` and a parallel border inset by 2 pixels).
- Render a custom green (bullish) or red (bearish) text label `"🟢 Spring"` at the wick extreme of the breaching candle.

**If `ob.IsFortressOb`:**
- Draw a thick solid horizontal line (3px thickness, high opacity) at the `ob.FortressLevel` within the OB zone, labeled `"Fortress Sniper Entry"`.

---

## 9.6 LVN-to-HVN Bridging FVG Arrow

In `DrawFvgZones`, if `fvg.IsVacuumFvg`:
- Draw a faint, projected dotted arrow line starting from the center of the FVG origin zone projecting forward to the right, ending at `fvg.TargetHvnPrice` horizontal level.
- Render text at the arrow tip: `"HVN Target: [Price]"` (representing the next major volume magnet).

---

## 9.7 CVD Divergence Structure Label

In `DrawStructureSegments`, if `!string.IsNullOrEmpty(seg.CvdDivergenceLabel)`:
- Use `seg.CvdDivergenceLabel` (e.g. `"BOS (Bearish CVD Div)"`) in place of standard `"BOS"` text.
- Color code the text red (bearish divergence) or green (bullish divergence) to warn the trader.

---

## 9.8 Session Origin Tags & Absorption Warnings

In `DrawOrderBlocks`:
1. Append `ob.SessionOrigin` inside the OB metric label:
   - For example: `[NY AM] POC 18,245 | VWAP 18,241`
2. If `ob.IsAbsorptionWallActive`:
   - Draw a small tag above/below the OB box: `"🛡️ Absorption Wall"`.
3. If `ob.IsBreakerRiskActive`:
   - Draw a small tag above/below the OB box: `"⚠️ Breaker Risk"`.
