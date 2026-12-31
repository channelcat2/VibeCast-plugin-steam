using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace VibeCast.Steam;

/// <summary>What came of asking Steam for another version of a game.</summary>
/// <param name="Taken">Steam said yes. It may still have to load the version.</param>
/// <param name="Now">The version that Steam said is chosen after that. Null when it said nothing, and "public" for the normal one.</param>
/// <param name="Why">For the log, when it did not work.</param>
internal sealed record SwitchAnswer(bool Taken, string? Now = null, string? Why = null);

/// <summary>Asks Steam for another version of a game without its window.</summary>
internal interface IBetaSwitch
{
    /// <summary>It can be used here. Otherwise the choice is made in Steam's own window.</summary>
    bool Ready { get; }
    /// <param name="beta">Null for the normal version.</param>
    Task<SwitchAnswer> Switch(uint app, string? beta);
}

/// <summary>
/// Steam lets only a game itself choose its version, by ISteamApps.SetActiveBeta. So a small program of its own does it under the number of the game, and
/// ends at once. That program is not in this repository. Whether Steam goes along with that was never tried. Until it was, this is off, and neither the program nor
/// Valve's library is in the package.
/// </summary>
internal sealed class HelperSwitch(string plugin, string data) : IBetaSwitch
{
    public const int MostMs = 20_000;
    private readonly string _program = Path.Combine(plugin, "betas", "VibeCast.SteamBetas.exe");

    public bool Ready => Environment.GetEnvironmentVariable("VIBECAST_STEAM_BETAS") == "helper" && File.Exists(_program) && File.Exists(Path.Combine(plugin, "betas", "steam_api64.dll"));

    public async Task<SwitchAnswer> Switch(uint app, string? beta)
    {
        var number = app.ToString(CultureInfo.InvariantCulture);
        // Valve's library reads the number of the game from here.
        var folder = Path.Combine(data, "betas");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "steam_appid.txt"), number);
        var how = new ProcessStartInfo(_program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = folder, ArgumentList = { "set", beta ?? "" } };
        how.Environment["SteamAppId"] = how.Environment["SteamGameId"] = number;
        using var p = Process.Start(how) ?? throw new IOException("The program for betas did not start.");
        using var late = new CancellationTokenSource(MostMs);
        try
        {
            var said = await p.StandardOutput.ReadToEndAsync(late.Token);
            await p.WaitForExitAsync(late.Token);
            return Read(said);
        }
        catch (OperationCanceledException)
        {
            // While it runs, Steam counts the game as running.
            try { p.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return new(false, null, "Steam did not answer in time");
        }
    }

    /// <summary>What the program wrote: a line for each step, with tabs between the parts.</summary>
    internal static SwitchAnswer Read(string said)
    {
        var (taken, now, why) = (false, (string?)null, (string?)null);
        foreach (var line in said.Split('\n'))
        {
            var parts = line.TrimEnd('\r').Split('\t');
            switch (parts[0])
            {
                case "set" when parts.Length > 1: taken = parts[1] == "1"; break;
                case "now" when parts.Length > 1: now = parts[1] == "" ? Betas.Public : parts[1]; break;
                case "error" when parts.Length > 1: why = parts[1]; break;
            }
        }
        return why is null ? new(taken, now, taken ? null : "Steam refused") : new(false, now, why);
    }
}

/// <summary>For a folder that stands in for Steam's. betas.txt there says how it goes: "refuse", "silent" for a yes after which nothing happens, or nothing for all is well.</summary>
internal sealed class PretendSwitch(string folder) : IBetaSwitch
{
    public bool Ready => !File.Exists(Path.Combine(folder, "betas.txt")) || How != "window";
    private string How { get { var f = Path.Combine(folder, "betas.txt"); return File.Exists(f) ? File.ReadAllText(f).Trim() : ""; } }

    public Task<SwitchAnswer> Switch(uint app, string? beta)
    {
        File.AppendAllText(Path.Combine(folder, "asked.txt"), $"beta {app} {beta ?? Betas.Public}\n");
        return Task.FromResult(How switch { "refuse" => new SwitchAnswer(false, null, "Steam refused"), "silent" => new(true), _ => new SwitchAnswer(true, beta ?? Betas.Public) });
    }
}
