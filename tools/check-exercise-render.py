"""Check Godot capture evidence and independently replay exercise matches."""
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


def require(ok, message):
    if not ok:
        raise ValueError(message)


def run(*args):
    return subprocess.check_output(args, timeout=180)


def png(path, width, height):
    with path.open("rb") as file:
        head = file.read(24)
    require(head.startswith(b"\x89PNG\r\n\x1a\n") and struct.unpack(">II", head[16:24]) == (width, height)
            and path.stat().st_size > 50_000, f"Invalid capture {path}")


def interactive(folder, cli):
    evidence = json.loads((folder / "exercise.json").read_bytes())
    names = ["exercise", "overview", "deployment", "gear", "over-limit", "personal", "editor", "team", "jet-bank"]
    for name in ("infantry", "tank", "carrier", "jet", "ship"):
        names += [name, "moving-" + name]
    for name in names:
        png(folder / (name + ".png"), 1280, 800)
    hashes = {sha256((folder / (name + ".png")).read_bytes()).digest() for name in names}
    require(len(hashes) == len(names) and all(name in evidence["checks"] for name in names), "Repeated or missing view")
    recordings = sorted((folder / "user/fields").glob("*/match.json"))
    require(len(recordings) == 2, "Expected two complete recordings")
    runs = []
    for match in recordings:
        game = match.parent
        scenario = json.loads((game / "initial.json").read_bytes())["scenario"]
        require(scenario["scenarioId"] == "exercise", "Unexpected scenario")
        owner = next(u for u in scenario["roster"] if u["id"] == "A1")
        chart = any(node["part"] == "chart" for node in owner["equipment"]["children"])
        verification = json.loads(run(cli, "field", "replay", game, "--verify"))
        require(verification["verified"], "Replay failed")
        events = [json.loads(line) for line in (game / "events.ndjson").read_bytes().splitlines()]
        self_events = [e for e in events if e["unitId"] == "A1"]
        require(any(e["reason"] == "received" for e in self_events), "Missing projected notices")
        require(any(e["reason"] == "no-chart" for e in self_events) != chart, "Chart bypass")
        require(any(e["reason"] == "toward-known" for e in self_events) == chart, "Wrong action")
        runs.append({"chart": chart, "states": verification["states"], "verified": True})
    require({entry["chart"] for entry in runs} == {True, False}, "Missing equipment variant")
    return {"checks": len(evidence["checks"]), "uniqueCaptures": len(names), "matches": runs}


def film(folder):
    rows = json.loads((folder / "shots.json").read_bytes())
    require(len(rows) == 600, "Wrong number of poses")
    video = folder / "ParallaxFront-exercise.mp4"
    full = video.is_file()
    hashes, shots = set(), []
    for index, name in enumerate(["A1", "A2", "A3", "A5", "A4"]):
        segment = rows[120 * index:120 * (index + 1)]
        poses = []
        png(folder / ("take-%04d.png" % (120 * index + 60)), *( (1920, 1080) if full else (960, 540) ))
        for offset, row in enumerate(segment):
            i = offset + 120 * index
            require(row["id"] == name and row["frame"] == i and row["aboveGround"] >= .44, f"Shot {i}")
            position = tuple(row["subject" + key] for key in "XYZ")
            camera = tuple(row[key] for key in "xyz")
            require(all(map(isfinite, position + camera)) and 1 < dist(position, camera) < 55, f"Camera {i}")
            poses.append(position)
            if full or offset % 15 == 0 or offset == 119:
                image = (folder / ("take-%04d.jpg" % i)).read_bytes()
                require(image.startswith(b"\xff\xd8") and len(image) > 35_000, f"Empty image {i}")
                hashes.add(sha256(image).digest())
        steps = [dist(a, b) for a, b in zip(poses, poses[1:])]
        require(min(steps) > .02 and max(steps) < 3.2, f"Stationary model or jump in {name}")
        shots.append(dict(id=name, metres=round(sum(steps), 2), minEyeHeight=round(min(r["aboveGround"] for r in segment), 3)))
    require(len(hashes) == (600 if full else 45), "Frozen frame")
    pcm = array("h", (folder / "stereo.pcm").read_bytes())
    if sys.byteorder == "big":
        pcm.byteswap()
    require(len(pcm) == 48000 * 20 * 2 and max(map(abs, pcm)) < 32767, "Incorrect stereo PCM")
    rms = [round(sqrt(sum(x*x for x in pcm[side::2]) / (len(pcm) / 2)), 2) for side in range(2)]
    require(min(rms) > 100 and pcm[0::2] != pcm[1::2], "Missing stereo sound")
    if full:
        streams = json.loads(run("ffprobe", "-v", "error", "-count_frames", "-show_streams",
                                 "-print_format", "json", video))["streams"]
        v, a = streams
        require((v["width"], v["height"], v["codec_name"], int(v["nb_read_frames"]), v["avg_frame_rate"])
                == (1920, 1080, "h264", 600, "30/1"), "Incorrect video stream")
        require((a["codec_name"], a["channels"], a["sample_rate"]) == ("aac", 2, "48000")
                and abs(float(a["duration"]) - 20) < .03, "Incorrect audio stream")
        run("ffmpeg", "-nostdin", "-loglevel", "error", "-xerror", "-i", video, "-map", "0", "-f", "null", "-")
    return dict(fullHD=full, frames=len(hashes), stereoRms=rms, shots=shots)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--cli", type=Path, default=ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli")
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    data = (interactive(args.folder, args.cli.resolve()) if (args.folder / "exercise.json").is_file()
            else film(args.folder))
    with (args.out or args.folder / "verification.json").open("x", encoding="utf8") as stream:
        json.dump(dict(passed=True, **data), stream, indent=2)
        stream.write("\n")
    print(json.dumps(data))
