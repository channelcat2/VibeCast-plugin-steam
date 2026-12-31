"""Makes a Steam folder with invented games, to try the plugin without anybody's library: mock.py <folder> [pictures]

pictures is a folder with drawings, such as the one VibeCast's tools/site/art.py makes; without it the covers are plain colours. Then start a
Debug build of VibeCast with VIBECAST_STEAM=<folder>. What Steam would be asked to do is written to asked.txt there.

  mock.py <folder> --run 1001        the game with this number "runs", until --run 0
  mock.py <folder> --load 1007 0.4   its download is so far. 1 finishes it
  mock.py <folder> --remove 1007     it is not installed any more
  mock.py <folder> --beta 1001 open-beta   this version of it is chosen, with an update to load. "public" is the normal one
  mock.py <folder> --betas refuse    how a switch goes: refuse, silent (a yes, but nothing happens), window (only in Steam's window) or ok
"""
import json
import random
import struct
import sys
import time
from pathlib import Path

GAMES = [  # Title, maker, year, controller (28 full, 18 partly), minutes, days since, installed GB, liked
    ("Star Courier", "Little Orbit Works", 2024, 28, 1840, 0, 38, 94), ("Dune Runner", "Sandglass", 2021, 28, 320, 2, 12, 88), ("Midnight Express '92", "Night Line", 2019, 28, 95, 9, 4, 91),
    ("Lantern Quest", "Paper Boat", 2023, 28, 0, None, 7, 97), ("Harbour Heat", "Crane & Co", 2020, 28, 640, 30, 0, 82), ("Balloon League", "Upwind", 2022, 28, 2210, 5, 9, 86),
    ("Peak Patrol", "North Face Games", 2018, 18, 45, 400, 0, 79), ("Frost Station", "Cold Start", 2025, 28, 0, None, 0, 93), ("Canyon Kid", "Mesa", 2017, 28, 12, 900, 0, 90),
    ("Grove Keeper", "Moss Garden", 2024, 28, 410, 14, 3, 96), ("Twin Sun Colony", "Binary Star", 2022, 0, 5300, 1, 21, 89), ("Petal Panic", "Bloom", 2021, 28, 0, None, 0, 85),
    ("Beacon Bay", "Lighthouse Keepers", 2016, 18, 180, 1500, 0, 92), ("Signal Lost", "Far Dish", 2023, 28, 0, None, 0, 95), ("The Quiet Mile", "Low Road", 2020, 28, 77, 200, 0, 87),
    ("Copper & Coal", "Old Shaft", 2015, 0, 960, 700, 0, 84), ("Tidewright", "Saltline", 2025, 28, 0, None, 0, 98), ("Hollow Orchard", "Paper Boat", 2019, 28, 0, None, 0, 90),
]

BETAS = {  # Of some games: name, description, days since the last build.
    1001: [("open-beta", "Open Beta", 3), ("legacy-1.2", "Before the big update", 400)], 1002: [("experimental", "", 20)], 1010: [("beta", "Winter update preview", 1)],
}


def kv(d, names):
    out = b""
    for k, v in d.items():
        key = struct.pack("<I", names.setdefault(k, len(names))) if names is not None else k.encode() + b"\0"
        if isinstance(v, dict):
            out += b"\0" + key + kv(v, names) + b"\x08"
        elif isinstance(v, str):
            out += b"\x01" + key + v.encode() + b"\0"
        else:
            out += b"\x02" + key + struct.pack("<i", v)
    return out


def text(d, deep=0):
    pad = "\t" * deep
    return "".join(f'{pad}"{k}"\n{pad}{{\n{text(v, deep + 1)}{pad}}}\n' if isinstance(v, dict) else f'{pad}"{k}"\t\t"{v}"\n' for k, v in d.items())


def manifest(root, i, share=1.0, flags=None, title=None, beta=None):
    title, gb = title or GAMES[i - 1001][0], GAMES[i - 1001][6] or 14
    size = gb << 30
    done = share >= 1
    (root / "steamapps" / f"appmanifest_{i}.acf").write_text(text({"AppState": {
        "appid": i, "name": title, "StateFlags": flags or (4 if done else 1026), "installdir": title, "SizeOnDisk": size if done else 0,
        "BytesToDownload": int(size * .6), "BytesDownloaded": int(size * .6 * share), "BytesToStage": size, "BytesStaged": int(size * share),
        "UserConfig": {"language": "english", **({"BetaKey": beta} if beta else {})}, "MountedConfig": {"language": "english"}}}), "utf-8")


def say(root, line):
    with open(root / "logs" / "content_log.txt", "a", encoding="utf-8") as f:
        f.write(f"[{time.strftime('%Y-%m-%d %H:%M:%S')}] {line}\n")


