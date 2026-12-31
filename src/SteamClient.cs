using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VibeCast.Steam;

/// <summary>A folder that Steam installs games into, by the number that Steam gives it.</summary>
internal sealed record SteamDrive(int Index, string Path)
{
    public string Apps => System.IO.Path.Combine(Path, "steamapps");
    public long Free { get { try { return new DriveInfo(System.IO.Path.GetPathRoot(Path)!).AvailableFreeSpace; } catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return 0; } } }
}

/// <summary>
/// The Steam client on this PC. It does everything: it is signed in, starts the games and downloads them. This only asks it to, the way a
/// shortcut on the desktop does. With VIBECAST_STEAM another folder stands in for Steam's, and what would be asked is only written down there.
/// </summary>
internal sealed class SteamClient
{
    private const string Key = @"Software\Valve\Steam";
    private readonly bool _pretend, _mute;

    public string? Folder { get; }
    /// <summary>Another folder stands in for Steam's.</summary>
    public bool Pretends => _pretend;

    public SteamClient(string? standIn = null)
    {
        standIn ??= Environment.GetEnvironmentVariable("VIBECAST_STEAM") is { Length: > 0 } s ? s : null;
        // With VIBECAST_STEAM_MUTE the real library is shown, but nothing is asked of Steam.
        (_pretend, _mute) = (standIn is not null, Environment.GetEnvironmentVariable("VIBECAST_STEAM_MUTE") is { Length: > 0 });
        var folder = standIn ?? (Read("SteamPath") as string)?.Replace('/', '\\');
        Folder = folder is not null && Directory.Exists(folder) ? System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(folder)) : null;
    }

    private static object? Read(string name, string under = "")
    {
        using var k = Registry.CurrentUser.OpenSubKey(Key + under);
        return k?.GetValue(name);
    }

    /// <summary>The number of the account that is signed in, or was last. It is the name of its folder in userdata.</summary>
    public uint Account
    {
        get
        {
            if (!_pretend && Read("ActiveUser", @"\ActiveProcess") is int and not 0 and var active) return (uint)active;
            try
            {
                var users = Kv.Parse(SteamFiles.Text(System.IO.Path.Combine(Folder!, "config", "loginusers.vdf")))["users"]?.All ?? [];
                return (uint)(ulong.Parse(users.OrderByDescending(u => u.Value.Number("timestamp")).First().Key) & 0xFFFFFFFF);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException) { return 0; }
        }
    }

    /// <summary>The program runs.</summary>
    public bool Up
    {
        get
        {
            if (_pretend) return State != "off";
            var all = Process.GetProcessesByName("steam");
            foreach (var p in all) p.Dispose();
            return all.Length > 0;
        }
    }

    /// <summary>Somebody is signed in. Only means something while it runs.</summary>
    public bool SignedIn => _pretend ? State == "" : Read("ActiveUser", @"\ActiveProcess") is int and not 0;

    /// <summary>It can sign in by itself, without asking for a password.</summary>
    public bool Remembers
    {
        get
        {
            try { return (Kv.Parse(SteamFiles.Text(System.IO.Path.Combine(Folder!, "config", "loginusers.vdf")))["users"]?.All ?? []).Any(u => u.Value.Number("RememberPassword") == 1); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>For tests: "off", "login" for nobody signed in, or nothing when all is well.</summary>
    private string State { get { var f = System.IO.Path.Combine(Folder!, "client.txt"); return File.Exists(f) ? File.ReadAllText(f).Trim() : ""; } }

    /// <summary>The names of its processes.</summary>
    public static readonly string[] Programs = ["steam", "steamwebhelper"];

    public List<SteamDrive> Drives()
    {
        try
        {
            var all = Kv.Parse(SteamFiles.Text(System.IO.Path.Combine(Folder!, "steamapps", "libraryfolders.vdf")))["libraryfolders"]?.All ?? [];
            var found = all.Where(d => int.TryParse(d.Key, out _)).Select(d => new SteamDrive(int.Parse(d.Key), d.Value.Text("path") ?? d.Value.Value ?? "")).Where(d => d.Path != "" && Directory.Exists(d.Apps)).ToList();
            if (found.Count > 0) return found;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return [new(0, Folder!)];
    }

    public bool Runs(uint app)
    {
        if (_pretend) return File.Exists(System.IO.Path.Combine(Folder!, "running.txt")) && File.ReadAllText(System.IO.Path.Combine(Folder!, "running.txt")).Trim() == app.ToString();
        return Read("RunningAppID") is int now && now == (int)app || Read("Running", $@"\Apps\{app}") is 1;
    }

    /// <summary>The number of the game that runs now, or 0.</summary>
    public uint Running
    {
        get
        {
            if (!_pretend) return Up && Read("RunningAppID") is int now ? (uint)now : 0;
            var f = System.IO.Path.Combine(Folder!, "running.txt");
            return File.Exists(f) && uint.TryParse(File.ReadAllText(f).Trim(), out var id) ? id : 0;
        }
    }

    // ---- What it is asked to do ----

    /// <summary>Starts Steam without its window. It signs in by itself when it may.</summary>
    public void StartQuietly() => Order("-silent");
    /// <summary>Has Steam check the files of a game and load what is missing or old.</summary>
    public void Check(uint app) => Open($"steam://validate/{app}");

    public void Play(uint app) => Open($"steam://rungameid/{app}");

    /// <summary>Lets Steam install a game without a question. It may still ask, such as about terms.</summary>
    public void Install(uint app, int drive) => Order($"-silent +app_install {app} {drive}");
    /// <summary>Steam's own window with the properties of a game. Betas is one of its pages.</summary>
    public void Properties(uint app) => Open($"steam://gameproperties/{app}");
    public void Uninstall(uint app) => Order($"-silent +app_uninstall {app}");

    /// <summary>One of the places inside Steam, such as steam://open/downloads.</summary>
    public void Open(string place)
    {
        if (Pretend(place)) return;
        using var _ = Process.Start(new ProcessStartInfo(place) { UseShellExecute = true });
    }

    private void Order(string words)
    {
        if (Pretend(words)) return;
        using var _ = Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Folder!, "steam.exe"), words) { UseShellExecute = false, WorkingDirectory = Folder! });
    }

    private bool Pretend(string words)
    {
        if (_pretend) File.AppendAllText(System.IO.Path.Combine(Folder!, "asked.txt"), words + "\n");
        return _pretend || _mute;
    }
}

