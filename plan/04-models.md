# Phase 2 · New Models & Schema

> **Back:** [03 — Swing Profile Core](03-swing-profile-core.md) · **Next:** [05 — Order Blocks](05-order-blocks.md)

**File:** [`SMC/Models.cs`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Models.cs)

---

## 4.1 New Supporting Structs

```csharp
/// <summary>
/// One confirmed (or forming) zigzag turning point.
/// </summary>
internal struct Pivot
{
    public DateTime Time;
    public double   Price;

    public Pivot(DateTime t, double p) { Time = t; Price = p; }
}

/// <summary>
/// A single point on the computed Anchored VWAP line with running volatility.
/// </summary>
internal struct VwapPoint
{
    public DateTime Time;
    public double   Vwap;
    public double   StdDev;

    public VwapPoint(DateTime time, double vwap, double stdDev)
    {
        Time   = time;
        Vwap   = vwap;
        StdDev = stdDev;
    }
}
```

---

## 4.2 Comprehensive Class: `SwingProfile`

```csharp
/// <summary>
/// Computed volume + delta profile for one confirmed zigzag leg (or developing leg).
/// Includes KDE smoothed levels, topological LVN detection, and chronological A-VWAP series.
/// </summary>
internal class SwingProfile
{
    // ── Segment geometry ─────────────────────────────────────────────────────
    public DateTime TimeStart;   // Time of the first pivot of this leg
    public DateTime TimeEnd;     // Time of the second pivot of this leg
    public double   PriceMin;    // Lower price of the two pivots
    public double   PriceMax;    // Upper price of the two pivots

    // ── Profile key levels ───────────────────────────────────────────────────
    public double Poc           = double.NaN;   // Point of Control: price with max volume
    public double ValueAreaHigh = double.NaN;   // Value Area High (~68 % of volume upper bound)
    public double ValueAreaLow  = double.NaN;   // Value Area Low  (~68 % of volume lower bound)
    public double Vwap          = double.NaN;   // Volume-weighted average price across the full swing
    public double NetDelta      = 0.0;          // Net delta (buy vol - sell vol) across all levels
    public double TotalVolume   = 0.0;          // Sum of all volumes across PriceLevels
    public double DeltaRatio    = 0.0;          // NetDelta / TotalVolume in [-1, +1]

    // ── LVN key levels (Gaussian KDE + Topological Valley Scan) ──────────────
    public double LVN         = double.NaN;     // Midpoint of deepest significant valley zone
    public double LvnZoneLow  = double.NaN;     // Lower price of detected LVN valley zone
    public double LvnZoneHigh = double.NaN;     // Upper price of detected LVN valley zone

    // ── Raw histogram data ───────────────────────────────────────────────────
    public SortedDictionary<double, double> PriceLevels
        = new SortedDictionary<double, double>();

    // ── Delta histogram data ─────────────────────────────────────────────────
    public SortedDictionary<double, double> DeltaLevels
        = new SortedDictionary<double, double>();

    // ── KDE-smoothed profile (used for topological LVN detection) ────────────
    public List<(double Price, double SmoothedVol)> SmoothedLevels
        = new List<(double Price, double SmoothedVol)>();

    public double MaxVolume;                    // Volume at POC
    public double MaxAbsoluteDelta;             // Maximum absolute delta value across all levels

    // ── Chronological Anchored VWAP data series ──────────────────────────────
    public List<VwapPoint> VwapPoints = new List<VwapPoint>();

    public bool IsValid = false;

    public static SwingProfile Invalid => new SwingProfile { IsValid = false };
}
```

---

## 4.3 New Fields on `OrderBlockZone`

Add to the existing [`OrderBlockZone`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Models.cs) class:

```csharp
// ── Swing-level profile data (populated at OB creation time) ──────────────
public double SwingPoc;           // Highest-volume node of the origin swing
public double SwingVwap;          // Volume-weighted avg price of the origin swing
public double SwingVah;           // Value Area High of the origin swing
public double SwingVal;           // Value Area Low of the origin swing
public double SwingLvn;           // Low Volume Node of the origin swing (if present in zone)
public double SwingNetDelta;      // Net delta of the origin swing
public double SwingDeltaRatio;    // SwingNetDelta / SwingTotalVolume in [-1, +1]
public bool   HasSwingProfile;    // True if swing profile data is available

// ── Advanced Horizon fields ───────────────────────────────────────────────
public bool   IsSpringActive;          // True if Wyckoff Spring trap is active
public double SpringBreachingDelta;    // Recorded delta during VAL breach
public bool   IsFortressOb;            // True if origin candle delta is concentrated at bottom (bullish)
public double FortressLevel;           // Sniper entry price (boundary of the bottom/top third)
public string SessionOrigin;           // Trading session of origin (e.g. "NY AM", "London")
public bool   IsAbsorptionWallActive;  // True if approach velocity suggests passive defense
public bool   IsBreakerRiskActive;     // True if approach velocity suggests breakout failure
```

---

## 4.4 New Fields on `StructureSegment`

Add to the existing [`StructureSegment`](file:///c:/Users/LJ%20JOLO/source/repos/Indicator3/Indicator3/SMC/Models.cs) class:

```csharp
// ── Swing-level profile data for this BOS/CHoCH leg ──────────────────────
public double SegmentPoc;
public double SegmentVwap;
public double SegmentNetDelta;
public double SegmentDeltaRatio;
public bool   HasSegmentProfile;

// ── Advanced Horizon fields ───────────────────────────────────────────────
public string CvdDivergenceLabel;      // e.g. "BOS (Bearish CVD Div)"
```

---

## 4.5 New Fields on `FairValueGapZone`

```csharp
// ── Volume context ────────────────────────────────────────────────────────
public double GapVolumeRatio;   // Fraction of swing volume that traded inside the gap range
public double SwingVwap;        // VWAP of the swing that produced this FVG (for premium/discount)
public bool   IsPremium;        // Gap midpoint > SwingVwap (for bullish) or < SwingVwap (for bearish)

// ── Advanced Horizon & LVN fields ─────────────────────────────────────────
public bool   IsVacuumFvg;      // True if gap is located in an LVN (speed-of-passage & low resting volume)
public double TargetHvnPrice;   // Next nearest major High Volume Node (HVN / SwingPoc)
public double GapLvnMidpoint;   // Midpoint of the topological LVN overlapping this FVG
```

---

## 4.6 New Enum: `SmcObMetricsMode`

```csharp
public enum SmcObMetricsMode
{
    Legacy,   // Original volume + percentage label
    Compact,  // Single line: Delta Ratio + POC price
    Full      // Two lines: POC/VWAP + Delta/Delta Ratio
}
```
