using VibeCast.Shelf;
using Xunit;

namespace VibeCast.Steam.Tests;

public class StepsTests
{
    /// <summary>Half a second at a time, as in the program. Says when it stepped aside.</summary>
    private static long? Go(RunSteps s, ref long now, int ms, bool alive, bool other, bool aside = false)
    {
        long? stepped = null;
        for (var end = now + ms; now < end;) { now += 500; if (s.Next(now, alive, other, aside)) stepped ??= now; }
        return stepped;
    }

    [Fact]
    public void Steps_aside_when_the_game_is_in_front_and_ends_with_it()
    {
        long now = 0;
        var s = new RunSteps(0);
        Assert.Null(Go(s, ref now, 5000, false, false));
        Assert.Null(Go(s, ref now, 4000, true, false)); // It runs, and has no window yet.
        Assert.Equal(RunPhase.Playing, s.Phase);
        Assert.NotNull(Go(s, ref now, 3000, true, true));
        Assert.Null(Go(s, ref now, 60_000, true, true, true));
        Go(s, ref now, 1000, false, false, true);
        Assert.Equal(RunPhase.Playing, s.Phase); // It may start again, as launchers do.
        Go(s, ref now, 1000, true, true, true);
        Go(s, ref now, 4000, false, false, true);
        Assert.Equal(RunPhase.Ended, s.Phase);
        Assert.InRange(s.LastAlive - s.PlayingSince, 60_000, 75_000);
    }

    [Fact]
    public void A_flash_of_another_window_is_no_reason()
    {
        long now = 0;
        var s = new RunSteps(0);
        for (var i = 0; i < 20; i++) { Assert.False(s.Next(now += 500, true, true, false)); Assert.False(s.Next(now += 500, true, false, false)); }
    }

    [Fact]
    public void Gives_up_when_nothing_happens_but_not_while_something_asks()
    {
        long now = 0;
        var s = new RunSteps(0);
        Go(s, ref now, 300_000, false, true, true);
        Assert.Equal(RunPhase.Starting, s.Phase);
        Go(s, ref now, RunSteps.WaitMs + 1000, false, false);
        Assert.Equal(RunPhase.Failed, s.Phase);
    }

    [Fact]
    public void A_visit_ends_when_the_window_is_left_or_the_thing_is_done()
    {
        long now = 0;
        var s = new RunSteps(0, true);
        Assert.Null(Go(s, ref now, 5000, true, false));
        Assert.NotNull(Go(s, ref now, 3000, true, true));
        Go(s, ref now, 1000, true, false, true); // From one of its windows to the next.
        Go(s, ref now, 1000, true, true, true);
        Assert.Equal(RunPhase.Playing, s.Phase);
        Go(s, ref now, 2500, true, false, true);
        Assert.Equal(RunPhase.Ended, s.Phase);

        now = 0;
        s = new RunSteps(0, true);
        Go(s, ref now, 3000, true, true);
        Go(s, ref now, 500, false, true, true);
        Assert.Equal(RunPhase.Ended, s.Phase);

        now = 0;
        s = new RunSteps(0, true);
        Go(s, ref now, RunSteps.OpenMs + 1000, true, false);
        Assert.Equal(RunPhase.Failed, s.Phase);
    }

    [Fact]
    public void Finds_what_runs_in_a_folder()
    {
        Assert.True(Processes.Under(Path.GetDirectoryName(Environment.ProcessPath)!));
        Assert.False(Processes.Under(Path.Combine(Path.GetTempPath(), "no such game")));
        Assert.False(Processes.Of("Nobody.Game_1234567890abc"));
    }

    [Fact]
    public void The_search_puts_the_beginning_first()
    {
        ShelfGame G(string t) => new(t, t);
        var all = new[] { G("The Last Harbour"), G("Harbour Heat"), G("Pokémon Yard"), G("Grand Racing Five"), G("Star Courier") };
        Assert.Equal(["Harbour Heat", "The Last Harbour"], SearchScreen.Match(all, "harb").Select(g => g.Title));
        Assert.Equal(["The Last Harbour"], SearchScreen.Match(all, "last h").Select(g => g.Title));
        Assert.Equal(["Pokémon Yard"], SearchScreen.Match(all, "pokemon").Select(g => g.Title));
        Assert.Equal(["Grand Racing Five"], SearchScreen.Match(all, "grf").Select(g => g.Title));
        Assert.Empty(SearchScreen.Match(all, " "));
        Assert.Equal('L', all[0].Letter);
    }
}
