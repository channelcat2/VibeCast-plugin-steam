using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace VibeCast.Steam;

/// <summary>One entry of Valve's files: a value, or a list of more entries. Names don't care about large and small letters.</summary>
internal sealed class Kv
{
    public string? Value { get; private init; }
    public Dictionary<string, Kv>? Children { get; private init; }

    public static Kv Of(string value) => new() { Value = value };
    public static Kv List() => new() { Children = new(StringComparer.OrdinalIgnoreCase) };

    /// <summary>Goes down by these names. Null when one is missing.</summary>
    public Kv? this[params ReadOnlySpan<string> path]
    {
        get
        {
            var at = this;
            foreach (var p in path) if (at.Children is null || !at.Children.TryGetValue(p, out at)) return null;
            return at;
        }
    }

    public string? Text(params ReadOnlySpan<string> path) => this[path]?.Value;
    public long Number(params ReadOnlySpan<string> path) => long.TryParse(this[path]?.Value, out var n) ? n : 0;
    public IEnumerable<KeyValuePair<string, Kv>> All => Children ?? [];

    // ---- Written as text: appmanifest_1.acf, localconfig.vdf ----

    public static Kv Parse(string text)
    {
        var at = 0;
        return Block(text, ref at, 0);
    }

    private static Kv Block(string s, ref int at, int deep)
    {
        if (deep > 64) throw new InvalidDataException("too deep");
        var list = List();
        while (true)
        {
            if (Token(s, ref at) is not { } name || name is ("}", false)) return list;
            if (name is ("{", false)) continue;
            if (Token(s, ref at) is not { } value) return list;
            if (value is ("}", false)) return list;
            list.Children![name.Text] = value is ("{", false) ? Block(s, ref at, deep + 1) : Of(value.Text);
        }
    }

    private static (string Text, bool Quoted)? Token(string s, ref int at)
    {
        while (at < s.Length)
        {
            var c = s[at];
            if (char.IsWhiteSpace(c) || c == '\0' || c == '\uFEFF') { at++; continue; }
            if (c == '/' && at + 1 < s.Length && s[at + 1] == '/') { while (at < s.Length && s[at] != '\n') at++; continue; }
            if (c is '{' or '}') { at++; return (c.ToString(), false); }
            if (c != '"')
            {
                var from = at;
                while (at < s.Length && !char.IsWhiteSpace(s[at]) && s[at] is not ('{' or '}' or '"')) at++;
                return (s[from..at], true);
            }
            var start = ++at;
            while (at < s.Length && s[at] != '"' && s[at] != '\\') at++;
            if (at >= s.Length || s[at] == '"') return (s[start..Math.Min(at++, s.Length)], true);
            var b = new StringBuilder(s, start, at - start, 256);
            for (; at < s.Length && s[at] != '"'; at++)
                if (s[at] == '\\' && at + 1 < s.Length) b.Append(s[++at] switch { 'n' => '\n', 't' => '\t', var o => o });
                else b.Append(s[at]);
            at++;
            return (b.ToString(), true);
        }
        return null;
    }

    // ---- Written as bytes: appinfo, packageinfo.vdf ----

    /// <param name="names">Newer files keep all names in one table, and only their numbers here.</param>
    public static Kv Parse(byte[] b, ref int at, int end, string[]? names, int deep = 0)
    {
        if (deep > 64) throw new InvalidDataException("too deep");
        var list = List();
        while (at < end)
        {
            var kind = b[at++];
            if (kind is 8 or 11) break;
            string name;
            if (names is null) name = Chars(b, ref at, end);
            else { name = names[Int(b, ref at)]; }
            list.Children![name] = kind switch
            {
                0 => Parse(b, ref at, end, names, deep + 1),
                1 => Of(Chars(b, ref at, end)),
                2 or 4 or 6 => Of(Int(b, ref at).ToString()),
                3 => Of(BitConverter.Int32BitsToSingle(Int(b, ref at)).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                7 => Of(BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan((at += 8) - 8, 8)).ToString()),
                10 => Of(BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan((at += 8) - 8, 8)).ToString()),
                _ => throw new InvalidDataException($"unknown kind {kind}"),
            };
        }
        return list;
    }

    private static int Int(byte[] b, ref int at) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan((at += 4) - 4, 4));

    private static string Chars(byte[] b, ref int at, int end)
    {
        var zero = Array.IndexOf(b, (byte)0, at, end - at);
        if (zero < 0) throw new InvalidDataException("words without an end");
        var s = Encoding.UTF8.GetString(b, at, zero - at);
        at = zero + 1;
        return s;
    }
}
