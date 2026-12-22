using Xunit;

namespace VibeCast.Steam.Tests;

public class LaunchTests
{
    private static string Says(string what, uint app = 70) => $"[2026-12-09 18:21:09] GameAction [AppID {app}, ActionID 11] : LaunchApp {what}\r";

    [Fact]
    public void Follows_a_start_through_its_update_and_a_question()
    {
        var l = new LaunchLog(70);
        l.Console(Says("changed task to DownloadingDepots with \"\"", 71));
        Assert.False(l.Heard);
        l.Console(Says("changed task to DownloadingDepots with \"\""));
        Assert.True(l.Loading);
        Assert.Equal("Loading its update", l.Words);
        l.Console(Says("changed task to ShowEula with \"\""));
        l.Console(Says("waiting for user response to ShowEula \"\""));
        Assert.Contains("agreement", l.Question);
        l.Console(Says("continues with user response \"ShowEula\""));
        Assert.Null(l.Question);
        l.Console(Says("waiting for user response to KickingOtherSession \"Star Courier\""));
        Assert.Contains("another PC", l.Question);
        l.Console(Says("changed task to CreatingProcess with \"\""));
        Assert.Null(l.Question);
        Assert.False(l.Loading);
    }

    [Fact]
    public void Says_why_a_game_does_not_start()
    {
        var l = new LaunchLog(70);
        l.Console(Says("failed with AppError_28 with \"C:\\no such folder\\game.exe\""));
        l.Console(Says("changed task to Failed with \"\""));
        Assert.True(l.MissingFile);
        Assert.Contains("missing", l.Refusal);
        l.Console(Says("changed task to UpdatingAppInfo with \"\""));
        Assert.Null(l.Refusal); // A new try.
        l.Console(Says("failed with AppError_9 with \"\""));
        Assert.False(l.MissingFile);
        Assert.Contains("error 9", l.Refusal);
    }

    [Fact]
    public void Knows_the_programs_of_a_game_and_when_it_is_saved()
    {
        var l = new LaunchLog(70);
        l.Processes("[2026-12-21 01:25:01] AppID 70 adding PID 16276 as a tracked process \"\"C:\\Elsewhere\\launcher.exe\"\"");
        l.Processes("[2026-12-21 01:25:01] AppID 71 adding PID 5 as a tracked process \"\"C:\\x.exe\"\"");
        Assert.True(l.Has(16276));
        Assert.False(l.Has(5));
        l.Processes("[2026-12-21 01:25:10] AppID 70 no longer tracking PID 16276, exit code 0");
        Assert.False(l.Has(16276));
        l.Cloud("[2026-12-21 01:25:01] [AppID 70] Starting sync (AC Launch,down,)");
        Assert.False(l.Saving);
        l.Cloud("[2026-12-21 01:25:10] [AppID 70] Starting sync (up,AC Exit,) ");
        l.Cloud("[2026-12-21 01:25:10] [AppID 71] Upload complete in build list");
        Assert.True(l.Saving);
        l.Cloud("[2026-12-21 01:25:11] [AppID 70] Upload complete, result OK");
        Assert.False(l.Saving);
        Assert.False(l.NotSaved);
    }

    [Theory]
    [InlineData("[2026-12-21 21:54:14] Downloading update (12,345 of 49,380 KB)...", "Steam loads a new version of itself, 25 %")]
    [InlineData("[2026-12-21 21:54:14] Extracting package...", "Steam sets up a new version of itself")]
    [InlineData("[2026-12-21 21:54:14] Nothing to do", null)]
    public void Tells_that_Steam_updates_itself(string line, string? words) => Assert.Equal(words, SteamLaunch.Updating(line));

    [Fact]
    public void Reads_only_what_was_added_to_a_log()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "old\n");
            var l = new LogTail(file);
            l.Skip();
            Assert.Empty(l.Read());
            File.AppendAllText(file, "one\ntwo\nhal");
            Assert.Equal(["one", "two"], l.Read());
            File.AppendAllText(file, "f\n");
            Assert.Equal(["half"], l.Read());
            File.WriteAllText(file, "new\n"); // Steam began the file again.
            Assert.Equal(["new"], l.Read());
        }
        finally { File.Delete(file); }
    }
}
