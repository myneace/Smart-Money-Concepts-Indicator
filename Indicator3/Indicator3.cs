// ============================================================================================
// Smart Money Concepts — Quantower Algo indicator
//
// Ported from a TradingView Pine Script v5/v6 "Smart Money Concepts" indicator to the
// Quantower Algo C# indicator API (TradingPlatform.BusinessLayer).
//
// This is a single-file indicator meant to be dropped into a Quantower Algo Visual Studio
// project (File -> New Project -> Indicator). It targets modern C# (file-scoped namespace,
// target-typed `new`), consistent with Quantower's official Visual Studio extension templates.
//
// SCOPE NOTES (translation decisions — see the accompanying summary for the full list):
//   - Implemented: swing-based market structure (BOS / CHoCH), liquidity sweeps, two structure
//     algorithms (Extreme Points / Adjusted Points), order blocks (creation, mitigation,
//     breaker conversion, overlap hiding, volume metrics, activity shading), fair value gaps
//     (creation, mitigation, breaker mode, overlap hiding, extension, threshold filter),
//     candle coloring, structure bubbles.
//   - Omitted (see notes): the cosmetic zig-zag "mapping structure" polyline, FVG "raid"
//     markers, and the original's chart-history calculation-window limiter (Pine can look
//     ahead to `last_bar_index`; Quantower's incremental OnUpdate model cannot, so that
//     specific optimization has no faithful equivalent — see notes for the practical substitute).
// ============================================================================================

namespace SmartMoneyConcepts;

using System;
using System.Drawing;
using TradingPlatform.BusinessLayer;

public partial class SmartMoneyConceptsIndicator : Indicator, IVolumeAnalysisIndicator
{
    #region Input parameters — PSAR ZigZag (swing pivot engine)

    [InputParameter("MS - Use PSAR ZigZag Pivots", 9)]
    public bool UsePsarZigZag = true;

    [InputParameter("MS - PSAR ZigZag: SAR Start", 91, 0.001, 1, 0.001, 3)]
    public double ZzSarStart = 0.02;

    [InputParameter("MS - PSAR ZigZag: SAR Increment", 92, 0.001, 1, 0.001, 3)]
    public double ZzSarIncrement = 0.02;

    [InputParameter("MS - PSAR ZigZag: SAR Maximum", 93, 0.001, 5, 0.001, 3)]
    public double ZzSarMaximum = 0.2;

    [InputParameter("MS - PSAR ZigZag: Draw Pivots", 94)]
    public bool ZzDrawPivots = false;

    #endregion

    #region Input parameters — Market Structure

    [InputParameter("MS - Show Swing Structure (BOS / CHoCH)", 10)]
    public bool ShowSwingStructure = true;

    [InputParameter("MS - Swing Length", 11, 2, 50, 1, 0)]
    public int SwingLength = 5;

    [InputParameter("MS - Structure Algorithm", 12, variants: new object[]
    {
        "Extreme Points", SmcStructureAlgorithm.ExtremePoints,
        "Adjusted Points", SmcStructureAlgorithm.AdjustedPoints
    })]
    public SmcStructureAlgorithm StructureAlgorithm = SmcStructureAlgorithm.AdjustedPoints;

    [InputParameter("MS - Show Liquidity Sweeps", 13)]
    public bool ShowSweeps = true;

    [InputParameter("MS - Show Bubbles", 14)]
    public bool ShowBubbles = true;

    [InputParameter("MS - Color Candles By Trend", 15)]
    public bool ColorCandlesByTrend = false;

    [InputParameter("MS - Max Structure Lines Kept", 16, 10, 200, 1, 0)]
    public int MaxStructureLines = 100;

    [InputParameter("MS - Bullish Color", 17)]
    public Color BullishStructureColor = Color.FromArgb(255, 0, 245, 245);

    [InputParameter("MS - Bearish Color", 18)]
    public Color BearishStructureColor = Color.FromArgb(255, 245, 0, 245);

    #endregion

    #region Input parameters — Order Blocks

    [InputParameter("OB - Show Order Blocks", 100)]
    public bool ShowOrderBlocks = true;

