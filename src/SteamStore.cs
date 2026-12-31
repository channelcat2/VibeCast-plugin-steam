using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using VibeCast.Shelf;

namespace VibeCast.Steam;

/// <summary>What is remembered from one time to the next.</summary>
internal sealed class SteamSettings
{
    public string Filter { get; set; } = "";
    /// <summary>What was played from here and Steam has not counted yet, by the number of the game.</summary>
    public Dictionary<uint, Session> Sessions { get; set; } = [];
    public sealed record Session(int Before, int Minutes, DateTime Ended);

    private string? _file;

    public static SteamSettings Load(string folder, Action<string> log)
    {
        var file = Path.Combine(folder, "settings.json");
        SteamSettings? s = null;
        try { if (File.Exists(file)) s = JsonSerializer.Deserialize<SteamSettings>(File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { log($"settings.json can't be read: {e.Message}"); }
        s ??= new();
        s._file = file;
        return s;
    }

    public void Save()
    {
        if (_file is null) return;
        try { File.WriteAllText(_file + ".new", JsonSerializer.Serialize(this)); File.Move(_file + ".new", _file, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>The library of the account in the Steam client.</summary>
internal sealed partial class SteamStore : IGameStore, IDisposable
{
    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 8 << 20 };
    private const string Art = "https://shared.steamstatic.com/store_item_assets/steam/apps/";

    /// <summary>What doesn't change while somebody plays: the names and pictures.</summary>
    internal sealed record Known(ShelfGame Game, long Needs, bool Listed, bool Mine) { public IReadOnlyList<Beta> Betas { get; init; } = []; }

    private readonly IPluginHost _host;
    private readonly SteamClient _steam;
    private readonly SteamSettings _settings;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<uint, long> _asked = []; // Installs that Steam was asked for, and when. On the interface thread.
    private readonly Downloads? _downloads;
    private int _watchers;
    private bool _looking, _again, _whole = true, _woken;
    private long _upSince = -1;
    // Only the one look at a time touches these.
    private Dictionary<uint, Known> _known = [];
    private HashSet<uint> _seen = []; // Also what is no game.
    private string _knownFrom = "", _playedFrom = "", _progressFrom = "";
    private Dictionary<uint, (int Minutes, DateTime? When)> _played = [];
    private Dictionary<uint, (int, int)> _progress = [];
    private readonly Dictionary<string, (DateTime When, Kv State)> _manifests = [];
    private Dictionary<uint, (Kv State, SteamDrive Drive)> _here = [];
    private uint _runs;
    private volatile bool _listens; // Steam was asked to look after a game that seemed complete.

    public Shelf.Shelf? Shelf { get; set; }
    public string Name => "Steam";
    public IReadOnlyList<ShelfGame> Games { get; private set; } = [];
    public bool Looked { get; private set; }
    public (string Title, string Detail)? Problem { get; private set; }
    public GameAction? Remedy { get; private set; }
    public string? Notice { get; private set; }
    public event Action? Changed;

    public SteamStore(IPluginHost host, SteamClient steam, SteamSettings settings)
    {
        (_host, _steam, _settings) = (host, steam, settings);
        if (steam.Folder is { } f) _downloads = new Downloads(f);
        else (Looked, Problem) = (true, ("Steam isn't on this PC", "Install Steam and sign in to see your games here."));
        _tick.Tick += (_, _) =>
        {
            // While a game has the screen, its PC is left in peace.
            if (_host.Window.WindowState != WindowState.Minimized && Shelf?.Away != true) _ = Look();
        };
    }

    public void Watch(bool on)
    {
        _watchers += on ? 1 : -1;
        if (_watchers <= 0) { _tick.Stop(); return; }
        if (!on || _steam.Folder is null) return;
        _whole = true;
        // With Steam ready in the background, games start at once and downloads go on. It is not started when it would ask for a password.
        if (!_tick.IsEnabled && !_woken) { _woken = true; _ = Task.Run(Wake); }
        _tick.Start();
        _ = Look();
    }

    private void Wake()
    {
        try { if (!_steam.Up && _steam.Remembers) _steam.StartQuietly(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { _host.Log($"Couldn't start Steam: {e.Message}"); }
    }

    public void Dispose() => _tick.Stop();

    private static uint IdOf(ShelfGame g) => uint.Parse(g.Id);

    // ---- Looking ----

    /// <summary>Looks at what changed. Everything is read on another thread, and the page hears of it only when something is different.</summary>
    public async Task Look()
    {
        if (_looking) { _again = true; return; }
        _looking = true;
        try
        {
            do
            {
                _again = false;
                var (whole, sessions, asked) = (_whole, new Dictionary<uint, SteamSettings.Session>(_settings.Sessions), _asked.Keys.ToHashSet());
                _whole = false;
                var before = Games;
                var ((games, problem), notice) = await Task.Run(() => (Read(whole, sessions, asked, before), Say()));
                foreach (var id in _asked.Keys.ToList()) if (_here.ContainsKey(id) || Environment.TickCount64 - _asked[id] > 180_000) { _asked.Remove(id); _again = true; }
                var first = !Looked;
                (Looked, Problem) = (true, games.Count == 0 ? problem : null);
                if (problem is { } p && first) _host.Log($"{p.Title}: {p.Detail}");
                Remedy = Problem is null ? null : new("Open Steam", MenuIcons.Home, () => Shelf!.Visit("Steam", new ShelfGame("0", "Steam"), () => _steam.Open("steam://open/main"), () => false, () => { _whole = true; _ = Look(); }, SteamClient.Programs));
                if (!first && games.Count == before.Count && games.Zip(before).All(p => ReferenceEquals(p.First, p.Second)) && notice == Notice) continue;
                (Games, Notice) = (games, notice);
                Changed?.Invoke();
            }
            while (_again);
        }
        catch (Exception e) { _host.Log($"the library can't be read: {e}"); (Looked, Problem) = (true, ("Your games can't be read", e.Message)); Changed?.Invoke(); }
        finally { _looking = false; }
    }

    /// <summary>How it is with Steam, unless all is well. On another thread.</summary>
    private string? Say()
    {
        if (!_steam.Up) { _upSince = -1; return "Steam is not running. It starts automatically with your first game."; }
        if (_steam.SignedIn) return null;
        if (_upSince < 0) _upSince = Environment.TickCount64;
        return _steam.Remembers && Environment.TickCount64 - _upSince < SteamLaunch.SignInMs ? "Steam is starting" : "Not signed in to Steam";
    }

    private static string Stamp(params IEnumerable<string> files) => string.Join('|', files.Select(f => File.Exists(f) ? File.GetLastWriteTimeUtc(f).Ticks.ToString() : "-"));

    private (List<ShelfGame> Games, (string Title, string Detail)? Problem) Read(bool whole, Dictionary<uint, SteamSettings.Session> sessions, HashSet<uint> asked, IReadOnlyList<ShelfGame> before)
    {
        var folder = _steam.Folder!;
        (string Title, string Detail)? problem = null;
        Installed();
        if (whole || _here.Keys.Any(id => !_seen.Contains(id)))
        {
            var cache = Path.Combine(folder, "appcache");
            var shards = Path.Combine(cache, "appinfo");
            string[] from = [Path.Combine(cache, "packageinfo.vdf"), .. Directory.Exists(shards) ? Directory.GetFiles(shards, "*.vdf").Order().ToArray() : [Path.Combine(cache, "appinfo.vdf")]];
            if (Stamp(from) is var stamp && stamp != _knownFrom || _here.Keys.Any(id => !_seen.Contains(id)))
            {
                try { _known = Learn(cache); _knownFrom = stamp; }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or AggregateException)
                {
                    problem = ("Your games can't be read", "Steam's game list is missing or in an unsupported format. Open Steam and sign in.");
                    _host.Log($"the list of games can't be read: {e.GetBaseException()}");
                }
            }
            var user = Path.Combine(folder, "userdata", _steam.Account.ToString(), "config");
            Try(Path.Combine(user, "localconfig.vdf"), ref _playedFrom, f => _played = Played(Kv.Parse(SteamFiles.Text(f))));
            Try(Path.Combine(user, "librarycache", "achievement_progress.json"), ref _progressFrom, f => _progress = SteamFiles.Progress(SteamFiles.Text(f)));
        }
        if (_listens || _here.Values.Any(h => Loading(h.State))) _downloads!.Read();
        _runs = _steam.Running;
        var old = before.ToDictionary(g => g.Id);
        var games = new List<ShelfGame>(_known.Count);
        foreach (var (id, k) in _known)
        {
            var here = _here.TryGetValue(id, out var h);
            if (!here && !(k.Mine && k.Listed)) continue;
            var g = Now(id, k, here ? h.State : null, here ? h.Drive : null, sessions.GetValueOrDefault(id), asked.Contains(id));
            // The same object as before when nothing is different, so that nothing is painted again.
            games.Add(old.TryGetValue(g.Id, out var was) && Same(was, g) ? was : g);
        }
        games.Sort((a, b) => a.Letter == '#' != (b.Letter == '#') ? a.Letter == '#' ? -1 : 1 : string.Compare(a.SortTitle, b.SortTitle, StringComparison.CurrentCultureIgnoreCase));
        return (games, problem);
    }

    private static bool Same(ShelfGame a, ShelfGame b) => a.State == b.State && a.Share == b.Share && a.Detail == b.Detail && a.Minutes == b.Minutes && a.Played == b.Played && a.Size == b.Size && a.Achievements == b.Achievements && a.Running == b.Running
        && Pieces.LooksSame(a, b);

    private void Try(string file, ref string from, Action<string> read)
    {
        var stamp = Stamp([file]);
        if (stamp == from || stamp == "-") return;
        try { read(file); from = stamp; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException or FormatException) { _host.Log($"{Path.GetFileName(file)} can't be read: {e.Message}"); }
    }

    /// <summary>Reads the manifests that are new or different.</summary>
    private void Installed()
    {
        var here = new Dictionary<uint, (Kv, SteamDrive)>();
        foreach (var d in _steam.Drives())
        {
            if (!Directory.Exists(d.Apps)) continue;
            foreach (var f in new DirectoryInfo(d.Apps).EnumerateFiles("appmanifest_*.acf"))
            {
                if (!_manifests.TryGetValue(f.FullName, out var m) || m.When != f.LastWriteTimeUtc)
                {
                    try { m = (f.LastWriteTimeUtc, Kv.Parse(SteamFiles.Text(f.FullName))["AppState"] ?? Kv.List()); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (m.State is null) continue; }
                    _manifests[f.FullName] = m;
                }
                if (m.State.Number("appid") is > 0 and var id) here[(uint)id] = (m.State, d);
            }
        }
        _here = here;
    }

    // ---- What Steam writes, and what it means ----

    private const long UpdateNeeded = 2, Installed_ = 4, Paused = 512, Started = 1024;
    private static bool Loading(Kv state) => (state.Number("StateFlags") & (Installed_ | UpdateNeeded)) != Installed_;

    private ShelfGame Now(uint id, Known k, Kv? state, SteamDrive? drive, SteamSettings.Session? session, bool asked)
    {
        var (minutes, when) = _played.GetValueOrDefault(id);
        if (session is not null && minutes <= session.Before) (minutes, when) = (session.Before + session.Minutes, session.Ended);
        var g = k.Game with { Minutes = minutes, Played = when, Achievements = _progress.GetValueOrDefault(id), Size = k.Needs };
        if (state is null) return asked ? g with { State = GameState.Queued, Detail = "asking Steam" } : g;
        g = g with { Size = state.Number("SizeOnDisk") is > 0 and var size ? size : k.Needs, Running = _runs == id };
        if (Betas.Chosen(state) is { } beta) g = g with { Facts = [.. g.Facts, $"Beta: {beta}"] };
        var flags = state.Number("StateFlags");
        if (!Loading(state)) return g with { State = GameState.Ready };
        // The manifest doesn't say whether it is its turn. The log does.
        var (whole, started, said) = ((flags & Installed_) != 0, (flags & Started) != 0, _downloads!.State(id));
        var paused = said?.Contains("Paused") ?? (flags & Paused) != 0;
        var moving = !paused && (said?.Contains("Update Running") ?? started);
        var share = started || moving ? _downloads.Share(id, state, drive!.Apps) : null;
        if (share is { } s) share = Math.Floor(s * 1000) / 1000;
        var total = state.Number("BytesToDownload");
        var speed = moving ? _downloads.Speed(DateTime.Now) : 0;
        var words = new List<string>();
        if (share is { } part && total > 0) words.Add($"{Pieces.Bytes(part * total)} of {Pieces.Bytes(total)}");
        if (speed >= 0.1) words.Add($"{speed:0.#} MB/s");
        if (whole) return g with { State = GameState.Update, Share = moving ? share ?? 0 : null, Detail = moving && words.Count > 0 ? string.Join(", ", words) : paused ? "paused" : null };
        return g with { State = paused ? GameState.Paused : moving ? GameState.Installing : GameState.Queued, Share = share, Detail = words.Count > 0 ? string.Join(", ", words) : null };
    }

    internal static Dictionary<uint, (int, DateTime?)> Played(Kv config)
    {
        var all = new Dictionary<uint, (int, DateTime?)>();
        foreach (var (name, app) in config["UserLocalConfigStore", "Software", "Valve", "Steam", "apps"]?.All ?? [])
        {
            if (!uint.TryParse(name, out var id)) continue;
            var (minutes, when) = ((int)app.Number("Playtime"), app.Number("LastPlayed"));
            // Before it kept the day, it wrote the second day of 1970.
            if (minutes > 0 || when > 86400) all[id] = (minutes, when > 86400 ? DateTimeOffset.FromUnixTimeSeconds(when).LocalDateTime : null);
        }
        return all;
    }

    private Dictionary<uint, Known> Learn(string cache)
    {
        var mine = SteamFiles.Owned(SteamFiles.Bytes(Path.Combine(cache, "packageinfo.vdf")));
        var here = _here;
        var (all, seen) = (new Dictionary<uint, Known>(), new HashSet<uint>());
        foreach (var (id, info) in SteamFiles.Apps(cache, id => mine.Contains(id) || here.ContainsKey(id)))
        {
            seen.Add(id);
            if (Describe(id, info, Path.Combine(cache, "librarycache"), mine.Contains(id)) is { } k) all[id] = k;
        }
        // Something new that Steam has said nothing about yet.
        foreach (var (id, h) in here)
            if (seen.Add(id)) all[id] = new(new(id.ToString(), h.State.Text("name") ?? $"Game {id}"), 0, false, mine.Contains(id));
        _seen = seen;
        return all;
    }

    /// <summary>Null for what is no game.</summary>
    internal static Known? Describe(uint id, Kv info, string pictures, bool mine)
    {
        var c = info["common"];
        var type = c?.Text("type")?.ToLowerInvariant();
        if (c is null || type is not ("game" or "demo" or "beta") || id == 480) return null;
        var title = Tidy(c.Text("name") ?? "");
        var web = $"{Art}{id}/";
        string? Asset(string kind, string size) => (c["library_assets_full", kind, size, "english"] ?? c["library_assets_full", kind, size]?.All.Select(a => a.Value).FirstOrDefault())?.Value is { } a ? web + a : null;
        var own = Path.Combine(pictures, id.ToString());
        var files = Directory.Exists(own) ? new DirectoryInfo(own).EnumerateFiles("*.*", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTimeUtc).ToList() : [];
        string? File_(params string[] names) => names.SelectMany(n => files.Where(f => f.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault()?.FullName;
        static string[] Some(params string?[] all) => [.. all.OfType<string>().Distinct()];
        var facts = new List<string>();
        var released = c.Number("original_release_date") is > 0 and var first ? first : c.Number("steam_release_date");
        if (released > 0) facts.Add(DateTimeOffset.FromUnixTimeSeconds(released).Year.ToString());
        if ((c["associations"]?.All ?? []).Select(a => a.Value).FirstOrDefault(a => a.Text("type") == "developer")?.Text("name") is { Length: > 0 and < 40 } maker) facts.Add(maker);
        if (c.Number("review_percentage") is > 0 and var liked) facts.Add($"{liked} % like it");
        if (type != "game") facts.Add(type == "demo" ? "Demo" : "Beta");
        var has = c["category"];
        var systems = c.Text("oslist") ?? "";
        return new(new(id.ToString(), title)
        {
            Cover = Some(File_("library_600x900.jpg", "library_capsule.jpg"), Asset("library_capsule", "image2x"), Asset("library_capsule", "image"), $"{web}library_600x900.jpg", File_("library_header.jpg", "header.jpg"), $"{web}header.jpg"),
            Hero = Some(File_("library_hero.jpg"), Asset("library_hero", "image2x"), Asset("library_hero", "image"), $"{web}library_hero.jpg"),
            Logo = Some(File_("logo.png"), Asset("library_logo", "image2x"), Asset("library_logo", "image")),
            Pad = has?["category_28"] is not null || c.Text("controller_support") == "full" ? PadUse.Full : has?["category_18"] is not null || c.Text("controller_support") == "partial" ? PadUse.Partly : has is null ? PadUse.Unknown : PadUse.None,
            Facts = facts, Liked = (int)c.Number("review_percentage"),
        }, Needs(info["depots"]), type == "game" && title != "" && (systems == "" || systems.Contains("windows")) && c.Text("ReleaseState") is not ("unavailable" or "prerelease"), mine) { Betas = Betas.Of(info) };
    }

    private static string Tidy(string s) => s.Replace("™", "").Replace("®", "").Replace("©", "").Replace("  ", " ").Trim();

    /// <summary>What the parts for Windows in English take up on the disk.</summary>
    internal static long Needs(Kv? depots)
    {
        long sum = 0;
        foreach (var (name, d) in depots?.All ?? [])
        {
            if (!uint.TryParse(name, out _) || d.Children is null || d["dlcappid"] is not null || d.Number("sharedinstall") != 0 || d.Number("optionaldlc") != 0) continue;
            if (d.Text("config", "oslist") is { Length: > 0 } os && !os.Contains("windows") || d.Text("config", "language") is { Length: > 0 } l && l != "english" || d.Text("config", "osarch") == "32" || d.Number("config", "lowviolence") != 0) continue;
            sum += d.Number("manifests", "public", "size");
        }
        return sum;
    }

    // ---- What can be done ----

    public IEnumerable<(string Name, IEnumerable<ShelfGame> Games)> Rows(IReadOnlyList<ShelfGame> games) =>
        [("Controller support, not played", games.Where(g => g.Pad == PadUse.Full && !g.Here && !g.Coming && g.Minutes == 0 && g.Played is null && g.Liked >= 80).OrderByDescending(g => g.Liked))];

    public IReadOnlyList<GameAction> Actions(ShelfGame g)
    {
        var id = IdOf(g);
        GameAction downloads = new("Show the download in Steam", MenuIcons.About, () => Visit(g, "steam://open/downloads"));
        if (g.State == GameState.Paused) return [new("Resume download", MenuIcons.Update, () => _ = Fetch(g)), downloads];
        if (g.Coming) return [downloads];
        if (!g.Here) return [new("Install", MenuIcons.Update, () => ChooseDrive(g)), new("Show in Steam", MenuIcons.About, () => Visit(g, $"steam://nav/games/details/{id}"))];
        if (g.Running) return [new("Return to game", MenuIcons.Play, () => Play(g))];
        if (g.State == GameState.Update)
            return [new(g.Share is null ? "Update and play" : "Play after update", MenuIcons.Play, () => Play(g)), g.Share is null ? new("Update now", MenuIcons.Update, () => _ = Fetch(g)) : downloads,
                .. BetaAction(g), new("Show in Steam", MenuIcons.About, () => Visit(g, $"steam://nav/games/details/{id}")), new("Uninstall", MenuIcons.Trash, () => AskUninstall(g))];
        return [new("Play", MenuIcons.Play, () => Play(g)), .. BetaAction(g), new("Show in Steam", MenuIcons.About, () => Visit(g, $"steam://nav/games/details/{id}")), new("Uninstall", MenuIcons.Trash, () => AskUninstall(g))];
    }

    private void Visit(ShelfGame g, string place) => Shelf!.Visit("Steam", g, () => _steam.Open(place), () => false, () => _ = Look(), SteamClient.Programs);

    private void Play(ShelfGame g)
    {
        var id = IdOf(g);
        var folder = _here.TryGetValue(id, out var h) && h.State.Text("installdir") is { Length: > 0 } dir ? Path.Combine(h.Drive.Apps, "common", dir) : null;
        var launch = new SteamLaunch(_steam, id, folder, () => Loading(id), new("Repair", MenuIcons.Reload, () => _ = Fetch(g)));
        Shelf!.Play(g, new(launch.Start, launch.Look, launch.Mine) { Client = "Steam", Programs = SteamClient.Programs, Tells = true, Ended = played =>
        {
            // Steam counts it as well, but writes that down only later.
            var before = _settings.Sessions.GetValueOrDefault(id) is { } s && _played.GetValueOrDefault(id).Minutes <= s.Before ? s : null;
            _settings.Sessions[id] = new(before?.Before ?? _played.GetValueOrDefault(id).Minutes, (before?.Minutes ?? 0) + (int)Math.Round(played.TotalMinutes), DateTime.Now);
            _settings.Save();
            _whole = true;
            _ = Look();
        } });
    }

    /// <summary>How far the update is that a game waits for before it starts. On another thread.</summary>
    private (double?, string?) Loading(uint id)
    {
        _host.Later(() => { if (!_tick.IsEnabled) _ = Look(); }); // Nobody else may be looking.
        return Games.FirstOrDefault(g => g.Id == id.ToString()) is { } g ? (g.Share, g.Detail) : default;
    }

    /// <summary>Loads an update, goes on with a download, or repairs a game: Steam looks what is missing and fetches it.</summary>
    private async Task Fetch(ShelfGame g)
    {
        var id = IdOf(g);
        bool Moves() => _here.TryGetValue(id, out var h) && (_downloads?.State(id)?.Contains("Update Running") == true || h.State.Number("StateFlags") == Installed_ && g.State != GameState.Ready);
        var stand = Covered();
        try { _steam.Check(id); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { stand.Uncover(); _host.Log($"Steam can't be asked: {e.Message}"); return; }
        _listens = true;
        var moves = await Quietly(Moves, stand) is null;
        _listens = false;
        _ = Look();
        if (moves) return;
        Visit(g, "steam://open/downloads");
    }

    private void ChooseDrive(ShelfGame g)
    {
        var drives = _steam.Drives();
        _host.ShowMenu(() => drives.Select(d => new MenuItem(drives.Count == 1 ? $"Install on {System.IO.Path.GetPathRoot(d.Path)}" : d.Path, () => _ = Install(g, d.Index))
            {
                Icon = MenuIcons.Update, Value = () => $"{Pieces.Bytes(d.Free)} free", Help = g.Size > d.Free ? "Not enough free space." : null,
            }), $"Install {g.Title}", new MenuCard(g.Title, g.Size > 0 ? $"Requires about {Pieces.Bytes(g.Size)}" : "", Shelf!.Pictures.Load(g.Cover, 300)));
    }

    private async Task Install(ShelfGame g, int drive)
    {
        var id = IdOf(g);
        _asked[id] = Environment.TickCount64;
        var stand = Covered();
        try { _steam.Install(id, drive); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { stand.Uncover(); _asked.Remove(id); _host.Open(new MessageScreen("Couldn't start Steam", e.Message, ("OK", _host.CloseScreen))); return; }
        _ = Look();
        bool Begun() => _here.ContainsKey(id);
        if (await Quietly(Begun, stand) is not { } inFront) { _ = Look(); return; }
        // It did not do it by itself, so it is asked in its own window.
        Shelf!.Visit("Steam", g, () => { if (inFront) _steam.Open($"steam://install/{id}"); }, () => { Look2(); return Begun(); }, () => { if (!Begun()) _asked.Remove(id); _ = Look(); }, SteamClient.Programs);
    }

    /// <summary>While Steam's window is in front nobody asks for the files, so this does.</summary>
    private void Look2() => _host.Later(() => _ = Look());

    /// <summary>VibeCast above all others, before Steam is asked for something. See <see cref="Stand.Cover"/>.</summary>
    private Stand Covered()
    {
        var stand = new Stand(_host);
        stand.Cover();
        return stand;
    }

    /// <summary>Waits until Steam has done what it was told to, with VibeCast above whatever Steam opens. Then null. Otherwise whether nothing of another program is in front.</summary>
    private async Task<bool?> Quietly(Func<bool> done, Stand stand)
    {
        try { return await Wait(done, stand); }
        finally { stand.Uncover(); }
    }

    private async Task<bool?> Wait(Func<bool> done, Stand stand)
    {
        var other = 0;
        for (var i = 0; i < 28; i++)
        {
            await Task.Delay(500);
            if (i % 2 == 1) _ = Look();
            if (done()) return null;
            stand.Keep();
            if (!Stand.Quiet && Stand.Front(_ => false, SteamClient.Programs).Whose == InFront.Other) { if (++other >= 3) return false; }
            else other = 0;
        }
        return true;
    }

    private void AskUninstall(ShelfGame g) => _host.Open(new MessageScreen($"Uninstall {g.Title}?", $"This frees {Pieces.Bytes(g.Size)}. You can install it again at any time. Some games only store saves on this PC, and these may be lost.",
        ("Cancel", _host.CloseScreen), ("Uninstall", () => { _host.CloseScreen(); _ = Uninstall(g); })));

    private async Task Uninstall(ShelfGame g)
    {
        var id = IdOf(g);
        var stand = Covered();
        try { _steam.Uninstall(id); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { _host.Log($"Couldn't start Steam: {e.Message}"); }
        bool Gone() => !_here.ContainsKey(id);
        if (await Quietly(Gone, stand) is not { } inFront) { _ = Look(); return; }
        Shelf!.Visit("Steam", g, () => { if (inFront) _steam.Open($"steam://uninstall/{id}"); }, () => { Look2(); return Gone(); }, () => _ = Look(), SteamClient.Programs);
    }

    // ---- More about one game ----

    public async Task<GameAbout?> About(ShelfGame g, CancellationToken ct)
    {
        var id = IdOf(g);
        var trophies = await Task.Run(() =>
        {
            var file = Path.Combine(_steam.Folder!, "userdata", _steam.Account.ToString(), "config", "librarycache", $"{id}.json");
            try { return File.Exists(file) ? SteamFiles.Won(SteamFiles.Text(file)) : []; }
            catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException) { return []; }
        }, ct);
        var (text, scenes) = await Shop(id, ct);
        return new(text, scenes, trophies);
    }

    /// <summary>The words and pictures of the shop, which anybody can see there. Kept for a month.</summary>
    private async Task<(string? Text, string[] Scenes)> Shop(uint id, CancellationToken ct)
    {
        var file = Path.Combine(_host.Data, "about", $"{id}.json");
        try
        {
            if (File.Exists(file) && File.GetLastWriteTimeUtc(file) > DateTime.UtcNow.AddDays(-30)) return Words(await File.ReadAllTextAsync(file, ct), id);
            var json = await Web.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={id}&l=english", ct);
            var said = Words(json, id);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, json, ct);
            return said;
        }
        catch (Exception e) when (e is IOException or HttpRequestException or JsonException or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException) { return (null, []); }
    }

    internal static (string? Text, string[] Scenes) Words(string json, uint id)
    {
        using var d = JsonDocument.Parse(json);
        if (!d.RootElement.TryGetProperty(id.ToString(), out var app) || !app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return (null, []);
        var text = data.TryGetProperty("short_description", out var t) ? System.Net.WebUtility.HtmlDecode(t.GetString() ?? "").Trim() : "";
        var scenes = data.TryGetProperty("screenshots", out var s) && s.ValueKind == JsonValueKind.Array ? s.EnumerateArray().Select(x => x.GetProperty("path_full").GetString() ?? "").Where(x => x.StartsWith("https://")).Take(8).ToArray() : [];
        return (text.Length > 0 ? text : null, scenes);
    }
}
