namespace VibeCast.Steam;

/// <summary>The games of a Steam account as an app of VibeCast.</summary>
public sealed class SteamPlugin : IPlugin
{
    private SteamStore? _store;
    private Shelf.Shelf? _shelf;

    public void Start(IPluginHost host)
    {
        var settings = SteamSettings.Load(host.Data, host.Log);
        var steam = new SteamClient();
        var store = _store = new SteamStore(host, steam, settings);
        var shelf = _shelf = store.Shelf = new Shelf.Shelf(host, store) { Filter = settings.Filter, FilterChosen = f => { settings.Filter = f; settings.Save(); } };
        host.AddApp(new PluginApp("steam", new Look("Steam", "Your PC games", Look.Rgb(0x0B1A33), Look.Rgb(0x2A78B8), Look.Rgb(0x3FB6E0),
            [("M7.5 6H16.5A6.5 6.5 0 1 1 13.2 16.8H10.8A6.5 6.5 0 1 1 7.5 6ZM6.6 9V11.1H4.5V12.9H6.6V15H8.4V12.9H10.5V11.1H8.4V9ZM17 8.6A1.2 1.2 0 1 0 17 11A1.2 1.2 0 1 0 17 8.6M17 13A1.2 1.2 0 1 0 17 15.4A1.2 1.2 0 1 0 17 13M14.8 10.8A1.2 1.2 0 1 0 14.8 13.2A1.2 1.2 0 1 0 14.8 10.8M19.2 10.8A1.2 1.2 0 1 0 19.2 13.2A1.2 1.2 0 1 0 19.2 10.8", 1)]),
            () => new Shelf.ShelfScreen(shelf)));
        host.AddSettings(() =>
        [
            new("Steam", MenuIcons.Folder, "Where Steam is", () => steam.Folder is null ? "Steam was not found. Install it and sign in there once." : $"Your games are read from {steam.Folder}. Steam itself starts and installs them, with the account that is signed in there.") { Value = () => steam.Folder is null ? "Not found" : "Found", Do = () => { } },
            new("Steam", MenuIcons.About, "How it works", () => "The list of your games comes from what Steam keeps on this PC, so no password or key is needed. Descriptions and pictures that aren't on the PC yet come from Steam's shop. Steam is a trademark of Valve, who has nothing to do with this.") { Do = () => { } },
        ]);
    }

    public void Stop()
    {
        _shelf?.Dispose();
        _store?.Dispose();
        (_shelf, _store) = (null, null);
    }
}
