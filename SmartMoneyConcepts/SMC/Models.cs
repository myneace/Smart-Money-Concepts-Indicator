namespace SmartMoneyConcepts;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

#region Enums

public enum SmcStructureAlgorithm
{
    ExtremePoints,
    AdjustedPoints
}

public enum SmcObConstruction
{
    Length,
    Full
}

public enum SmcMitigationSource
{
    Close,
    Wick,
    Average
}

public enum SmcOverlapPreference
{
    KeepRecent,
    KeepOld
}

public enum SmcFvgDisplayMode
{
    FairValueGap,
    Breakers
}

public enum SmcObMetricsMode
{
    Legacy,   // Original volume + percentage label
    Compact,  // Single line: Delta Ratio + POC price
    Full      // Two lines: POC/VWAP + Delta/Delta Ratio
}

#endregion

#region Supporting Structs & Profile Types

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

    public virtual bool IsValid { get; set; } = false;

    private sealed class InvalidSwingProfile : SwingProfile
    {
        public override bool IsValid
        {
            get => false;
            set { /* immutable sentinel */ }
        }
    }

    public static readonly SwingProfile Invalid = new InvalidSwingProfile();
}

#endregion

#region Internal model types

// Equivalent of the Pine `ob` user-defined type: one bullish or bearish order block.
internal sealed class OrderBlockZone
{
    public OrderBlockZone Clone() => (OrderBlockZone)this.MemberwiseClone();

    public bool IsBullish;
    public double Top;
    public double Bottom;
    public double Avg;
    public DateTime OriginTime;
    public double Volume;
    public int CandleDirection;      // fixed at creation: +1 up-candle, -1 down-candle
    public bool IsBreaker;
    public DateTime BreakerTime;

    // Peak delta refinement state
    public bool IsDeltaRefined;
    public int OriginAbsIdx;
    public DateTime SwingStartTime = DateTime.MinValue;
    public double OriginalTop;
    public double OriginalBottom;

    // ── Swing-level profile data (populated at OB creation time) ──────────────
    public double SwingPoc         = double.NaN;  // Highest-volume node of the origin swing
    public double SwingVwap        = double.NaN;  // Volume-weighted avg price of the origin swing
    public double SwingVah         = double.NaN;  // Value Area High of the origin swing
    public double SwingVal         = double.NaN;  // Value Area Low of the origin swing
    public double SwingPriceMin    = double.NaN;  // Low extreme of the origin swing
    public double SwingPriceMax    = double.NaN;  // High extreme of the origin swing
    public double SwingTotalVolume = 0.0;         // Total traded volume of the origin swing
    public double SwingLvn         = double.NaN;  // Low Volume Node of the origin swing (if present in zone)
    public double SwingNetDelta    = 0.0;         // Net delta of the origin swing
    public double SwingDeltaRatio  = 0.0;         // SwingNetDelta / SwingTotalVolume in [-1, +1]
    public bool   HasSwingProfile  = false;       // True if swing profile data is available

    // ── Advanced Horizon fields ───────────────────────────────────────────────
    public bool     IsSpringActive;                 // True if Wyckoff Spring trap is active
    public bool     HasSpringTrap;                  // True if a Downthrust / Upthrust trap was confirmed on this OB
    public int      SpringTriggeredBarIndex = -1;  // Bar index when spring was confirmed
    public DateTime SpringTriggerTime = DateTime.MinValue; // Exact timestamp of the breaching candle
    public double   SpringTriggerPrice = double.NaN;       // Extreme wick price of the breach
    public double   SpringBreachingDelta;           // Recorded delta during VAL breach
    public bool     IsFortressOb;                   // True if origin candle delta is concentrated at bottom (bullish)
    public double FortressLevel;           // Sniper entry price (boundary of the bottom/top third)
    public string SessionOrigin = "";      // Trading session of origin (e.g. "NY AM", "London")
    public bool   IsAbsorptionWallActive;  // True if approach velocity suggests passive defense
    public bool   IsBreakerRiskActive;     // True if approach velocity suggests breakout failure

