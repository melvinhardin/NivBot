using NivBot.Features.Shared;

namespace NivBot.Tests.Unit;

public class OsrsLevelsTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(82, 1)]
    [InlineData(83, 2)]
    [InlineData(6_517_253, 92)]
    [InlineData(13_034_430, 98)]
    [InlineData(13_034_431, 99)]
    [InlineData(200_000_000, 99)]
    public void FromXp_matches_the_in_game_table(long xp, int level) =>
        Assert.Equal(level, OsrsLevels.FromXp(xp));

    [Fact]
    public void XpFor_99_is_the_level_99_constant() =>
        Assert.Equal(OsrsLevels.Level99Xp, OsrsLevels.XpFor(99));
}

public class OsrsNamesTests
{
    [Theory]
    [InlineData("Niv Lem", "niv lem")]
    [InlineData("niv_lem", "niv lem")]
    [InlineData("Niv-Lem", "niv lem")]
    [InlineData("niv lem", "niv lem")]
    [InlineData("  niv   lem  ", "niv lem")]
    [InlineData("NIV__-LEM", "niv lem")]
    [InlineData("", "")]
    public void Normalize_treats_separators_and_case_alike(string input, string expected) =>
        Assert.Equal(expected, OsrsNames.Normalize(input));
}

public class CsvTests
{
    [Fact]
    public void Parse_reads_quoted_fields_with_commas_and_escaped_quotes()
    {
        var rows = Csv.Parse("a,\"b, c\",\"say \"\"hi\"\"\"\n1,2,3");

        Assert.Equal(2, rows.Count);
        Assert.Equal(["a", "b, c", "say \"hi\""], rows[0]);
        Assert.Equal(["1", "2", "3"], rows[1]);
    }

    [Fact]
    public void Parse_handles_crlf_trims_fields_and_skips_empty_lines()
    {
        var rows = Csv.Parse(" a , b \r\n\r\n,,\r\nc,d\r\n");

        Assert.Equal(2, rows.Count);
        Assert.Equal(["a", "b"], rows[0]);
        Assert.Equal(["c", "d"], rows[1]);
    }

    [Fact]
    public void Parse_reads_the_repository_role_files()
    {
        string root = FindRepositoryRoot();
        foreach (string file in new[] { "roles-import.csv", "roles-badges-template.csv" })
        {
            var rows = Csv.Parse(File.ReadAllText(Path.Combine(root, file)));
            Assert.Equal("role_id", rows[0][0]);
            Assert.All(rows, row => Assert.Equal(8, row.Count));
        }
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "NivBot.slnx"))) { dir = dir.Parent; }
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found");
    }
}

public class LockRegistryTests
{
    [Fact]
    public async Task Same_key_runs_one_at_a_time()
    {
        var locks = new LockRegistry();
        int running = 0, maxRunning = 0;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            using IDisposable held = await locks.AcquireAsync("key", TestContext.Current.CancellationToken);
            int now = Interlocked.Increment(ref running);
            InterlockedMax(ref maxRunning, now);
            await Task.Delay(5, TestContext.Current.CancellationToken);
            Interlocked.Decrement(ref running);
        }));

        Assert.Equal(1, maxRunning);
    }

    [Fact]
    public async Task Different_keys_do_not_block_each_other()
    {
        var locks = new LockRegistry();
        using IDisposable first = await locks.AcquireAsync(LockRegistry.ForUser(1), TestContext.Current.CancellationToken);

        Task<IDisposable> second = locks.AcquireAsync(LockRegistry.ForUser(2), TestContext.Current.CancellationToken);

        Assert.True(second.IsCompletedSuccessfully);
        (await second).Dispose();
    }

    [Fact]
    public async Task Disposing_twice_releases_once()
    {
        var locks = new LockRegistry();
        IDisposable held = await locks.AcquireAsync("key", TestContext.Current.CancellationToken);
        held.Dispose();
        held.Dispose();

        using IDisposable again = await locks.AcquireAsync("key", TestContext.Current.CancellationToken);
        Task<IDisposable> blocked = locks.AcquireAsync("key", TestContext.Current.CancellationToken);
        Assert.False(blocked.IsCompleted);

        again.Dispose();
        (await blocked).Dispose();
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current) { }
    }
}