    [InputParameter("OB - Show Last N", 101, 0, 50, 1, 0)]
    public int OrderBlocksCount = 5;

    [InputParameter("OB - Construction", 102, variants: new object[]
    {
        "Length (ATR limited)", SmcObConstruction.Length,
        "Full Candle", SmcObConstruction.Full
    })]
    public SmcObConstruction ObConstruction = SmcObConstruction.Length;

    [InputParameter("OB - ATR Divisor Length", 103, 1, 50, 1, 0)]
    public int ObAtrLength = 5;

    [InputParameter("OB - Mitigation Method", 104, variants: new object[]
    {
        "Close", SmcMitigationSource.Close,
        "Wick", SmcMitigationSource.Wick,
        "Average", SmcMitigationSource.Average
    })]
    public SmcMitigationSource ObMitigationMethod = SmcMitigationSource.Close;

    [InputParameter("OB - Hide Overlap", 105)]
    public bool ObHideOverlap = true;

    [InputParameter("OB - Overlap Preference", 106, variants: new object[]
    {
        "Keep Recent", SmcOverlapPreference.KeepRecent,
        "Keep Old", SmcOverlapPreference.KeepOld
    })]
    public SmcOverlapPreference ObOverlapPreference = SmcOverlapPreference.KeepRecent;

    [InputParameter("OB - Show Breaker Blocks", 107)]
    public bool ShowBreakerBlocks = false;

    [InputParameter("OB - Show Buy/Sell Activity Shading", 108)]
    public bool ShowObActivity = true;

    [InputParameter("OB - Show Mid-Line", 109)]
    public bool ShowObMidLine = true;

    [InputParameter("OB - Show Volume Metrics", 110)]
    public bool ShowObMetrics = true;

    [InputParameter("OB - Bullish Color", 111)]
    public Color BullishObColor = Color.FromArgb(26, 0, 245, 245);

    [InputParameter("OB - Bearish Color", 112)]
    public Color BearishObColor = Color.FromArgb(26, 245, 0, 245);

    [InputParameter("OB - Bullish Activity Color", 113)]
    public Color ObActivityBullColor = Color.FromArgb(128, 0, 245, 245);

    [InputParameter("OB - Bearish Activity Color", 114)]
    public Color ObActivityBearColor = Color.FromArgb(128, 245, 0, 245);

    #endregion

    #region Input parameters — Fair Value Gaps

    [InputParameter("FVG - Show Fair Value Gaps", 200)]
    public bool ShowFvg = false;

    [InputParameter("FVG - Display Mode", 201, variants: new object[]
    {
        "Fair Value Gap", SmcFvgDisplayMode.FairValueGap,
        "Breakers", SmcFvgDisplayMode.Breakers
    })]
    public SmcFvgDisplayMode FvgDisplayMode = SmcFvgDisplayMode.FairValueGap;

    [InputParameter("FVG - Show Last N", 202, 0, 50, 1, 0)]
    public int FvgCount = 5;

    [InputParameter("FVG - Mitigation Method", 203, variants: new object[]
    {
        "Close", SmcMitigationSource.Close,
        "Wick", SmcMitigationSource.Wick,
        "Average", SmcMitigationSource.Average
    })]
    public SmcMitigationSource FvgMitigationMethod = SmcMitigationSource.Close;

    [InputParameter("FVG - Threshold (x ATR)", 204, 0, 2, 0.1, 1)]
    public double FvgThreshold = 0;

    [InputParameter("FVG - Hide Overlap", 205)]
    public bool FvgHideOverlap = true;

    [InputParameter("FVG - Show Mid-Line", 206)]
    public bool ShowFvgMidLine = true;

    [InputParameter("FVG - Extend Unmitigated Gaps", 207)]
    public bool ExtendFvg = false;

    [InputParameter("FVG - Bullish Color", 208)]
    public Color BullishFvgColor = Color.FromArgb(51, 0, 245, 245);

    [InputParameter("FVG - Bearish Color", 209)]
    public Color BearishFvgColor = Color.FromArgb(51, 245, 0, 245);

    #endregion
}