    // ── §10.6 Approach Combat Metrics (Exhaustion vs. Attack) ─────────────────
    // Exhaustion: delta AND volume monotonically decreasing over last 3 approach bars = bounce likely
    // Attack:     delta AND volume monotonically increasing over last 3 approach bars = OB will fail
    public bool   IsApproachExhaustion;        // True if delta is drying up as price nears the OB
    public bool   IsApproachAttack;            // True if delta is accelerating as price nears the OB
    public int    ApproachTriggeredBarIndex = -1; // Bar index when approach metrics were detected

    // Activity shading state (analogous to the Pine `umt()` 2:1 paced fill).
    public int MoveState = 1;
    public int PrimaryTicks;
    public int SecondaryTicks;
    public DateTime PrimaryEdgeTime;
    public DateTime SecondaryEdgeTime;
    public bool HasActivityEdges;
}

// Equivalent of the Pine `FVG` user-defined type.
internal sealed class FairValueGapZone
{
    public FairValueGapZone Clone() => (FairValueGapZone)this.MemberwiseClone();

    public double Top;
    public double Bottom;
    public DateTime OriginTime;
    public DateTime SwingStartTime = DateTime.MinValue;
    public bool IsBreaker;
    public DateTime BreakerTime;

    // ── Volume context ────────────────────────────────────────────────────────
    public double GapVolumeRatio;   // Fraction of swing volume that traded inside the gap range
    public double SwingVwap = double.NaN; // VWAP of the swing that produced this FVG
    public bool   IsPremium;        // Gap midpoint > SwingVwap (for bullish) or < SwingVwap (for bearish)

    // ── Advanced Horizon & LVN fields ─────────────────────────────────────────

    /// <summary>
    /// True when the FVG price range overlaps a topologically-identified Low Volume Node (LVN) zone.
    /// This indicates genuine institutional liquidity absence in this price region.
    /// </summary>
    public bool IsLvnVacuum;

    /// <summary>
    /// True when the fraction of swing volume that traded inside the gap is below
    /// <c>FvgVacuumVolumeThresholdPercent</c>. Captures geometrically large, low-participation gaps.
    /// </summary>
    public bool IsVolumeVacuum;

    /// <summary>
    /// Backward-compatible aggregate: true if either <see cref="IsLvnVacuum"/> or
    /// <see cref="IsVolumeVacuum"/> is true. Used by all downstream Drawing and rendering code.
    /// </summary>
    public bool IsVacuumFvg => IsLvnVacuum || IsVolumeVacuum;

    public double TargetHvnPrice = double.NaN; // Next nearest major High Volume Node (HVN / SwingPoc)
    public double GapLvnMidpoint = double.NaN; // Midpoint of the topological LVN overlapping this FVG
}

// Equivalent of one Pine `drawms` entry: a single BOS/CHoCH structure segment.
internal sealed class StructureSegment
{
    public StructureSegment Clone() => (StructureSegment)this.MemberwiseClone();

    public DateTime X1;
    public DateTime X2;
    public double Y;
    public string Text = "";
    public Color LineColor;
    public DashStyle Style;
    public bool ShowBubble;

    // ── Swing-level profile data for this BOS/CHoCH leg ──────────────────────
    public double SegmentPoc        = double.NaN;
    public double SegmentVwap       = double.NaN;
    public double SegmentNetDelta   = 0.0;
    public double SegmentDeltaRatio = 0.0;
    public bool   HasSegmentProfile = false;
    public int    BarCount          = 1;

    // ── Advanced Horizon & Sweep fields ───────────────────────────────────────
    public string CvdDivergenceLabel = "";     // e.g. "BOS (Bearish CVD Div)"
    public bool   IsAbsorptionSweep  = false;  // True if high counter-delta absorption at wick
}

#endregion
