using System.IO;
using VibeCast.Shelf;

namespace VibeCast.Steam;

/// <summary>The menu with the versions of a game, and the change from one to another.</summary>
internal sealed partial class SteamStore
{
    private IBetaSwitch? _switch;
    private IBetaSwitch Switcher => _switch ??= _steam.Pretends ? new PretendSwitch(_steam.Folder!) : new HelperSwitch(_host.Folder, _host.Data);
    private bool _switching;

    private string? Chosen(uint id) => _here.TryGetValue(id, out var h) ? Betas.Chosen(h.State) : null;
    private IReadOnlyList<Beta> BetasOf(uint id) => _known.GetValueOrDefault(id)?.Betas ?? [];
    private bool HasBetas(uint id) => _here.ContainsKey(id) && (BetasOf(id).Count > 0 || Chosen(id) is not null);

    private GameAction[] BetaAction(ShelfGame g) => HasBetas(IdOf(g)) ? [new("Betas", MenuIcons.Rows, () => ChooseBeta(g))] : [];

    private void ChooseBeta(ShelfGame g)
    {
        var id = IdOf(g);
        _host.ShowMenu(() =>
        {
            var (chosen, all) = (Chosen(id), BetasOf(id));
            var items = new List<MenuItem> { new(Betas.None, () => AskBeta(g, null), Current: chosen is null) { Help = "The normal version of the game." } };
            // One that needed a code, or is gone from the list, still shows when it is in use.
            if (chosen is not null && !all.Any(b => Betas.Same(b.Name, chosen))) items.Add(new(chosen, () => AskBeta(g, chosen), Current: true));
            items.AddRange(all.Select(b => new MenuItem(b.Name, () => AskBeta(g, b.Name), Current: Betas.Same(b.Name, chosen)) { Help = Describe(b) }));
            items.Add(new("Enter access code in Steam", () => ShowProperties(g, "Betas is on the left. Enter the code there.")) { Icon = MenuIcons.About, Help = "For private betas. Steam's own window opens." });
            return items;
        }, "Betas", new MenuCard(g.Title, $"Current version: {Chosen(id) ?? Betas.None}", Shelf!.Pictures.Load(g.Cover, 300)));
    }

    internal static string? Describe(Beta b)
    {
        var when = b.Updated is { } u ? $"Updated {u:d MMMM yyyy}" : null;
        return b.About is null ? when : when is null ? b.About : $"{b.About}  ·  {when}";
    }

    private void Say(string title, string text) => _host.Open(new MessageScreen(title, text, ("OK", _host.CloseScreen)));

    /// <summary>Why the version can't be changed at this moment, or null.</summary>
    internal static string? Busy(ShelfGame g, bool runs) =>
        runs || g.Running ? "Close the game first." : g.Coming || g.State == GameState.Update && g.Share is not null ? "Steam is updating the game. Try again when it's done." : null;

    private void AskBeta(ShelfGame g, string? beta)
    {
        var id = IdOf(g);
        if (Betas.Same(beta, Chosen(id))) return;
        if (Refused(g)) return;
        var to = beta ?? Betas.None;
        var warning = "Steam downloads the other version, which can be large. Saved games may not work in both versions.";
        if (Switcher.Ready)
            _host.Open(new MessageScreen(beta is null ? $"Switch {g.Title} back to the normal version?" : $"Switch {g.Title} to {beta}?", warning, ("Cancel", _host.CloseScreen), ("Switch", () => { _host.CloseScreen(); _ = Switch(g, beta); })));
        else
            _host.Open(new MessageScreen(beta is null ? $"Switch {g.Title} back to the normal version?" : $"Switch {g.Title} to {beta}?", $"{warning}\n\nYou make the change in Steam's own window: select Betas, then {to}.",
                ("Cancel", _host.CloseScreen), ("Open Steam", () => { _host.CloseScreen(); InSteam(g, beta); })));
    }

    private bool Refused(ShelfGame g)
    {
        var now = Shelf!.Of(g.Id) ?? g;
        if (Busy(now, _steam.Runs(IdOf(g))) is not { } why) return false;
        Say($"Can't switch {g.Title} now", why);
        return true;
    }

    private void ShowProperties(ShelfGame g, string words)
    {
        _host.Tell(g.Title, words, MenuIcons.About);
        Shelf!.Visit("Steam", g, () => _steam.Properties(IdOf(g)), () => false, () => _ = Look(), SteamClient.Programs);
    }

    /// <summary>The choice is made in Steam's window. VibeCast comes back by itself when Steam has written it down.</summary>
    private void InSteam(ShelfGame g, string? beta)
    {
        var id = IdOf(g);
        bool Done() { Look2(); return Betas.Same(Chosen(id), beta); }
        Shelf!.Visit("Steam", g, () => _steam.Properties(id), Done, () => { if (Betas.Same(Chosen(id), beta)) TellSwitched(g, beta); _ = Look(); }, SteamClient.Programs);
    }

    private void TellSwitched(ShelfGame g, string? beta) => _host.Tell(g.Title, beta is null ? "Switched back to the normal version" : $"Switched to {beta}", MenuIcons.Check);

    private async Task Switch(ShelfGame g, string? beta)
    {
        if (_switching) return;
        _switching = true;
        var id = IdOf(g);
        SwitchAnswer answer;
        try
        {
            _host.Tell(g.Title, $"Asking Steam to switch to {beta ?? "the normal version"}", MenuIcons.Update);
            if (!await SteamIsUp()) answer = new(false, null, "nobody is signed in to Steam");
            else if (Refused(g)) return; // It was started, or an update began, while Steam came up.
            else
            {
                answer = await Task.Run(() => Switcher.Switch(id, beta));
                // Steam's yes alone is no success: the version has to be the one that is chosen.
                for (var i = 0; answer.Taken && !Is(answer) && i < 20; i++) { await Look(); if (!Is(answer)) await Task.Delay(500); }
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException) { answer = new(false, null, e.Message); }
        finally { _switching = false; }
        await Look();
        if (Is(answer))
        {
            TellSwitched(g, beta);
            // Steam may only have noted that there is something to load.
            if (Shelf!.Of(g.Id) is { State: GameState.Update, Share: null } now) _ = Fetch(now);
            return;
        }
        _host.Log($"{g.Title} was not switched to {beta ?? Betas.Public}: {answer.Why ?? "Steam said yes, but the version is still the same"}");
        _host.Open(new MessageScreen($"Couldn't switch {g.Title}", $"You can do it in Steam's own window: select Betas, then {beta ?? Betas.None}.", ("Open Steam", () => { _host.CloseScreen(); InSteam(g, beta); }), ("Cancel", _host.CloseScreen)));

        bool Is(SwitchAnswer a) => a.Taken && (a.Now is { } said && Betas.Same(said, beta) || Betas.Same(Chosen(id), beta));
    }

    /// <summary>Steam runs with somebody signed in. It is started for that when it has to be.</summary>
    private async Task<bool> SteamIsUp()
    {
        if (_steam is { Up: true, SignedIn: true }) return true;
        if (!_steam.Up) _steam.StartQuietly();
        for (var begun = Environment.TickCount64; Environment.TickCount64 - begun < SteamLaunch.SignInMs;)
        {
            await Task.Delay(500);
            if (_steam is not { Up: true, SignedIn: true }) continue;
            await Task.Delay(1500); // Right after signing in it is still busy with the library.
            return true;
        }
        return false;
    }
}
