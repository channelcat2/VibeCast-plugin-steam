using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;

namespace VibeCast.Steam;

/// <summary>
/// Reads what the Steam client keeps on this PC: which games the account has, what they are called, which ones are installed, how long they were
/// played. So nothing has to be asked of Steam's servers, and no password or key is needed. Nothing is ever written there.
/// </summary>
internal static class SteamFiles
{
    /// <summary>Steam may be writing the same file at this moment.</summary>
    public static byte[] Bytes(string file)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var b = new byte[f.Length];
        f.ReadExactly(b);
        return b;
    }
    public static string Text(string file) => Encoding.UTF8.GetString(Bytes(file));

    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at, 4));

    // ---- What the account has ----

    /// <summary>The numbers of all apps in the packages of the account.</summary>
    public static HashSet<uint> Owned(byte[] b)
    {
        // The number of the package, a checksum, when it changed, since later versions a secret (which is skipped), and what is in it.
        var version = U32(b, 0) & 0xFF;
        if (U32(b, 0) >> 8 != 0x065655 || version is < 0x27 or > 0x28) throw new InvalidDataException($"packageinfo.vdf is of a kind that isn't known: {U32(b, 0):X8}");
        var all = new HashSet<uint>();
        for (var at = 8; at + 4 <= b.Length && U32(b, at) != uint.MaxValue;)
        {
            at += 4 + 20 + 4 + (version >= 0x28 ? 8 : 0);
            var package = Kv.Parse(b, ref at, b.Length, null);
            if (package.Children is { Count: 1 } one && one.Values.First().Children is not null) package = one.Values.First();
            if (package.Number("status") != 0) continue; // Withdrawn, or not to be had any more.
            foreach (var (_, app) in package["appids"]?.All ?? []) if (uint.TryParse(app.Value, out var id)) all.Add(id);
        }
        return all;
    }

    // ---- What there is to know about each app ----

    /// <summary>Everything the client knows about apps, from the one file of older clients or the many small ones of newer ones.</summary>
    public static IEnumerable<(uint Id, Kv Info)> Apps(string cache, Func<uint, bool> wanted)
    {
        var folder = Path.Combine(cache, "appinfo");
        var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "appinfo_*.vdf") : [];
        if (files.Length == 0) files = [Path.Combine(cache, "appinfo.vdf")];
        return files.AsParallel().SelectMany(f => { try { return Apps(Bytes(f), wanted); } catch (Exception e) when (files.Length > 1 && e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { return []; } });
    }

    public static List<(uint Id, Kv Info)> Apps(byte[] b, Func<uint, bool> wanted)
    {
        if (U32(b, 0) >> 8 != 0x075644) throw new InvalidDataException($"appinfo is of a kind that isn't known: {U32(b, 0):X8}");
        var all = new List<(uint, Kv)>();
        void Add(uint id, int from, int end, string[]? names)
        {
            if (!wanted(id)) return;
            var info = Kv.Parse(b, ref from, end, names);
            all.Add((id, info["appinfo"] ?? info));
        }
        switch (U32(b, 0) & 0xFF)
        {
            case 0x2A:
            {
                // A head, a list with a line of equal length for each app, the names, and then the apps, each after a checksum.
                var (count, list, table, data) = ((int)U32(b, 16), (int)U32(b, 20), 44 + (int)U32(b, 20), 44 + (int)U32(b, 20) + (int)U32(b, 28));
                var names = Names(b, table, (int)U32(b, 24), data);
                for (var i = 0; i < count; i++)
                {
                    var line = 44 + i * (list / count);
                    var from = data + (int)U32(b, line + 4);
                    Add(U32(b, line), from + 20, from + (int)U32(b, line + 8), names);
                }
                return all;
            }
            case var v and (0x27 or 0x28 or 0x29):
            {
                string[]? names = null;
                var at = 8;
                if (v == 0x29)
                {
                    var table = (int)BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(8, 8));
                    names = Names(b, table + 4, (int)U32(b, table), b.Length);
                    at = 16;
                }
                while (U32(b, at) is not 0 and var id)
                {
                    var end = at + 8 + (int)U32(b, at + 4);
                    Add(id, at + 8 + 40 + (v >= 0x28 ? 20 : 0), end, names);
                    at = end;
                }
                return all;
            }
            case var other: throw new InvalidDataException($"appinfo is of version {other:X}, which isn't known");
        }
    }

    private static string[] Names(byte[] b, int at, int count, int end)
    {
        var names = new string[count];
        for (var i = 0; i < count; i++)
        {
            var zero = Array.IndexOf(b, (byte)0, at, end - at);
            names[i] = Encoding.UTF8.GetString(b, at, zero - at);
            at = zero + 1;
        }
        return names;
    }

    // ---- Achievements ----

    /// <summary>How many achievements of each game were won, of how many.</summary>
    public static Dictionary<uint, (int Done, int Total)> Progress(string json)
    {
        var all = new Dictionary<uint, (int, int)>();
        using var d = JsonDocument.Parse(json);
        foreach (var pair in d.RootElement.GetProperty("mapCache").EnumerateArray())
            if (pair[1] is var p && p.TryGetProperty("total", out var total) && total.GetInt32() > 0) all[pair[0].GetUInt32()] = (p.GetProperty("unlocked").GetInt32(), total.GetInt32());
        return all;
    }

    /// <summary>The achievements that were won last, the newest first.</summary>
    public static List<Shelf.Trophy> Won(string json)
    {
        var all = new List<Shelf.Trophy>();
        using var d = JsonDocument.Parse(json);
        foreach (var pair in d.RootElement.EnumerateArray())
        {
            if (pair[0].GetString() != "achievements" || !pair[1].TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("vecHighlight", out var won)) continue;
            foreach (var a in won.EnumerateArray())
                if (a.TryGetProperty("bAchieved", out var done) && done.ValueKind == JsonValueKind.True)
                    all.Add(new(a.GetProperty("strName").GetString() ?? "", a.TryGetProperty("strImage", out var i) && i.GetString() is { } s && s.StartsWith("https://") ? s : null,
                        a.TryGetProperty("rtUnlocked", out var t) && t.GetInt64() > 0 ? DateTimeOffset.FromUnixTimeSeconds(t.GetInt64()).LocalDateTime : null));
        }
        return [.. all.OrderByDescending(t => t.When)];
    }
}
