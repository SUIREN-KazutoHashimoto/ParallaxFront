"""Check the camera path, full-HD Godot capture, two-channel mix and final encoded movie."""

import argparse
import array
import hashlib
import json
import math
from pathlib import Path
import struct
import subprocess
import sys


FPS = 30
DURATION = 24
SAMPLES = 48000
FRAMES = DURATION * FPS
SIZE = (1920, 1080)


def require(condition, message):
    if not condition:
        raise ValueError(message)


def camera_report(directory):
    data = (directory / "camera.json").read_bytes()
    rows = json.loads(data)
    require(len(rows) == FRAMES, "Missing camera samples")
    points = []
    headings = []
    above = []
    for frame, row in enumerate(rows):
        require(row["frame"] == frame, f"Out-of-sequence frame {frame}")
        require(all(math.isfinite(v) for v in row.values()), f"Non-finite coordinate at {frame}")
        require(abs(row["tick"] - (54.5 + frame * 5 / FPS)) < .0001, f"Clock mismatch at {frame}")
        points.append((row["x"], row["y"], row["z"]))
        headings.append(row["heading"])
        above.append(row["aboveGround"])
    require(.449 <= min(above) <= above[0] <= .451 and max(above) > 660 and above[-1] < 4.5,
            "Incomplete ground to sky to water flight")
    max_move = max(math.dist(a, b) for a, b in zip(points, points[1:]))
    max_turn = max(abs((a - b + 180) % 360 - 180) for a, b in zip(headings, headings[1:]))
    require(max_move < 7 and max_turn < 2, "Abrupt position or heading change")
    return dict(samples=len(points), firstTick=rows[0]["tick"], lastTick=rows[-1]["tick"],
                minHeightMetres=min(above), maxHeightMetres=max(above), finalHeightMetres=above[-1],
                maxStepMetres=max_move, maxStepDegrees=max_turn, sha256=hashlib.sha256(data).hexdigest())


def frames_report(directory, stills):
    expected = set(range(0, FRAMES, FPS // 2 if stills else 1)) | {FRAMES - 1}
    paths = sorted(directory.glob("flight-*.png"))
    require([p.name for p in paths] == [f"flight-{i:04d}.png" for i in sorted(expected)], "Missing or extra PNG")
    digests = []
    for file in paths:
        data = file.read_bytes()
        require(data[:8] == b"\x89PNG\r\n\x1a\n" and struct.unpack(">II", data[16:24]) == SIZE,
                f"Incorrect size or format in {file.name}")
        digests.append(hashlib.sha256(data).digest())
    require(len(set(digests)) == len(paths), "Repeated frame")
    return dict(images=len(paths), width=SIZE[0], height=SIZE[1],
                sha256OfFrameHashes=hashlib.sha256(b"".join(digests)).hexdigest())


def sound(data):
    require(len(data) == SAMPLES * DURATION * 4, "Incorrect stereo sample count")
    samples = array.array("h", data)
    if sys.byteorder == "big":
        samples.byteswap()
    left, right = samples[::2], samples[1::2]
    require(left != right, "Mono output")
    def levels(values):
        peak = max(-min(values), max(values))
        rms = math.sqrt(sum(v * v for v in values) / len(values))
        require(0 < rms < peak < 32767, "Silent or clipped sound")
        return dict(peakDBFS=20 * math.log10(peak / 32768), rmsDBFS=20 * math.log10(rms / 32768))
    return dict(sampleRate=SAMPLES, samplesPerChannel=len(left), left=levels(left), right=levels(right))


def encoded(movie):
    result = subprocess.check_output(["ffprobe", "-v", "error", "-count_frames", "-show_streams",
                                      "-print_format", "json", movie])
    streams = json.loads(result)["streams"]
    require(len(streams) == 2, "Expected one video and one audio stream")
    video, audio = streams
    require(video["codec_name"] == "h264" and video["pix_fmt"] == "yuv420p" and
            (video["width"], video["height"]) == SIZE and video["avg_frame_rate"] == f"{FPS}/1" and
            int(video["nb_read_frames"]) == FRAMES, "Incorrect H.264 output")
    require(video.get("color_space") == video.get("color_primaries") == "bt709"
            and video.get("color_range") == "tv" and video.get("color_transfer") == "iec61966-2-1",
            "Missing BT.709 matrix, range or sRGB transfer metadata")
    require(audio["codec_name"] == "aac" and int(audio["sample_rate"]) == SAMPLES and
            audio["channels"] == 2, "Incorrect AAC output")
    require(all(abs(float(stream["duration"]) - DURATION) < .001 for stream in streams), "Length mismatch")
    # Decode both streams and fail on bitstream errors. AAC may pad up to the end of its final block.
    pcm = subprocess.check_output(["ffmpeg", "-nostdin", "-v", "error", "-xerror", "-i", movie,
                                   "-map", "0:v", "-f", "null", "-", "-map", "0:a", "-f", "s16le", "-"])
    expected = SAMPLES * DURATION * 4
    require(expected <= len(pcm) < expected + 4096, "Incomplete decoded audio")
    return dict(video="H.264", colorSpace=video["color_space"], transfer=video["color_transfer"],
                fps=FPS, frames=FRAMES, durationSeconds=DURATION, audio="AAC",
                stereo=sound(pcm[:expected]), sha256=hashlib.sha256(movie.read_bytes()).hexdigest())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--stills", action="store_true")
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    report = dict(camera=camera_report(args.folder), capture=frames_report(args.folder, args.stills),
                  mix=sound((args.folder / "stereo.pcm").read_bytes()))
    if not args.stills:
        report["movie"] = encoded(args.folder / "ParallaxFront-flight.mp4")
    report["passed"] = True
    output = json.dumps(report, indent=2)
    if args.out:
        with args.out.open("x", encoding="utf8") as handle:
            handle.write(output + "\n")
    print(output)


if __name__ == "__main__":
    main()
