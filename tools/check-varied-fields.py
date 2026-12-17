"""Rebuild, run and replay narrow, small, high-relief and boundary-seed maps with a release CLI."""

import argparse
import json
from pathlib import Path
import runpy
import subprocess
from tempfile import TemporaryDirectory


# Reuse the independent per-tick verifier for public layers, deliveries, scores and checkpoints.
oracle = runpy.run_path(str(Path(__file__).with_name("accept-fields.py")))
check, read, digest = (oracle[n] for n in ("check", "read", "digest"))


def exercise(cli, output):
    def run(*args, expected=0):
        p = subprocess.run([str(cli.resolve()), "field", *map(str, args)], capture_output=True, timeout=120)
        check(p.returncode == expected, f"field {args[0]} returned {p.returncode}, expected {expected}")
        return json.loads(p.stdout if not expected else p.stderr)

    cases, rejects = [], []
    for preset, land in (("ground", 100), ("sea", 0), ("integrated", 50)):
        for width, depth, relief, seed in ((12, 12, 2, 0), (12, 128, 24, 1), (128, 12, 18, 111),
                                           (64, 64, 9, 867), (65, 64, 16, 2026), (128, 128, 24, 2147483647)):
            options = ("--preset", preset, "--width", width, "--depth", depth, "--relief", relief,
                       "--seed", seed, "--match-seed", 2147483647 - seed, "--land", land)
            with TemporaryDirectory() as t:
                base = Path(t)
                spec, copy = base / "a.json", base / "b.json"
                info = run("generate", *options, "--out", spec)
                check(run("generate", *options, "--out", copy) == info and digest(spec) == digest(copy),
                      f"Generation differs for {options}")
                scene = read(spec)
                check(sum(scene["map"]["land"]) == (width * depth * land + 50) // 100,
                      "Unexpected land proportion")
                folder, trace, replay = base / "match", base / "trace.ndjson", base / "replay.ndjson"
                result = run("run", *options, "--out", folder, "--trace", trace)
                verdict = oracle["verify_trace"](folder, trace, scene, result)
                restored = run("replay", folder, "--verify", "--trace", replay)
                check(restored["verified"] and restored["states"] == verdict["states"]
                      and digest(trace) == digest(replay), "Replay differs")
                cases.append(dict(generation=scene["generation"], matchSeed=scene["matchSeed"],
                                  terrainHash=info["terrainHash"], **verdict))
                print(preset, width, depth, seed, verdict["states"], flush=True)
    for preset, args in (("ground", ("--land", 0)), ("sea", ("--land", 100)), ("integrated", ("--land", 100)),
                         ("integrated", ("--width", 12, "--depth", 12, "--count", 256))):
        with TemporaryDirectory() as t:
            file = Path(t) / "invalid.json"
            error = run("generate", "--preset", preset, *args, "--out", file, expected=2)
            check("CAPACITY" in json.dumps(error) and not file.exists(), "Impossible placement was not rejected")
            rejects.append(dict(preset=preset, options=args, code="CAPACITY"))
    report = dict(passed=True, matchedStates=sum(c["states"] for c in cases), cases=cases, rejected=rejects)
    with output.open("x", encoding="utf-8") as f:
        json.dump(report, f, indent=2, ensure_ascii=False)
        f.write("\n")
    print(len(cases), "generated maps,", report["matchedStates"], "states,", len(rejects), "expected rejections")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, required=True, help="Native executable from the extracted package")
    parser.add_argument("--out", type=Path, required=True, help="New report file")
    opts = parser.parse_args()
    exercise(opts.cli, opts.out)