def picture(path, size, i, art, words=None):
    from PIL import Image, ImageDraw, ImageFont
    path.parent.mkdir(parents=True, exist_ok=True)
    w, h = size
    if art:
        im = Image.open(art).convert("RGB")
        k = max(w / im.width, h / im.height)
        im = im.resize((round(im.width * k + .5), round(im.height * k + .5)), Image.LANCZOS)
        x, y = (im.width - w) // 2, (im.height - h) // 3
        im = im.crop((x, y, x + w, y + h))
    else:
        r = random.Random(i)
        a, b = ([r.randint(20, 220) for _ in range(3)] for _ in range(2))
        im = Image.linear_gradient("L").resize(size)
        im = Image.merge("RGB", [im.point([int(p + (q - p) * v / 255) for v in range(256)]) for p, q in zip(a, b)])
    if words:
        d, size_ = ImageDraw.Draw(im), w // 7
        font = ImageFont.truetype("seguibl.ttf", size_)
        y = h * .06
        for word in words.split():
            while d.textlength(word, font) > w * .88:
                size_ -= 2
                font = ImageFont.truetype("seguibl.ttf", size_)
            d.text((w / 2, y), word, "white", font, anchor="ma", stroke_width=max(2, w // 150), stroke_fill="#101318")
            y += size_ * 1.1
    im.save(path, quality=90)


def make(root, art):
    for f in ("appcache/appinfo", "appcache/librarycache", "steamapps", "config", "logs", "userdata/7/config/librarycache"):
        (root / f).mkdir(parents=True, exist_ok=True)
    arts = sorted(p for p in Path(art).rglob("*.jpg") if p.stat().st_size > 30000) if art else []
    films = json.loads((Path(art) / "films.json").read_text("utf-8")) if art and (Path(art) / "films.json").exists() else []
    names, blobs, apps, now = {}, [], {}, int(time.time())
    for n, (title, maker, year, pad, minutes, days, gb, liked) in enumerate(GAMES[:len(films) or None]):  # Without the last ones, which have no poster.
        i = 1001 + n
        film = films[n] if n < len(films) else None
        title = film["title"] if film else title
        info = {"appinfo": {"appid": i, "common": {"name": title, "type": "Game", "oslist": "windows", "ReleaseState": "released", "review_percentage": liked,
                "steam_release_date": int(time.mktime((year, 6, 1, 0, 0, 0, 0, 0, 0))), "associations": {"0": {"type": "developer", "name": maker}},
                "category": {f"category_{pad or 2}": 1}}, "depots": {str(i + 1): {"manifests": {"public": {"gid": "1", "size": str((gb or 14) << 30)}}}, "branches": {"public": {"buildid": "9", "timeupdated": str(now)}, **{
                    name: {"buildid": "8", "timebuildupdated": str(now - 86400 * days_), **({"description": about} if about else {})} for name, about, days_ in BETAS.get(i, [])}}}}}
        blobs.append((i, b"\0" * 20 + kv(info, names) + b"\x08"))
        if minutes or days is not None:
            apps[str(i)] = {"LastPlayed": now - 86400 * days - 4000, "Playtime": minutes}
        if gb:
            manifest(root, i, title=title)
        pic = arts[n % len(arts)] if arts else None
        own = root / "appcache" / "librarycache" / str(i)
        # The invented films have a poster with their name on it, and a wide picture.
        picture(own / "library_600x900.jpg", (600, 900), i, Path(art) / f"poster{n}.jpg" if film else pic, None if film else title)
        picture(own / "library_hero.jpg", (1920, 620), i, Path(art) / f"wide{n}.jpg" if film else pic)
        (root / "userdata/7/config/librarycache" / f"{i}.json").write_text(json.dumps([["achievements", {"version": 2, "data": {"vecHighlight": [], "nTotal": 40, "nAchieved": 0}}]]))
    table = b"".join(k.encode() + b"\0" for k in names)
    lines, at = b"", 0
    for i, b in blobs:
        lines += struct.pack("<6I", i, at, len(b), 64, 1, now) + b"\0" * 56
        at += len(b)
    head = struct.pack("<11I", 0x0756442A, 1, 0, 1, len(blobs), len(lines), len(names), len(table), at, 0, 0)
    (root / "appcache/appinfo/appinfo_00.vdf").write_bytes(head + lines + table + b"".join(b for _, b in blobs))
    pack = kv({"55": {"packageid": 55, "status": 0, "appids": {str(n): i for n, (i, _) in enumerate(blobs)}}}, None) + b"\x08"
    (root / "appcache/packageinfo.vdf").write_bytes(struct.pack("<II", 0x06565528, 1) + struct.pack("<I", 55) + b"\0" * 32 + pack + b"\xff" * 4)
    (root / "steamapps/libraryfolders.vdf").write_text(text({"libraryfolders": {"0": {"path": str(root).replace("\\", "\\\\")}}}), "utf-8")
    (root / "config/loginusers.vdf").write_text(text({"users": {str(76561197960265728 + 7): {"timestamp": now, "RememberPassword": 1}}}), "utf-8")
    (root / "userdata/7/config/localconfig.vdf").write_text(text({"UserLocalConfigStore": {"Software": {"Valve": {"Steam": {"apps": apps}}}}}), "utf-8")
    (root / "userdata/7/config/librarycache/achievement_progress.json").write_text(json.dumps({"nVersion": 4, "mapCache": [[i, {"appid": i, "unlocked": min(31, GAMES[i - 1001][4] // 20), "total": 40}] for i, _ in blobs]}))
    (root / "logs/content_log.txt").write_text("")


def main():
    root, rest = Path(sys.argv[1]).resolve(), sys.argv[2:]
    if rest[:1] == ["--run"]:
        (root / "running.txt").write_text(rest[1])
    elif rest[:1] == ["--load"]:
        i, share = int(rest[1]), float(rest[2])
        manifest(root, i, share)
        say(root, f"AppID {i} state changed : " + ("Fully Installed," if share >= 1 else "Update Required,Update Queued,Update Running,Update Started,"))
        if share < 1:
            say(root, "Current download rate: 612.400 Mbps")
    elif rest[:1] == ["--beta"]:
        i, beta = int(rest[1]), rest[2]
        manifest(root, i, flags=6, beta=None if beta == "public" else beta)
        say(root, f"AppID {i} state changed : Update Required,Fully Installed,")
    elif rest[:1] == ["--betas"]:
        (root / "betas.txt").write_text("" if rest[1] == "ok" else rest[1])
    elif rest[:1] == ["--remove"]:
        (root / "steamapps" / f"appmanifest_{rest[1]}.acf").unlink()
    else:
        make(root, rest[0] if rest else None)


if __name__ == "__main__":
    main()
