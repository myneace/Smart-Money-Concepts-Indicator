namespace Indicator3.Tests;

using Microsoft.Data.Sqlite;
using SmartMoneyConcepts;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

public class RealQuantowerDataTests
{
    private readonly ITestOutputHelper _output;

    public RealQuantowerDataTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void InspectLocalQuantowerDatabase_AndTestRealMarketFootprint()
    {
        string dbPath = RealMarketDataHelper.DefaultVolumeDbPath;

        if (!File.Exists(dbPath))
        {
            _output.WriteLine($"Database file not found at: {dbPath}");
            return;
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString();

        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        // 1. Query tables in Quantower volume-analysis.db
        using var tableCmd = connection.CreateCommand();
        tableCmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table';";
        using var reader = tableCmd.ExecuteReader();

        var tables = new List<string>();
        while (reader.Read())
        {
            tables.Add(reader.GetString(0));
        }

        _output.WriteLine($"Found {tables.Count} tables in real Quantower volume-analysis.db:");
        foreach (var t in tables)
        {
            _output.WriteLine($"  - {t}");
        }

        // 2. Query symbols from description table
        using var descCmd = connection.CreateCommand();
        descCmd.CommandText = "SELECT * FROM description;";
        using var descReader = descCmd.ExecuteReader();
        _output.WriteLine("\nReal Symbols Cached in Quantower:");
        var descHeaders = new List<string>();
        for (int i = 0; i < descReader.FieldCount; i++) descHeaders.Add(descReader.GetName(i));
        _output.WriteLine(string.Join(" | ", descHeaders));
        while (descReader.Read())
        {
            var row = new List<string>();
            for (int i = 0; i < descReader.FieldCount; i++) row.Add(descReader.GetValue(i)?.ToString() ?? "NULL");
            _output.WriteLine(string.Join(" | ", row));
        }
    }

    [Fact]
    public void InspectLocalQuantowerHistoryDatabase()
    {
        string dbPath = RealMarketDataHelper.DefaultHistoryDbPath;

        if (!File.Exists(dbPath))
        {
            _output.WriteLine($"Database file not found at: {dbPath}");
            return;
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString();

        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        // Query symbols & bar counts
        using var symCmd = connection.CreateCommand();
        symCmd.CommandText = @"
            SELECT d.id, d.symbol, d.aggregation_name, p.period, COUNT(b.id) as bar_count
            FROM DESCRIPTION d
            LEFT JOIN AGGREGATION_PARAMETERS_TIME p ON d.aggregation_parameters_id = p.id
            LEFT JOIN BAR b ON b.description_id = d.id
            GROUP BY d.id, d.symbol, d.aggregation_name, p.period;";
        using var symReader = symCmd.ExecuteReader();
        _output.WriteLine("\nReal Symbols & Bars in history.db:");
        while (symReader.Read())
        {
            long id = symReader.GetInt64(0);
            string sym = symReader.GetString(1);
            string agg = symReader.GetString(2);
            string per = symReader.IsDBNull(3) ? "N/A" : symReader.GetString(3);
            long count = symReader.GetInt64(4);
            _output.WriteLine($"  ID {id}: {sym} [{agg} - {per}] -> {count} bars");
        }
    }

    [Fact]
    public void BuildSwingProfileFromRealQuantowerMarketData_ExecutesAccurately()
    {
        string dbPath = RealMarketDataHelper.DefaultVolumeDbPath;

        if (!File.Exists(dbPath))
        {
            _output.WriteLine($"Database file not found at: {dbPath}");
            return;
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString();

        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        // 1. Get the latest description_id and a time slice
        long descId = 1;
        long tStart = 0;
        long tEnd = 0;

        using (var findCmd = connection.CreateCommand())
        {
            findCmd.CommandText = "SELECT description_id, MIN(time), MAX(time) FROM volume_price_data GROUP BY description_id LIMIT 1;";
            using var r = findCmd.ExecuteReader();
            if (r.Read())
            {
                descId = r.GetInt64(0);
                tStart = r.GetInt64(1);
                tEnd = tStart + (r.GetInt64(2) - tStart) / 4;
            }
        }

        // 2. Fetch real price levels and delta levels for this swing
        var levels = new SortedDictionary<double, double>();
        var deltaLevels = new SortedDictionary<double, double>();
        double totalVolume = 0;
        double netDelta = 0;
        double maxVol = 0;
        double poc = double.NaN;

        using (var priceCmd = connection.CreateCommand())
        {
            priceCmd.CommandText = @"
                SELECT price, SUM(volume) as total_vol, SUM(buy_volume - sell_volume) as net_d
                FROM volume_price_data 
                WHERE description_id = @descId AND time >= @tStart AND time <= @tEnd
                GROUP BY price
                ORDER BY price ASC;";
            priceCmd.Parameters.AddWithValue("@descId", descId);
            priceCmd.Parameters.AddWithValue("@tStart", tStart);
            priceCmd.Parameters.AddWithValue("@tEnd", tEnd);

            using var pr = priceCmd.ExecuteReader();
            while (pr.Read())
            {
                double price = pr.GetDouble(0);
                double vol = pr.GetDouble(1);
                double delta = pr.GetDouble(2);

                levels[price] = vol;
                deltaLevels[price] = delta;
                totalVolume += vol;
                netDelta += delta;

                if (vol > maxVol)
                {
                    maxVol = vol;
                    poc = price;
                }
            }
        }

        _output.WriteLine($"Real Market Data Aggregated for description_id={descId}:");
        _output.WriteLine($"  - Total Price Levels: {levels.Count}");
        _output.WriteLine($"  - Total Traded Volume: {totalVolume:N2}");
        _output.WriteLine($"  - Cumulative Net Delta: {netDelta:N2}");
        _output.WriteLine($"  - Point of Control (POC): {poc}");

        Assert.True(levels.Count > 0, "Real market data must contain price levels");
        Assert.True(totalVolume > 0, "Real market volume must be positive");
        Assert.False(double.IsNaN(poc), "Real POC must be identified");

        // 3. Compute Value Area (68%) on REAL market distribution
        var prices = new List<double>(levels.Keys);
        int pocIdx = prices.IndexOf(poc);
        var (valIdx, vahIdx) = SmartMoneyConceptsIndicator.ComputeValueArea(prices, levels, pocIdx, totalVolume, 68.0);

        double val = prices[valIdx];
        double vah = prices[vahIdx];

        _output.WriteLine($"  - Value Area Low  (VAL 68%): {val}");
        _output.WriteLine($"  - Value Area High (VAH 68%): {vah}");

        Assert.True(val <= poc);
        Assert.True(vah >= poc);

        // Sum volume inside value area
        double insideVol = 0;
        for (int i = valIdx; i <= vahIdx; i++)
            insideVol += levels[prices[i]];

        double vaFraction = insideVol / totalVolume;
        _output.WriteLine($"  - Measured Value Area Volume Fraction: {vaFraction:P2}");
        Assert.True(vaFraction >= 0.68, "Calculated Value Area must enclose >= 68% of real market volume");

        // 4. Compute Gaussian KDE Smoothing and LVN Detection on REAL market distribution
        var smoothed = SmartMoneyConceptsIndicator.ComputeSmoothedProfile(prices, levels, kdeBandwidth: 2.0);
        Assert.Equal(prices.Count, smoothed.Count);

        var (lvnMid, lvnLow, lvnHigh) = SmartMoneyConceptsIndicator.DetectLvn(
            prices, smoothed, valIdx, vahIdx, poc, prominenceFraction: 0.20, minWidthTicks: 3);

        if (!double.IsNaN(lvnMid))
        {
            _output.WriteLine($"  - Detected Real Low Volume Node (LVN): {lvnMid} (Zone: [{lvnLow}, {lvnHigh}])");
        }
        else
        {
            _output.WriteLine("  - No significant LVN detected within Value Area for this specific swing (monotonic distribution)");
        }
    }

    [Fact]
    public void ProcessRealHistoricalBars_MarketStructure_And_OrderBlocks()
    {
        // 1. Load actual historical bars from Quantower history.db
        var bars = RealMarketDataHelper.LoadRealBars("BTCUSDT", "30 - Minute", limit: 100);
        Assert.True(bars.Count >= 20, "Should load at least 20 real bars");

        _output.WriteLine($"Processing {bars.Count} Real BTCUSDT 30m Bars from Quantower:");
        _output.WriteLine($"  Time Range: {bars.First().Time:yyyy-MM-dd HH:mm} to {bars.Last().Time:yyyy-MM-dd HH:mm}");
        _output.WriteLine($"  Price Range: Low={bars.Min(b => b.Low):N1}, High={bars.Max(b => b.High):N1}");

        // 2. Identify real swings and Order Block origins
        var obs = new List<OrderBlockZone>();

        for (int i = 2; i < bars.Count - 1; i++)
        {
            var prevBar = bars[i - 1];
            var currBar = bars[i];
            var nextBar = bars[i + 1];

            // Bullish expansion candle after down candle = Bullish OB setup
            if (prevBar.Close < prevBar.Open && currBar.Close > currBar.Open && currBar.Close > prevBar.High)
            {
                obs.Add(new OrderBlockZone
                {
                    IsBullish = true,
                    Top = prevBar.High,
                    Bottom = prevBar.Low,
                    Avg = (prevBar.High + prevBar.Low) / 2.0,
                    OriginTime = prevBar.Time,
                    CandleDirection = -1,
                    Volume = prevBar.Volume
                });
            }
            // Bearish expansion candle after up candle = Bearish OB setup
            else if (prevBar.Close > prevBar.Open && currBar.Close < currBar.Open && currBar.Close < prevBar.Low)
            {
                obs.Add(new OrderBlockZone
                {
                    IsBullish = false,
                    Top = prevBar.High,
                    Bottom = prevBar.Low,
                    Avg = (prevBar.High + prevBar.Low) / 2.0,
                    OriginTime = prevBar.Time,
                    CandleDirection = 1,
                    Volume = prevBar.Volume
                });
            }
        }

        _output.WriteLine($"\nDetected {obs.Count} Real Order Blocks:");
        foreach (var ob in obs.Take(10))
        {
            string type = ob.IsBullish ? "BULLISH" : "BEARISH";
            _output.WriteLine($"  [{type} OB] Origin: {ob.OriginTime:yyyy-MM-dd HH:mm} -> Zone: [{ob.Bottom:N1}, {ob.Top:N1}], Vol: {ob.Volume:N2}");
            Assert.True(ob.Top > ob.Bottom, "OB top must be greater than bottom");
        }
    }

    [Fact]
    public void ProcessRealHistoricalBars_FairValueGaps_And_VacuumAnalysis()
    {
        // 1. Load real bars
        var bars = RealMarketDataHelper.LoadRealBars("BTCUSDT", "30 - Minute", limit: 100);

        // 2. Detect 3-bar Fair Value Gaps
        var fvgs = new List<FairValueGapZone>();
        for (int i = 2; i < bars.Count; i++)
        {
            var bar0 = bars[i - 2];
            var bar2 = bars[i];

            if (bar2.Low > bar0.High) // Bullish FVG
            {
                fvgs.Add(new FairValueGapZone
                {
                    Top = bar2.Low,
                    Bottom = bar0.High,
                    OriginTime = bar2.Time,
                    SwingStartTime = bar0.Time
                });
            }
            else if (bar2.High < bar0.Low) // Bearish FVG
            {
                fvgs.Add(new FairValueGapZone
                {
                    Top = bar0.Low,
                    Bottom = bar2.High,
                    OriginTime = bar2.Time,
                    SwingStartTime = bar0.Time
                });
            }
        }

        _output.WriteLine($"Detected {fvgs.Count} Real Fair Value Gaps in BTCUSDT 30m dataset");

        // 3. Test Vacuum FVG analysis on real footprint
        var (levels, _, totalVol, _, poc) = RealMarketDataHelper.LoadRealFootprintSlice("BTCUSDT", limitPriceLevels: 500);

        foreach (var fvg in fvgs.Take(5))
        {
            double gapVol = 0;
            foreach (var kvp in levels)
            {
                if (kvp.Key >= fvg.Bottom && kvp.Key <= fvg.Top)
                    gapVol += kvp.Value;
            }

            fvg.GapVolumeRatio = totalVol > 0 ? (gapVol / totalVol) : 0;
            fvg.TargetHvnPrice = poc;
            fvg.IsVolumeVacuum = fvg.GapVolumeRatio < 0.05; // Less than 5% volume traded in gap

            _output.WriteLine($"  FVG [{fvg.Bottom:N1}, {fvg.Top:N1}] -> GapVolRatio: {fvg.GapVolumeRatio:P2}, TargetHVN(POC): {fvg.TargetHvnPrice:N1}, Vacuum: {fvg.IsVacuumFvg}");
        }
    }

    [Fact]
    public void MultiSymbol_FootprintProfile_RealMarketData()
    {
        string[] symbols = { "BTCUSDT", "LINKUSDT", "EGLDUSDT" };

        foreach (var sym in symbols)
        {
            var (levels, deltaLevels, totalVol, netDelta, poc) = RealMarketDataHelper.LoadRealFootprintSlice(sym, limitPriceLevels: 150);

            if (levels.Count == 0)
                continue;

            var prices = new List<double>(levels.Keys);
            int pocIdx = prices.IndexOf(poc);
            if (pocIdx < 0) pocIdx = prices.Count / 2;

            var (valIdx, vahIdx) = SmartMoneyConceptsIndicator.ComputeValueArea(prices, levels, pocIdx, totalVol, 68.0);
            var smoothed = SmartMoneyConceptsIndicator.ComputeSmoothedProfile(prices, levels, kdeBandwidth: 2.0);

            _output.WriteLine($"\nMulti-Symbol Profile for {sym}:");
            _output.WriteLine($"  - Levels: {levels.Count}, TotalVol: {totalVol:N2}, NetDelta: {netDelta:N2}");
            _output.WriteLine($"  - POC: {poc:N4}, VAL: {prices[valIdx]:N4}, VAH: {prices[vahIdx]:N4}");

            Assert.True(prices[valIdx] <= poc || valIdx <= pocIdx);
            Assert.True(prices[vahIdx] >= poc || vahIdx >= pocIdx);
        }
    }
}
