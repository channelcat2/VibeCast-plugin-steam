# Steam for VibeCast

A plugin for [VibeCast](https://github.com/channelcat2/VibeCast) that shows your Steam games on the couch: browse the ones you own by cover, play them, install others, and see downloads, time played and achievements. With a controller, a TV remote or a keyboard.

**[How to use it](https://channelcat2.github.io/VibeCast/steam.html)** · [Get VibeCast](https://channelcat2.github.io/VibeCast/)

Add it under **Settings > Plugins**. Steam has to be installed on the PC, and signed in there once.

## What it reads, and what it doesn't

There is no password, no key and no sign-in. Everything comes from the files that Steam keeps on the PC, which are only read:

| File in Steam's folder | What it says |
| --- | --- |
| `appcache/packageinfo.vdf` | Which games the account owns |
| `appcache/appinfo` | Names, years, makers, controller support, sizes |
| `steamapps/appmanifest_*.acf`, `logs/content_log.txt` | What is installed, and how far a download is |
| `userdata/<account>/config` | Time played, achievements |
| `appcache/librarycache` | Pictures |
| `logs` | What Steam does while it starts a game, what it waits for, and when the saved games are in the cloud |

Pictures and descriptions that aren't on the PC come from Steam's shop, which is asked by the number of the game and nothing else.

Games of a family, and those somebody shares with you, aren't in the list yet.

## How it starts and installs

- **Play** hands `steam://rungameid` to Steam. Until the game's window is there, VibeCast lies above all others and says what Steam's logs say about the start. Then it lies right behind the game, reads no controller, and is in front again when the game has ended. When Steam isn't running, it is started with `-silent` first.
- **Install** asks Steam to do it without its window. When nothing has happened after a few seconds, it shows Steam's own window for it, and VibeCast comes back afterwards. **Uninstall** works the same way, and asks first.
- **Update now** and **Repair** hand `steam://validate` to Steam.
- **Betas** lists the versions of a game from `appinfo` and opens its properties in Steam with `steam://gameproperties`, where the version is chosen. VibeCast comes back when the manifest names it. `helper` holds a program that would ask Steam for it directly. It is not in the package and is off, as it was not tried with the real Steam yet: see `src/BetaSwitch.cs`.

## Working on it

`src/Shelf` holds the pages and the launching, which other plugins for PC games use too. See its [README](src/Shelf/README.md).

```powershell
..\VibeCast\tools\sdk.ps1 .     # lib/, what VibeCast offers to plugins
dotnet test tests
python tools\mock.py C:\temp\steam   # a Steam folder with invented games
```

- `VIBECAST_STEAM=<folder>` uses that folder in place of Steam. What would be asked of Steam goes into its `asked.txt`. `mock.py <folder> --run 1001` lets a game run, `--run 0` ends it, `--load 1012 0.4` lets one download. `--beta 1001 open-beta` chooses a version, and `--betas window`, `refuse`, `silent` or `ok` says how a switch goes.
- `tools/play.py` plays Steam and a game for such a folder, with windows, logs, an update and a question, and writes down which window lay above which.
- `VIBECAST_STEAM_MUTE=1` shows the real library, but asks nothing of Steam.
- The picture of the tile is drawn by `tools/tile.js`.

## Licence

[GPL 2](LICENSE). Steam is a trademark of Valve, who has nothing to do with this plugin.
