"""Plays Steam for a folder made by mock.py: answers what VibeCast asks, writes the logs, and opens windows with nothing in them for Steam and the game.

  play.py <folder> <seconds> [eula] [fail] [stay] [bare]     see below, writes what lies on the screen to windows.txt

Start it from a run of VibeCast on the desktop that tools/unseen.ps1 makes, with the step run:python,play.py|<folder>|60 so that its windows open there too.
Steam is off at first. The game loads an update, asks about its agreement with "eula", opens a small window and then a large one, and saves to the cloud.
With "fail" its program is missing, and with "stay" it runs until the end of the time. With "bare" no windows
are opened, for a look at VibeCast's pages on a desktop that draws.
"""
import ctypes
import subprocess
import sys
import threading
import time
from ctypes import wintypes
from pathlib import Path

root, seconds, how = Path(sys.argv[1]).resolve(), int(sys.argv[2]), sys.argv[3:]
user = ctypes.WinDLL("user32")
begun = time.time()
out = open(root / "windows.txt", "w", encoding="utf-8", buffering=1)


def note(s):
    out.write(f"{time.time() - begun:6.2f} {s}\n")


def build():
    csc = sorted(Path("C:/Windows/Microsoft.NET/Framework64").glob("v4*/csc.exe"))[-1]
    exe = root / "steam.exe"
    if not exe.exists():
        subprocess.run([csc, "-nologo", "-target:winexe", f"-out:{exe}", "-r:System.Windows.Forms.dll", "-r:System.Drawing.dll", str(Path(__file__).parent / "window.cs")], check=True)
    game = root / "steamapps" / "common" / "game.exe"
    game.parent.mkdir(exist_ok=True)
    game.write_bytes(exe.read_bytes())
    return exe, game


def window(exe, title, x, y, w, h, colour, frame, ms):
    if "bare" in how:
        return subprocess.Popen([sys.executable, "-c", f"import time; time.sleep({ms / 1000})"], creationflags=subprocess.CREATE_NO_WINDOW)
    return subprocess.Popen([str(exe), title, *map(str, (x, y, w, h)), colour, str(frame), str(ms)])


def order():
    """All windows that can be seen, the uppermost first, with * for those above all others."""
    found = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def each(w, _):
        r = wintypes.RECT()
        user.GetWindowRect(w, ctypes.byref(r))
        if user.IsWindowVisible(w) and not user.IsIconic(w) and (r.right - r.left) * (r.bottom - r.top) > 20000:
            t = ctypes.create_unicode_buffer(80)
            user.GetWindowTextW(w, t, 80)
            found.append((t.value or "?") + ("*" if user.GetWindowLongW(w, -20) & 8 else ""))
        return True
    user.EnumWindows(each, 0)
    return " > ".join(found)


def watch():
    last = None
    while True:
        now = order()
        if now != last:
            note("windows: " + now)
        last = now
        time.sleep(0.03)


def log(name, line):
    with open(root / "logs" / name, "a", encoding="utf-8") as f:
        f.write(f"[{time.strftime('%Y-%m-%d %H:%M:%S')}] {line}\n")


def action(app, what):
    note("Steam: " + what)
    log("console_log.txt", f"GameAction [AppID {app}, ActionID 1] : LaunchApp {what}")


def start(app, steam, game):
    task = lambda t: action(app, f'changed task to {t} with ""')
    window(steam, "Steam launch", 300, 200, 500, 200, "DimGray", 1, 6000)
    task("UpdatingAppInfo")
    time.sleep(1)
    if "fail" in how:
        action(app, f'failed with AppError_28 with "{game.parent / "none.exe"}"')
        task("Failed")
        return
    task("DownloadingDepots")
    time.sleep(2)
    if "eula" in how:
        task("ShowEula")
        action(app, 'waiting for user response to ShowEula ""')
        window(steam, "Steam agreement", 350, 150, 500, 400, "Gray", 1, 4000).wait()
        action(app, 'continues with user response "ShowEula"')
    task("SynchronizingCloud")
    time.sleep(1)
    task("CreatingProcess")
    for title, size, ms in (("Game launcher", (500, 200, 400, 250), 2000), ("Game", (0, 0, user.GetSystemMetrics(0), user.GetSystemMetrics(1)), seconds * 1000 if "stay" in how else 5000)):
        p = window(game, title, *size, "DarkGreen", 0, ms)
        log("gameprocess_log.txt", f'AppID {app} adding PID {p.pid} as a tracked process ""{game}""')
        (root / "running.txt").write_text(str(app))
        note(f"{title} starts")
        task("Completed")
        p.wait()
        note(f"{title} ends")
        log("gameprocess_log.txt", f"AppID {app} no longer tracking PID {p.pid}, exit code 0")
        time.sleep(0.5)
    (root / "running.txt").write_text("0")
    log("cloud_log.txt", f"[AppID {app}] Starting sync (up,AC Exit,) ")
    time.sleep(4.5)
    log("cloud_log.txt", f"[AppID {app}] Upload complete, result OK")
    note("saved")


def main():
    asked = root / "asked.txt"
    asked.write_text("")
    (root / "client.txt").write_text("off")
    steam, game = build()
    threading.Thread(target=watch, daemon=True).start()
    done = 0
    while time.time() - begun < seconds:
        lines = asked.read_text().splitlines()
        for line in lines[done:]:
            note("asked: " + line)
            if line == "-silent":
                (root / "client.txt").write_text("login")
                threading.Timer(3, lambda: (root / "client.txt").write_text("")).start()
                window(steam, "Steam", 100, 100, 900, 600, "Navy", 1, seconds * 1000)
            elif line.startswith("steam://rungameid/"):
                threading.Thread(target=start, args=(line.split("/")[-1], steam, game), daemon=True).start()
        done = len(lines)
        time.sleep(0.05)



main()
