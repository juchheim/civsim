using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CivSim.Harness;

namespace CivSim.Tests;

/// <summary>M14 WP-E7-3: the E7 geography audit is repeatable, internally consistent, and leaves world generation exactly as it found it.</summary>
public sealed class E7GeographyAuditTests
{
    private static int V(IReadOnlyList<(string Name, int Value)> row, string name) => row.First(c => c.Name == name).Value;

    [Fact]
    public void Audit_report_is_identical_across_runs_and_thread_counts()
    {
        string one = E7GeographyAudit.AuditRange(1, 4, threads: 1);
        string many = E7GeographyAudit.AuditRange(1, 4, threads: 4);
        Assert.Equal(one, many);
    }

    [Fact]
    public void A_fixed_seed_range_gives_a_fixed_digest()
    {
        string report = E7GeographyAudit.AuditRange(1, 4, threads: 2);
        string digest = report.Split('\n').First(l => l.StartsWith("digest ", StringComparison.Ordinal));
        // Pinned from the first run. If world generation changes on purpose, the audit digest moves with it: refresh this value and the report.
        Assert.Equal("digest 31c4cfc8a32c7f5d7cab729caca2862397456e7a703edc59771657977587859f", digest);
    }

    [Fact]
    public void Every_printed_share_is_between_zero_and_one_hundred_percent()
    {
        string report = E7GeographyAudit.AuditRange(1, 6, threads: 2);
        int found = 0;
        foreach (Match m in Regex.Matches(report, @"(\d+)\.(\d)%"))
        {
            found++;
            double pct = double.Parse(m.Groups[1].Value + "." + m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(pct, 0.0, 100.0);
        }
        Assert.True(found > 15, "the report should print many shares");
    }

    [Fact]
    public void Counters_are_consistent_for_every_start()
    {
        var rows = E7GeographyAudit.Counters(1, 8, threads: 2);
        Assert.Equal(32, rows.Count);
        foreach (var row in rows)
        {
            Assert.True(V(row, "coal35U") <= V(row, "coal50U"));
            Assert.True(V(row, "coal50U") <= V(row, "coal50Same"));
            Assert.True(V(row, "coal50Same") <= V(row, "worldCoalOwnContinent"));
            Assert.True(V(row, "worldCoalOwnContinent") <= V(row, "worldCoal"));
            Assert.True(V(row, "banks16") <= V(row, "banks24"));
            Assert.True(V(row, "banks24") <= V(row, "banks36"));
            Assert.True(V(row, "banks36") <= V(row, "worldBanks"));
            Assert.True(V(row, "coalNearest") <= V(row, "coalNearestSame"));
            Assert.True(V(row, "coalNearestSame") >= 0);
        }
        // The world truth does not depend on which start is measured: it is one value per world.
        for (int w = 0; w < 8; w++)
            for (int c = 1; c < 4; c++)
            {
                Assert.Equal(V(rows[w * 4], "worldCoal"), V(rows[w * 4 + c], "worldCoal"));
                Assert.Equal(V(rows[w * 4], "worldIron"), V(rows[w * 4 + c], "worldIron"));
                Assert.Equal(V(rows[w * 4], "worldBanks"), V(rows[w * 4 + c], "worldBanks"));
            }
    }
}
