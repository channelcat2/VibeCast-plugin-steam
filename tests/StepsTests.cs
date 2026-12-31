using VibeCast.Shelf;
using Xunit;

namespace VibeCast.Steam.Tests;

public class StepsTests
{
    private const nint A = 100, B = 200;

    /// <summary>A quarter of a second at a time, as in the program. Gives every step that was more than nothing.</summary>
    private static List<Step> Go(RunSteps s, ref long now, int ms, Sight sees)
    {
        var steps = new List<Step>();
        for (var end = now + ms; now < end;) { now += 250; if (s.Next(now, sees) is var step and not Step.None) steps.Add(step); }
        return steps;
    }

    [Fact]
    public void Covers_until_the_window_is_there_and_ends_with_the_game()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        Assert.Equal([Step.Cover], Go(s, ref now, 5000, new(false, 0, InFront.Client))); // Steam's own window comes to the front, under the cover.
        Assert.Empty(Go(s, ref now, 4000, new(true, 0, InFront.Us))); // It runs, and has no window yet.
        Assert.Equal(RunPhase.Playing, s.Phase);
        Assert.False(s.Shown);
        Assert.Equal(Step.HandOver, Go(s, ref now, 1000, new(true, A, InFront.Us))[0]);
        Assert.Empty(Go(s, ref now, 60_000, new(true, A, InFront.Game)));
        Assert.Empty(Go(s, ref now, 1000, new(false, 0, InFront.Us)));
        Assert.Equal(RunPhase.Playing, s.Phase); // It may start again, as launchers do.
        Assert.Contains(Step.HandOver, Go(s, ref now, 1000, new(true, B, InFront.Us)));
        Go(s, ref now, 1000, new(true, B, InFront.Game));
        Go(s, ref now, 4000, new(false, 0, InFront.Us));
        Assert.Equal(RunPhase.Ended, s.Phase);
        Assert.InRange(s.LastAlive - s.PlayingSince, 60_000, 75_000);
    }

    [Fact]
    public void A_window_that_flashes_by_is_no_reason()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        s.Next(now += 250, new(true, 0, InFront.Us));
        for (var i = 0; i < 20; i++) { Assert.Equal(Step.None, s.Next(now += 100, new(true, A + i, InFront.Us))); Assert.Equal(Step.None, s.Next(now += 100, new(true, 0, InFront.Us))); }
        Assert.False(s.Shown);
    }

    [Fact]
    public void Shows_a_question_and_covers_again_after_it()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        Assert.Equal([Step.Cover], Go(s, ref now, 1000, new(false, 0, InFront.Us)));
        Assert.Empty(Go(s, ref now, 1000, new(false, 0, InFront.Client, Asks: true))); // Most of them Steam answers itself.
        Assert.Empty(Go(s, ref now, 1000, new(false, 0, InFront.Client)));
        Assert.Equal([Step.ShowClient], Go(s, ref now, 300_000, new(false, 0, InFront.Client, Asks: true)));
        Assert.Equal(RunPhase.Starting, s.Phase);
        Assert.Equal([Step.Cover], Go(s, ref now, 1000, new(false, 0, InFront.Client)));
        // One that doesn't say when it asks is shown after a while.
        now = 0;
        s = new RunSteps(0);
        Assert.Equal([Step.Cover, Step.ShowClient], Go(s, ref now, 20_000, new(false, 0, InFront.Client)));
    }

    [Fact]
    public void Makes_way_for_other_programs_but_not_while_something_is_set_up()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        Assert.Equal([Step.Cover], Go(s, ref now, 20_000, new(false, 0, InFront.Other, Loading: true)));
        Assert.Equal([Step.ShowOther], Go(s, ref now, 20_000, new(false, 0, InFront.Other)));
    }

    [Fact]
    public void A_game_that_was_played_is_over_at_once()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        Go(s, ref now, 1000, new(true, A, InFront.Us));
        Go(s, ref now, 10_000, new(true, A, InFront.Game, Fills: true));
        Assert.True(s.Settled);
        // The client may say for a while longer that it runs.
        Go(s, ref now, 500, new(true, 0, InFront.Us, Exited: true));
        Assert.Equal(RunPhase.Ended, s.Phase);

        // One that is still cleaning up, without a window.
        now = 0;
        s = new RunSteps(0, tells: true);
        Go(s, ref now, 1000, new(true, A, InFront.Us));
        Go(s, ref now, 10_000, new(true, A, InFront.Game, Fills: true));
        Go(s, ref now, 500, new(true, 0, InFront.Us));
        Assert.Equal(RunPhase.Playing, s.Phase); // It may only be changing its window.
        Go(s, ref now, 1000, new(true, 0, InFront.Us));
        Assert.Equal(RunPhase.Ended, s.Phase);
    }

    [Fact]
    public void Something_in_front_for_a_moment_does_not_make_a_game_a_launcher()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        Go(s, ref now, 1000, new(true, A, InFront.Us));
        Go(s, ref now, 4000, new(true, A, InFront.Game, Fills: true));
        Go(s, ref now, 500, new(true, A, InFront.Other, Fills: true));
        Go(s, ref now, 1500, new(true, A, InFront.Game, Fills: true));
        Assert.True(s.Settled);

        // One that filled the screen for a moment and makes way does not settle while nothing is there.
        now = 0;
        s = new RunSteps(0, tells: true);
        Go(s, ref now, 1000, new(true, A, InFront.Us));
        Go(s, ref now, 4000, new(true, A, InFront.Game, Fills: true));
        Go(s, ref now, 2000, new(true, 0, InFront.Us));
        Assert.False(s.Settled);
        Assert.Equal(RunPhase.Playing, s.Phase);
    }

    [Fact]
    public void A_launcher_makes_way_for_its_game()
    {
        // A small window counts as a launcher however long it is there, and so does a large one that is gone again soon.
        foreach (var (ms, fills) in new[] { (60_000, false), (3000, true) })
        {
            long now = 0;
            var s = new RunSteps(0, tells: true);
            Go(s, ref now, 1000, new(true, A, InFront.Us));
            Go(s, ref now, ms, new(true, A, InFront.Game, Fills: fills));
            Assert.False(s.Settled);
            Assert.Empty(Go(s, ref now, 2000, new(false, 0, InFront.Us, Exited: true)));
            Assert.True(s.Between);
            Assert.Equal(RunPhase.Playing, s.Phase);
            Assert.Contains(Step.HandOver, Go(s, ref now, 1000, new(true, B, InFront.Us)));
        }
    }

    [Fact]
    public void What_comes_back_after_the_end_gets_the_screen_for_a_while()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        Go(s, ref now, 1000, new(true, A, InFront.Us));
        Go(s, ref now, 10_000, new(true, A, InFront.Game, Fills: true));
        Go(s, ref now, 3000, new(false, 0, InFront.Us, Exited: true));
        Assert.Equal(RunPhase.Ended, s.Phase);
        Assert.True(s.Watches(now));
        Assert.Contains(Step.HandOver, Go(s, ref now, 1000, new(true, B, InFront.Game)));
        Assert.Equal(RunPhase.Playing, s.Phase);
        Go(s, ref now, 10_000, new(true, B, InFront.Game, Fills: true));
        Go(s, ref now, 1000, new(false, 0, InFront.Us, Exited: true));
        Assert.Equal(RunPhase.Ended, s.Phase);
        Go(s, ref now, RunSteps.WatchMs + 1000, new(false, 0, InFront.Us, Exited: true));
        Assert.False(s.Watches(now));
    }

    [Fact]
    public void A_game_somebody_left_before_it_was_there_stays_behind()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        Go(s, ref now, 1000, new(false, 0, InFront.Us));
        s.Aside = true;
        var steps = Go(s, ref now, 3000, new(true, A, InFront.Game)); // It takes the front by itself.
        Assert.Contains(Step.Stay, steps);
        Assert.DoesNotContain(Step.HandOver, steps);
        Assert.True(s.Called);
        Assert.Empty(Go(s, ref now, 30_000, new(true, A, InFront.Us)));
        s.Return();
        Assert.Contains(Step.HandOver, Go(s, ref now, 500, new(true, A, InFront.Us)));
        Go(s, ref now, 500, new(true, A, InFront.Game));
        Assert.False(s.Called);
    }

    [Fact]
    public void Home_brings_VibeCast_back_until_somebody_returns()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        Go(s, ref now, 1000, new(true, A, InFront.Us));
        Go(s, ref now, 5000, new(true, A, InFront.Game));
        Assert.Empty(Go(s, ref now, 60_000, new(true, A, InFront.Us)));
        Assert.True(s.Called);
        s.Return();
        Assert.Contains(Step.HandOver, Go(s, ref now, 500, new(true, A, InFront.Us)));
        Go(s, ref now, 500, new(true, A, InFront.Game));
        Assert.False(s.Called);
        // Somebody works in another window beside the game. That is left alone.
        Assert.Empty(Go(s, ref now, 60_000, new(true, A, InFront.Other)));
    }

    [Fact]
    public void Gives_up_when_nothing_happens_but_not_while_something_loads()
    {
        long now = 0;
        var s = new RunSteps(0, tells: true);
        Go(s, ref now, 3_600_000, new(false, 0, InFront.Us, Loading: true));
        Assert.Equal(RunPhase.Starting, s.Phase);
        Go(s, ref now, RunSteps.WaitMs + 1000, new(false, 0, InFront.Us));
        Assert.Equal(RunPhase.Failed, s.Phase);
    }

    [Fact]
    public void A_visit_ends_when_the_window_is_left_or_the_thing_is_done()
    {
        long now = 0;
        Sight here = new(true, 0, InFront.Us), there = new(true, 0, InFront.Client);
        var s = new RunSteps(0, true);
        Assert.Empty(Go(s, ref now, 5000, here));
        Assert.Equal([Step.ShowOther], Go(s, ref now, 3000, there));
        Go(s, ref now, 1000, here); // From one of its windows to the next.
        Go(s, ref now, 1000, there);
        Assert.Equal(RunPhase.Playing, s.Phase);
        Go(s, ref now, 2500, here);
        Assert.Equal(RunPhase.Ended, s.Phase);

        now = 0;
        s = new RunSteps(0, true);
        Go(s, ref now, 3000, there);
        Go(s, ref now, 500, there with { Alive = false });
        Assert.Equal(RunPhase.Ended, s.Phase);

        now = 0;
        s = new RunSteps(0, true);
        Go(s, ref now, RunSteps.OpenMs + 1000, here);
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