/// <summary>
/// How far a download is. Steam writes the numbers into the game's manifest only now and then. Between that, its log says how fast it is, and the
/// files that it fills show how much of them is there.
/// </summary>
internal sealed partial class Downloads(string folder)
{
    private readonly LogTail _log = new(Path.Combine(folder, "logs", "content_log.txt"), 2 << 20);
    private readonly Dictionary<uint, (long All, long Sparse)> _laid = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, string> _states = []; // Also asked by the pages.
    private (double Rate, DateTime When) _speed;

    [GeneratedRegex(@"^\[(?<when>[\d\-: ]{19})\] (?:Current download rate: (?<rate>[\d.]+) Mbps|AppID (?<of>\d+) state changed : (?<state>[^(\r]*)|AppID (?<app>\d+) preallocated \d+ files \((?<all>\d+) MB(?:, (?<sparse>\d+) MB as sparse files)?\))")]
    private static partial Regex Said();

    /// <summary>Reads what was added to the log.</summary>
    public void Read() { foreach (var line in _log.Read()) Hear(line); }

    internal void Hear(string line)
    {
        var m = Said().Match(line);
        if (!m.Success) return;
        if (m.Groups["rate"].Success)
        {
            if (DateTime.TryParse(m.Groups["when"].Value, System.Globalization.CultureInfo.InvariantCulture, out var when)) _speed = (double.Parse(m.Groups["rate"].Value, System.Globalization.CultureInfo.InvariantCulture) / 8, when);
        }
        else if (m.Groups["of"].Success) _states[uint.Parse(m.Groups["of"].Value)] = m.Groups["state"].Value;
        else _laid[uint.Parse(m.Groups["app"].Value)] = (long.Parse(m.Groups["all"].Value) << 20, m.Groups["sparse"].Success ? long.Parse(m.Groups["sparse"].Value) << 20 : 0);
    }

    /// <summary>Steam's words for how it is with a game, such as "Update Required,Update Queued,Update Running,". Null when it hasn't said anything lately.</summary>
    public string? State(uint app) => _states.GetValueOrDefault(app);

    /// <summary>Megabytes in a second, or 0 when it isn't known.</summary>
    public double Speed(DateTime now) => (now - _speed.When).TotalSeconds is > -5 and < 100 ? _speed.Rate : 0;

    /// <summary>From 0 to 1, or null when nothing says it.</summary>
    public double? Share(uint app, Kv manifest, string apps)
    {
        double? share = null;
        if (manifest.Number("BytesToDownload") is > 0 and var all) share = (double)manifest.Number("BytesDownloaded") / all;
        // Large files are laid out empty first and take up room only where they are filled.
        if (_laid.TryGetValue(app, out var laid) && laid.Sparse > laid.All / 2 && Filled(Path.Combine(apps, "downloading", app.ToString())) is { } here)
            share = Math.Max(share ?? 0, (double)Math.Max(0, here - (laid.All - laid.Sparse)) / laid.Sparse);
        return share is { } s ? Math.Clamp(s, 0, 1) : null;
    }

    private static long? Filled(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return null;
            long sum = 0;
            foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                var low = GetCompressedFileSizeW(f.FullName, out var high);
                if (low != uint.MaxValue || Marshal.GetLastWin32Error() == 0) sum += (long)high << 32 | low;
            }
            return sum;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint GetCompressedFileSizeW(string file, out uint high);
}
