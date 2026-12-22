using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using VibeCast.Shelf;

namespace VibeCast.Steam;

/// <summary>What Steam adds to one of its logs. They are only read.</summary>
/// <param name="back">How much of what is there already counts too.</param>
internal sealed class LogTail(string file, long back = 0)
{
    private long _at = -1;

    /// <summary>From here on. What was written before is of no interest.</summary>
    public void Skip()
    {
        try { _at = File.Exists(file) ? new FileInfo(file).Length : 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _at = -1; }
    }

    /// <summary>The whole lines that came since the last time.</summary>
    public string[] Read()
    {
        try
        {
            // The length that the folder says lags behind while a file is open, so the file itself is asked.
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (_at < 0) _at = Math.Max(0, f.Length - back);
            if (_at > f.Length) _at = 0; // It began a new one.
            if (_at == f.Length) return [];
            f.Position = _at;
            var b = new byte[Math.Min(f.Length - _at, 4 << 20)];
            f.ReadExactly(b);
            var end = Array.LastIndexOf(b, (byte)'\n') + 1;
            _at += end;
            return Encoding.UTF8.GetString(b, 0, end).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}

/// <summary>
/// What Steam does with one game, from the moment it is asked to start it until the saved games are in the cloud again. Steam writes each step into
/// its logs: the updates it loads, what it waits for, why it gave up, and which programs belong to the game.
/// </summary>
internal sealed partial class LaunchLog(uint app)
{
    [GeneratedRegex(@"GameAction \[AppID (?<app>\d+), ActionID \d+\] : LaunchApp (?:changed task to (?<task>\w+) with ""(?<with>.*)""|waiting for user response to (?<asks>\w+) |(?<on>continues with user response)|failed with (?<failed>\w+) with ""(?<why>.*)"")")]
    private static partial Regex Action_();
    [GeneratedRegex(@"\] AppID (?<app>\d+) (?:adding PID (?<add>\d+) as a tracked process|no longer tracking PID (?<gone>\d+))")]
    private static partial Regex Process_();
    [GeneratedRegex(@"\[AppID (?<app>\d+)\] (?:Starting sync \((?<sync>[^)]*)\)|(?<done>Upload complete|Successfully synced|Eval complete)|(?<bad>Failed sync))")]
    private static partial Regex Cloud_();

    private readonly HashSet<int> _programs = [];
    public string? Task { get; private set; }
    /// <summary>What it waits for, such as "ShowEula".</summary>
    public string? Asks { get; private set; }
    public string? Failed { get; private set; }
    /// <summary>What it said about that, which is a file or nothing.</summary>
    public string Why { get; private set; } = "";
    /// <summary>It sends what the game saved to the cloud.</summary>
    public bool Saving { get; private set; }
    public bool NotSaved { get; private set; }
    public bool Heard { get; private set; }

    /// <summary>A program that Steam counts as this game, wherever its file is.</summary>
    public bool Has(int program) { lock (_programs) return _programs.Contains(program); }

    public void Console(string line)
    {
        if (!line.Contains("GameAction [") || Action_().Match(line) is not { Success: true } m || !Ours(m)) return;
        Heard = true;
        if (m.Groups["asks"].Success) Asks = m.Groups["asks"].Value;
        else if (m.Groups["on"].Success) Asks = null;
        else if (m.Groups["failed"].Success) (Failed, Why, Asks) = (m.Groups["failed"].Value, m.Groups["why"].Value, null);
        else
        {
            (Task, Asks) = (m.Groups["task"].Value, null);
            if (Task != "Failed") Failed = null; // A new try.
        }
    }

    public void Processes(string line)
    {
        if (Process_().Match(line) is not { Success: true } m || !Ours(m)) return;
        lock (_programs)
        {
            if (m.Groups["add"].Success) _programs.Add(int.Parse(m.Groups["add"].Value, CultureInfo.InvariantCulture));
            else _programs.Remove(int.Parse(m.Groups["gone"].Value, CultureInfo.InvariantCulture));
        }
    }

    public void Cloud(string line)
    {
        if (Cloud_().Match(line) is not { Success: true } m || !Ours(m)) return;
        if (m.Groups["sync"].Success) { if (m.Groups["sync"].Value.Contains("AC Exit")) (Saving, NotSaved) = (true, false); }
        else if (Saving) (Saving, NotSaved) = (false, m.Groups["bad"].Success);
    }

    private bool Ours(Match m) => m.Groups["app"].Value == app.ToString(CultureInfo.InvariantCulture);

    /// <summary>What Steam does now, in words for the screen.</summary>
    public string? Words => Task switch
    {
        "UpdatingAppInfo" or "CheckShaderDepotManifest" or "ConnectingToSteam" => "Steam looks whether it is up to date",
        "DownloadingDepots" => "Loading its update",
        "DownloadingWorkshop" => "Loading what belongs to it from the Workshop",
        "SynchronizingCloud" => "Fetching your saved games",
        "SynchronizingStats" or "SynchronizingControllerConfig" => "Fetching your achievements and controls",
        "RunningInstallScript" => "Setting it up on this PC",
        "ProcessingShaderCache" => "Preparing its graphics, so that it runs smoothly",
        "VerifyingFiles" => "Checking its files",
        "WaitingPrevProcess" => "Waiting until its last run has ended",
        null or "Failed" => null,
        _ => "Here it comes",
    };

    /// <summary>These may take minutes.</summary>
    public bool Loading => Task is "DownloadingDepots" or "DownloadingWorkshop" or "RunningInstallScript" or "ProcessingShaderCache" or "VerifyingFiles";

    /// <summary>What Steam wants to know, for somebody who has not seen its window yet.</summary>
    public string? Question => Asks switch
    {
        null => null,
        "ShowEula" => "The game has an agreement that you have to read and accept once.",
        "ShowLaunchOption" => "The game can be started in more than one way. Choose one.",
        "SynchronizingCloud" => "The saved games on this PC and in the Steam Cloud don't match, or the cloud can't be reached. Choose which ones to use.",
        "SynchronizingControllerConfig" => "The controller settings on this PC and in the Steam Cloud don't match.",
        "KickingOtherSession" => "Your account is playing on another PC. Going on here ends that.",
        "ShowCDKey" => "The game has a key that you may need to type in.",
        "RunningInstallScript" => "Something that belongs to the game could not be set up.",
        _ => "Steam wants to know something before the game starts.",
    };

    public string? Refusal => Failed is null ? null
        : MissingFile ? "Its program file is missing. Steam can check the files of the game and load what is missing."
        : $"Steam gave up with error {Failed.Split('_')[^1]}. Its own window says more.";
    public bool MissingFile => Failed is not null && Why.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !File.Exists(Why);
}

/// <summary>Brings one game up: Steam first when it isn't there, then the game. Look is called on another thread, one call at a time.</summary>
internal sealed class SteamLaunch(SteamClient steam, uint app, string? folder, Func<(double? Share, string? Words)> loading, GameAction repair)
{
    private readonly LaunchLog _log = new(app);
    private readonly LogTail _console = new(Path.Combine(steam.Folder!, "logs", "console_log.txt")), _processes = new(Path.Combine(steam.Folder!, "logs", "gameprocess_log.txt")),
        _cloud = new(Path.Combine(steam.Folder!, "logs", "cloud_log.txt")), _updates = new(Path.Combine(steam.Folder!, "logs", "bootstrap_log.txt"));
    private readonly string? _folder = folder is null ? null : Path.TrimEndingDirectorySeparator(folder) + "\\";
    private long _begun, _ready = -1;
    private bool _asked, _was;
    private string? _updating;

    public const int SignInMs = 25_000;

    public void Start()
    {
        foreach (var l in new[] { _console, _processes, _cloud, _updates }) l.Skip();
        _begun = Environment.TickCount64;
        if (steam.Runs(app)) { _asked = true; return; } // Somebody has started it already, so it is only shown.
        if (steam is { Up: true, SignedIn: true }) { Ask(); return; }
        if (!steam.Up) steam.StartQuietly();
    }

    private void Ask()
    {
        _asked = true;
        steam.Play(app);
    }

    /// <summary>A program of the game: one that Steam says is, or one from its folder.</summary>
    public bool Mine(int program) => _log.Has(program) || _folder is not null && Processes.FileOf(program)?.StartsWith(_folder, StringComparison.OrdinalIgnoreCase) == true;

    public RunNews Look()
    {
        foreach (var l in _console.Read()) _log.Console(l);
        foreach (var l in _processes.Read()) _log.Processes(l);
        foreach (var l in _cloud.Read()) _log.Cloud(l);
        if (!_asked) return Wait();
        var alive = steam.Runs(app);
        _was |= alive;
        if (_was && !alive) return new(false) { Saving = _log.Saving, Words = _log.Saving ? "Steam sends your saved games to the cloud." : null };
        var (share, words) = _log.Task is "DownloadingDepots" ? loading() : default;
        return new(alive)
        {
            Words = _log.Words is { } w ? words is null ? w : $"{w}, {words}" : null, Share = share, Loading = _log.Loading && !alive,
            Asks = alive ? null : _log.Question,
            Failed = alive ? null : _log.Refusal, Remedy = _log.MissingFile ? repair : null,
        };
    }

    /// <summary>Steam itself comes first. It may load a new version of itself, or want somebody to sign in.</summary>
    private RunNews Wait()
    {
        var now = Environment.TickCount64;
        foreach (var l in _updates.Read()) _updating = Updating(l) ?? (l.Contains("launching Steam") || l.Contains("Verification complete") ? null : _updating);
        if (steam is { Up: true, SignedIn: true })
        {
            if (_ready < 0) _ready = now;
            if (now - _ready >= 1500) Ask(); // Right after signing in it is still busy with the library.
            return new(false) { Words = "Steam is ready" };
        }
        _ready = -1;
        if (_updating is not null) { _begun = now; return new(false) { Words = _updating, Loading = true }; }
        if (steam.Up && (!steam.Remembers || now - _begun > SignInMs)) return new(false) { Asks = "Nobody is signed in to Steam on this PC, or it can't reach the internet. Sign in there once, and the game starts by itself.", Words = "Steam is starting" };
        return new(false) { Words = "Steam is starting", Loading = true };
    }

    internal static string? Updating(string line)
    {
        if (line.Contains("Extracting package") || line.Contains("Installing update")) return "Steam sets up a new version of itself";
        if (!line.Contains("Downloading update (")) return null;
        var n = Regex.Matches(line[line.IndexOf("Downloading update (", StringComparison.Ordinal)..], @"\d[\d,.]*").Select(m => double.Parse(Regex.Replace(m.Value, @"\D", ""), CultureInfo.InvariantCulture)).ToList();
        return "Steam loads a new version of itself" + (n.Count >= 2 && n[1] > 0 ? $", {Math.Floor(Math.Min(1, n[0] / n[1]) * 100):0} %" : "");
    }
}
