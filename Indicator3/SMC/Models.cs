namespace SmartMoneyConcepts;

using System;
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

#endregion

#region Internal model types

// Equivalent of the Pine `ob` user-defined type: one bullish or bearish order block.
internal sealed class OrderBlockZone
{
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
    public double OriginalTop;
    public double OriginalBottom;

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
    public double Top;
    public double Bottom;
    public DateTime OriginTime;
    public bool IsBreaker;
    public DateTime BreakerTime;
}

// Equivalent of one Pine `drawms` entry: a single BOS/CHoCH structure segment.
internal sealed class StructureSegment
{
    public DateTime X1;
    public DateTime X2;
    public double Y;
    public string Text = "";
    public Color LineColor;
    public DashStyle Style;
    public bool ShowBubble;
}

#endregion
