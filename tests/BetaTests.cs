using VibeCast.Shelf;
using Xunit;

namespace VibeCast.Steam.Tests;

public class BetaTests
{
    private static Kv App(string branches) => Kv.Parse("\"depots\" { \"branches\" { " + branches + " } }");

    [Fact]
    public void Lists_all_versions_but_the_normal_one()
    {
        var all = Betas.Of(App("""
            "public" { "buildid" "9" "timeupdated" "1777672678" } "old" { "buildid" "3" "description" "old" "timebuildupdated" "1548759242" } "open-beta" { "buildid" "10" "description" " Open Beta " "timeupdated" "1777730479" "timebuildupdated" "1777695532" } "bare" { }
            """));
        Assert.Equal(["open-beta", "old", "bare"], all.Select(b => b.Name));
        Assert.Equal(["Open Beta", null, null], all.Select(b => b.About));
        Assert.StartsWith("Open Beta  ·  Updated ", SteamStore.Describe(all[0]));
        Assert.StartsWith("Updated ", SteamStore.Describe(all[1]));
        Assert.Null(SteamStore.Describe(all[2]));
        Assert.Empty(Betas.Of(App("\"public\" { \"buildid\" \"9\" }")));
        Assert.Empty(Betas.Of(Kv.Parse("\"common\" { \"name\" \"No parts\" }")));
    }

    [Theory]
    [InlineData("", null), InlineData("\"UserConfig\" { \"language\" \"english\" }", null), InlineData("\"UserConfig\" { \"BetaKey\" \"\" }", null)]
    [InlineData("\"UserConfig\" { \"BetaKey\" \"public\" }", null), InlineData("\"UserConfig\" { \"betakey\" \"open-beta\" }", "open-beta")]
    [InlineData("\"UserConfig\" \"broken\"", null)]
    public void Reads_the_chosen_version(string manifest, string? chosen) => Assert.Equal(chosen, Betas.Chosen(Kv.Parse(manifest)));

    [Fact]
    public void Knows_the_normal_version_by_all_its_names()
    {
        Assert.True(Betas.Same(null, "Public"));
        Assert.True(Betas.Same("", null));
        Assert.True(Betas.Same("Open-Beta", "open-beta"));
        Assert.False(Betas.Same("open-beta", null));
        Assert.Null(Betas.Chosen(null));
    }

    [Fact]
    public void Does_not_switch_a_game_that_runs_or_loads()
    {
        var g = new ShelfGame("7", "Tidewright") { State = GameState.Ready };
        Assert.Null(SteamStore.Busy(g, false));
        Assert.Contains("Close", SteamStore.Busy(g, true));
        Assert.Contains("Close", SteamStore.Busy(g with { Running = true }, false));
        Assert.Contains("updating", SteamStore.Busy(g with { State = GameState.Update, Share = 0.4 }, false));
        Assert.Contains("updating", SteamStore.Busy(g with { State = GameState.Paused }, false));
        Assert.Null(SteamStore.Busy(g with { State = GameState.Update }, false)); // It waits for an update, but nothing is being loaded.
    }

    [Fact]
    public void Understands_the_program_that_asks_Steam()
    {
        Assert.Equal(new SwitchAnswer(true, "open-beta"), HelperSwitch.Read("beta\t0\t3\t9\t0\tpublic\t\r\nbeta\t1\t2\t10\t0\topen-beta\tOpen Beta\nset\t1\nnow\topen-beta\n"));
        Assert.Equal(new SwitchAnswer(true, Betas.Public), HelperSwitch.Read("set\t1\nnow\t\n"));
        Assert.Equal(new SwitchAnswer(false, Betas.Public, "Steam refused"), HelperSwitch.Read("set\t0\nnow\t\n"));
        Assert.Equal(new SwitchAnswer(false, null, "Steam can't be reached"), HelperSwitch.Read("error\tSteam can't be reached\n"));
        Assert.False(HelperSwitch.Read("").Taken);
        Assert.False(HelperSwitch.Read("set").Taken);
    }

    [Fact]
    public async Task The_stand_in_answers_as_it_is_told()
    {
        var folder = Directory.CreateTempSubdirectory("steam").FullName;
        try
        {
            var s = new PretendSwitch(folder);
            Assert.True(s.Ready);
            Assert.Equal(new SwitchAnswer(true, "beta"), await s.Switch(7, "beta"));
            Assert.Equal(new SwitchAnswer(true, Betas.Public), await s.Switch(7, null));
            File.WriteAllText(Path.Combine(folder, "betas.txt"), "refuse");
            Assert.False((await s.Switch(7, "beta")).Taken);
            File.WriteAllText(Path.Combine(folder, "betas.txt"), "window");
            Assert.False(s.Ready);
            Assert.Equal(["beta 7 beta", "beta 7 public", "beta 7 beta"], File.ReadAllLines(Path.Combine(folder, "asked.txt")));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Is_off_until_it_was_tried_with_the_real_Steam()
    {
        var folder = Directory.CreateTempSubdirectory("steam").FullName;
        try { Assert.False(new HelperSwitch(folder, folder).Ready); }
        finally { Directory.Delete(folder, true); }
    }
}
