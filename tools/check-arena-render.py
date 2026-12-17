"""Verify the loadout viewer, spectator UI or a captured film, including the saved match."""
import argparse
from array import array
from hashlib import sha256
import json
from math import dist, isfinite, sqrt
from pathlib import Path
import struct
import subprocess
import sys


ROOT = Path(__file__).resolve().parents[1]
RESULT = dict(tick=577, reason="score", winner="A")
SCORES = [dict(id="A", score=100, survey=46, arena=54), dict(id="B", score=99, survey=48, arena=51)]
CUTS = [("preview", 0, 90), ("A1", 13, 114), ("A2", 53, 114), ("A3", 101, 114),
        ("A5", 431, 114), ("A4", 539, 114), ("result", 577, 60)]


def require(ok, detail):
    if not ok:
        raise ValueError(detail)


def run(*args):
    return subprocess.check_output(args, timeout=180)


def recording(folder, cli):
    games = list((folder / "user/fields").glob("*/match.json"))
    require(len(games) == 1, "Expected one saved match")
    game = games[0].parent
    replay = json.loads(run(cli, "field", "replay", game, "--verify"))
    require(replay["verified"] and replay["result"] == RESULT and replay["states"] == 578,
            "Match did not reproduce the standard result")
    build = json.loads(games[0].read_bytes())["build"]
    rows = [json.loads(line) for line in (game / "events.ndjson").read_bytes().splitlines()]
    receipts = [e for e in rows if e["reason"].startswith("arena-")]
    require(len(receipts) == 18 * 19, "Wrong number of round receipts")
    require(len({(e["tick"], e["unitId"]) for e in receipts}) == len(receipts), "Duplicate receipt")
    for tick in (29, 30, 150, 577):
        view = json.loads(run(cli, "field", "arena", game, "--tick", str(tick)))
        require(view["verified"] and view["tick"] == tick and view["round"] == tick // 30 and
                view["scenarioId"] == "arena" and len(view["units"]) == 18, f"Unexpected view at {tick}")
        expected = [e for e in receipts if e["tick"] <= tick]
        for u in view["units"]:
            own = [e for e in expected if e["unitId"] == u["id"]]
            state = u["state"]
            require(len(own) == tick // 30 and state["points"] == sum(e["points"] for e in own),
                    "Incorrect individual points or early disclosure")
            last = own[-1]["reason"][6:] if own else "ready"
            require(state["outcome"] == last, "Receipt and projection disagree")
        if tick == 150:
            require(any(u["state"]["hp"] == 0 for u in view["units"]), "Expected a timeout")
        if tick == 577:
            require(view["teams"] == SCORES, "Score breakdown changed")
    return dict(build=build, verified=True, states=replay["states"], result=replay["result"],
                scores=SCORES, receipts=len(receipts), eventsSha256=sha256((game / "events.ndjson").read_bytes()).hexdigest())


def interactive(folder, build):
    data = json.loads((folder / "arena.json").read_bytes())
    names = "menu setup gear cargo insufficient rules personal round standings down armor ship air result replay".split()
    names += [f"{angle}-{i}" for i in range(1, 10) for angle in ("look", "detail")]
    require(data["build"] == build and data["result"] == RESULT and data["down"] == 150,
            "Interface and CLI disagree")
    require({p.stem for p in folder.glob("*.png")} == set(names), "Missing or unexpected capture")
    require(len(data["checks"]) >= 127, "Incomplete interactive check")
    hashes = set()
    for name in names:
        png = (folder / f"{name}.png").read_bytes()
        require(name in data["checks"] and len(png) > 60_000 and png.startswith(b"\x89PNG\r\n\x1a\n") and
                struct.unpack(">II", png[16:24]) == (1280, 800) and png.endswith(b"IEND\xaeB\x60\x82"),
                f"Incomplete capture at {name}")
        hashes.add(sha256(png).hexdigest())
    require(len(hashes) == len(names), "Repeated capture")
    return dict(checks=len(data["checks"]), uniqueCaptures=len(hashes))


def film(folder):
    poses = json.loads((folder / "shots.json").read_bytes())
    require(len(poses) == 720, "Missing frame data")
    video = folder / "ParallaxFront-arena.mp4"
    full = video.is_file()
    shots, start, frames = [], 0, 0
    for key, tick, count in CUTS:
        rows = poses[start:start + count]
        follow = key.startswith("A")
        hashes, captures = set(), 0
        for n, row in enumerate(rows):
            frame = n + start
            t = tick + n // 3 if follow else tick
            save = full or n % 15 == 0 or n == count - 1
            require((row["frame"], row["subject"], row["tick"], row["round"], row["save"]) ==
                    (frame, key, t, t // 30, save), f"Incorrect timeline for frame {frame}")
            if follow:
                require(all(map(isfinite, row["center"] + row["camera"])) and
                        1 < dist(row["center"], row["camera"]) < 55, f"Invalid composition at {frame}")
            if save:
                raw = (folder / f"take-{frame:04d}.jpg").read_bytes()
                require(len(raw) > 35_000 and raw[:2] == b"\xff\xd8" and raw[-2:] == b"\xff\xd9",
                        f"Empty frame {frame}")
                hashes.add(sha256(raw).digest())
                captures += 1
        frames += captures
        if follow:
            for field in ("center", "camera"):
                steps = [dist(a[field], b[field]) for a, b in zip(rows, rows[1:])]
                require(min(steps) > .01 and max(steps) < 3.2, f"Discontinuity in {key} {field}")
            require(len(hashes) == captures, f"Frozen subject {key}")
        if key == "preview":
            require(len(hashes) >= captures - 2, "Model did not turn")
        shots.append(dict(subject=key, firstTick=tick, lastTick=rows[-1]["tick"], frames=captures,
                          unique=len(hashes)))
        start += count
    require(frames == (720 if full else 57) == len(list(folder.glob("take-*.jpg"))), "Frame count")
    pcm = array("h", (folder / "stereo.pcm").read_bytes())
    if sys.byteorder == "big":
        pcm.byteswap()
    require(len(pcm) == 48000 * 24 * 2 and max(map(abs, pcm)) * 4 < 32767, "Incorrect length or clipping")
    rms = [round(sqrt(sum(x*x for x in pcm[side::2]) / (len(pcm) / 2)), 2) for side in range(2)]
    require(min(rms) > 100 and pcm[0::2] != pcm[1::2], "Missing stereo signal")
    if full:
        v, a = json.loads(run("ffprobe", "-v", "error", "-count_frames", "-show_streams",
                              "-print_format", "json", video))["streams"]
        require((v["width"], v["height"], v["codec_name"], int(v["nb_read_frames"]), v["avg_frame_rate"])
                == (1280, 800, "h264", 720, "30/1"), "Incorrect video stream")
        require((a["codec_name"], a["channels"], a["sample_rate"]) == ("aac", 2, "48000") and
                abs(float(a["duration"]) - 24) < .03, "Incorrect audio stream")
        run("ffmpeg", "-nostdin", "-loglevel", "error", "-xerror", "-i", video, "-map", "0", "-f", "null", "-")
    return dict(encoded=full, frames=frames, stereoRms=rms, shots=shots)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--cli", type=Path, default=ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli")
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    match = recording(args.folder, args.cli.resolve())
    data = interactive(args.folder, match["build"]) if (args.folder / "arena.json").is_file() else film(args.folder)
    with (args.out or args.folder / "verification.json").open("x", encoding="utf8") as stream:
        json.dump(dict(passed=True, **data, match=match), stream, indent=2)
        stream.write("\n")
    print(json.dumps(data))


if __name__ == "__main__":
    main()
