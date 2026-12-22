using System.Buffers.Binary;
using System.Text;
using VibeCast.Shelf;
using Xunit;

namespace VibeCast.Steam.Tests;

public class SteamTests
{
    // ---- Writes the same kinds of files as Steam ----

    private static byte[] U(params uint[] all) { var b = new byte[all.Length * 4]; for (var i = 0; i < all.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i * 4), all[i]); return b; }
    private static byte[] Z(string s) => [.. Encoding.UTF8.GetBytes(s), 0];
    private static byte[] Write(Dictionary<string, object> d, List<string>? names) => [.. d.SelectMany(e =>
    {
        byte[] name;
        if (names is null) name = Z(e.Key);
        else { if (!names.Contains(e.Key)) names.Add(e.Key); name = U((uint)names.IndexOf(e.Key)); }
        return e.Value switch
        {
            Dictionary<string, object> sub => (byte[])[0, .. name, .. Write(sub, names), 8],
            string s => [1, .. name, .. Z(s)],
            ulong l => [7, .. name, .. BitConverter.GetBytes(l)],
            var n => [2, .. name, .. U(Convert.ToUInt32(n))],
        };
    })];

    private static Dictionary<string, object> App(uint id, string name) => new() { ["appinfo"] = new Dictionary<string, object> { ["appid"] = id, ["common"] = new Dictionary<string, object> { ["name"] = name, ["type"] = "Game", ["big"] = 5_000_000_000ul } } };

    [Theory]
    [InlineData(0x27), InlineData(0x28), InlineData(0x29), InlineData(0x2A)]
    public void Reads_the_names_of_games_in_every_kind_of_file(int version)
    {
        var names = version >= 0x29 ? new List<string>() : null;
        var (one, two) = (Write(App(10, "Ünder"), names), Write(App(20, "Over"), names));
        one = [.. one, 8]; two = [.. two, 8];
        byte[] table = [.. (names ?? []).SelectMany(Z)], b;
        var magic = 0x07564400u | (uint)version;
        if (version == 0x2A)
        {
            byte[] Line(uint id, int at, int size) => [.. U(id, (uint)at, (uint)size), .. new byte[68]];
            b = [.. U(magic, 1, 0, 1, 2, 160, (uint)names!.Count, (uint)table.Length, (uint)(one.Length + two.Length + 40), 0, 0), .. Line(10, 0, one.Length + 20), .. Line(20, one.Length + 20, two.Length + 20), .. table, .. new byte[20], .. one, .. new byte[20], .. two];
        }
        else
        {
            var head = 40 + (version >= 0x28 ? 20 : 0);
            byte[] Entry(uint id, byte[] kv) => [.. U(id, (uint)(head + kv.Length)), .. new byte[head], .. kv];
            byte[] all = [.. Entry(10, one), .. Entry(20, two), .. U(0)];
            b = version == 0x29 ? [.. U(magic, 1), .. BitConverter.GetBytes((long)(16 + all.Length)), .. all, .. U((uint)names!.Count), .. table] : [.. U(magic, 1), .. all];
        }
        var read = SteamFiles.Apps(b, id => true);
        Assert.Equal([(10u, "Ünder"), (20u, "Over")], read.Select(a => (a.Id, a.Info.Text("common", "name")!)));
        Assert.Equal(5_000_000_000, read[0].Info.Number("common", "BIG"));
        Assert.Equal([20u], SteamFiles.Apps(b, id => id == 20).Select(a => a.Id));
    }

    [Theory]
    [InlineData(0x27), InlineData(0x28)]
    public void Reads_what_the_account_has(int version)
    {
        byte[] Package(uint id, int status, params uint[] apps) => [.. U(id), .. new byte[version == 0x28 ? 32 : 24],
            .. Write(new() { [id.ToString()] = new Dictionary<string, object> { ["status"] = status, ["appids"] = apps.Select((a, i) => (i, a)).ToDictionary(p => p.i.ToString(), p => (object)p.a) } }, null), 8];
        byte[] b = [.. U(0x06565500u | (uint)version, 1), .. Package(5, 0, 10, 20), .. Package(6, 2, 30), .. Package(7, 0, 20, 40), .. U(uint.MaxValue)];
        Assert.Equal([10u, 20u, 40u], SteamFiles.Owned(b).Order());
        Assert.Throws<InvalidDataException>(() => SteamFiles.Owned(U(0x12345678, 1, 2)));
    }

    [Fact]
    public void Reads_files_of_words()
    {
        var kv = Kv.Parse("\"AppState\"\n{\n\t\"name\"\t\t\"A \\\"quoted\\\" C:\\\\Games\"\n\t// said by nobody\n\t\"StateFlags\"\t\t\"1026\"\n\t\"empty\"\n\t{\n\t}\n\tplain word\n}\n");
        Assert.Equal("A \"quoted\" C:\\Games", kv.Text("AppState", "name"));
        Assert.Equal(1026, kv.Number("appstate", "stateflags"));
        Assert.Equal("word", kv.Text("AppState", "plain"));
        Assert.Null(kv.Text("AppState", "empty", "no"));
        _ = Kv.Parse("\"cut\" { \"off"); // Steam was just writing it.
    }

    [Fact]
    public void Reads_times_played()
    {
        var p = SteamStore.Played(Kv.Parse("""
            "UserLocalConfigStore" { "Software" { "valve" { "Steam" { "Apps" { "70" { "LastPlayed" "86400" "Playtime" "80" } "7" { "cloud" { } } "10" { "LastPlayed" "1773541822" } } } } } }
            """));
        Assert.Equal((80, null), p[70]);
        Assert.Equal(2026, p[10].Item2!.Value.Year);
        Assert.False(p.ContainsKey(7));
    }

    [Fact]
    public void Follows_a_download()
    {
        var folder = Directory.CreateTempSubdirectory("steam").FullName;
        try
        {
            var d = new Downloads(folder);
            var now = new DateTime(2026, 12, 18, 6, 12, 40);
            d.Hear("[2026-12-18 06:12:15] AppID 20 state changed : Update Required,Update Queued,Update Running,Update Started,\r");
            d.Hear("[2026-12-18 06:12:23] Current download rate: 569.600 Mbps\r");
            Assert.Equal(71.2, d.Speed(now), 1);
            Assert.Equal(0, d.Speed(now.AddMinutes(5)));
            Assert.Contains("Update Running", d.State(20));
            d.Hear("[2026-12-18 06:12:50] AppID 20 state changed : Update Required,Fully Installed, (Update delayed for 518400 secs)\r");
            Assert.Equal("Update Required,Fully Installed, ", d.State(20));
            Assert.Equal(0.25, d.Share(20, Kv.Parse("BytesToDownload 400 BytesDownloaded 100"), folder));
            Assert.Null(d.Share(20, Kv.Parse("BytesToDownload 0"), folder));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Describes_a_game()
    {
        var k = SteamStore.Describe(77, Kv.Parse("""
            "common" { "name" "Tide™  Wright" "type" "Game" "oslist" "windows,macos" "review_percentage" "95" "steam_release_date" "1773330540" "category" { "category_28" "1" }
              "associations" { "0" { "type" "developer" "name" "Saltline" } } "library_assets_full" { "library_capsule" { "image2x" { "english" "abc/library_capsule_2x.jpg" } } } }
            "depots" { "branches" { } "78" { "manifests" { "public" { "size" "1000" } } } "79" { "config" { "oslist" "macos" } "manifests" { "public" { "size" "5000" } } } "80" { "dlcappid" "9" "manifests" { "public" { "size" "7000" } } } }
            """), Path.GetTempPath(), true)!;
        Assert.Equal("Tide Wright", k.Game.Title);
        Assert.Equal(1000, k.Needs);
        Assert.Equal(PadUse.Full, k.Game.Pad);
        Assert.Equal(["2026", "Saltline", "95 % like it"], k.Game.Facts);
        Assert.EndsWith("/77/abc/library_capsule_2x.jpg", k.Game.Cover[0]);
        Assert.True(k.Listed);
        Assert.Null(SteamStore.Describe(1, Kv.Parse("common { name Runtime type Tool }"), Path.GetTempPath(), true));
    }

    [Fact]
    public void Reads_the_shop_and_the_achievements()
    {
        var (text, scenes) = SteamStore.Words("""{"7":{"success":true,"data":{"short_description":"Salt &amp; wind","screenshots":[{"path_full":"https://a/b.jpg"},{"path_full":"http://no"}]}}}""", 7);
        Assert.Equal("Salt & wind", text);
        Assert.Equal(["https://a/b.jpg"], scenes);
        Assert.Null(SteamStore.Words("""{"7":{"success":false}}""", 7).Text);
        Assert.Equal((61, 89), SteamFiles.Progress("""{"mapCache":[[43,{"unlocked":61,"total":89}],[44,{"unlocked":0,"total":0}]]}""").Single().Value);
        Assert.Equal(["Late", "Early"], SteamFiles.Won("""[["badge",{"data":{}}],["achievements",{"data":{"vecHighlight":[{"strName":"Early","bAchieved":true,"rtUnlocked":10},{"strName":"Late","bAchieved":true,"rtUnlocked":20},{"strName":"No","bAchieved":false}]}}]]""").Select(t => t.Name));
    }
}
