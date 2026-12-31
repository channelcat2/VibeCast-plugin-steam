using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// Chooses the version of one game, for VibeCast's Steam plugin. Steam only lets the game itself do that, so this runs under the number of the game
/// (SteamAppId, and steam_appid.txt in the working folder) for a moment, and ends at once: while it runs, Steam may count the game as running.
///
///   VibeCast.SteamBetas.exe list          only says what there is
///   VibeCast.SteamBetas.exe set [name]    chooses that version, or the normal one without a name
///
/// It writes lines with tabs between the parts: beta, index, flags, build, updated, name, description / set, 0 or 1 / now, name / error, words.
/// It needs Valve's steam_api64.dll beside it, which is not part of this repository.
/// </summary>
internal static class Program
{
    private const string Dll = "steam_api64", Apps = "STEAMAPPS_INTERFACE_VERSION009";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int SteamAPI_InitFlat(byte[] error);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void SteamAPI_Shutdown();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int SteamAPI_GetHSteamUser();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr SteamInternal_FindOrCreateUserInterface(int user, byte[] version);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int SteamAPI_ISteamApps_GetNumBetas(IntPtr apps, out int available, out int hidden);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SteamAPI_ISteamApps_GetBetaInfo(IntPtr apps, int index, out uint flags, out uint build, byte[] name, int nameSize, byte[] about, int aboutSize, out uint updated);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SteamAPI_ISteamApps_GetCurrentBetaName(IntPtr apps, byte[] name, int size);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SteamAPI_ISteamApps_SetActiveBeta(IntPtr apps, byte[] name);

    private static TextWriter _out;

    private static byte[] Z(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }
    private static string Text(byte[] b)
    {
        var end = Array.IndexOf(b, (byte)0);
        return Encoding.UTF8.GetString(b, 0, end < 0 ? b.Length : end).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
    private static void Say(params object[] parts) { _out.Write(string.Join("\t", parts) + "\n"); _out.Flush(); }

    private static int Main(string[] args)
    {
        _out = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        var set = args.Length > 0 && args[0] == "set";
        if (!set && !(args.Length == 1 && args[0] == "list")) { Say("error", "Say list, or set and a name"); return 2; }
        try { return Run(set, args.Length > 1 ? args[1] : ""); }
        catch (Exception e) { Say("error", e.GetType().Name + ": " + e.Message.Replace('\n', ' ').Replace('\r', ' ')); return 1; }
    }

    private static int Run(bool set, string wanted)
    {
        var error = new byte[1024];
        var began = SteamAPI_InitFlat(error);
        if (began != 0) { Say("error", "Steam can't be reached (" + began + "): " + Text(error)); return 1; }
        try
        {
            var apps = SteamInternal_FindOrCreateUserInterface(SteamAPI_GetHSteamUser(), Z(Apps));
            if (apps == IntPtr.Zero) { Say("error", "This Steam has no " + Apps); return 1; }
            int available, hidden;
            var count = SteamAPI_ISteamApps_GetNumBetas(apps, out available, out hidden);
            string normal = "public", found = null;
            for (var i = 0; i < count; i++)
            {
                uint flags, build, updated;
                byte[] name = new byte[256], about = new byte[1024];
                if (!SteamAPI_ISteamApps_GetBetaInfo(apps, i, out flags, out build, name, name.Length, about, about.Length, out updated)) continue;
                var called = Text(name);
                if (i == 0 && called != "") normal = called; // The first one is the normal version.
                if (called.Equals(wanted, StringComparison.OrdinalIgnoreCase)) found = called;
                Say("beta", i, flags, build, updated, called, Text(about));
            }
            if (set)
            {
                if (wanted == "") found = normal;
                if (found == null) { Say("error", "Steam doesn't offer this version"); return 1; }
                Say("set", SteamAPI_ISteamApps_SetActiveBeta(apps, Z(found)) ? 1 : 0);
            }
            var now = new byte[256];
            Say("now", SteamAPI_ISteamApps_GetCurrentBetaName(apps, now, now.Length) ? Text(now) : "");
            return 0;
        }
        finally { SteamAPI_Shutdown(); }
    }
}
