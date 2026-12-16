"""Verify a --measure-view run against the headless release CLI. Do not infer hardware GPU speeds."""

import argparse
import hashlib
from tempfile import TemporaryDirectory
import json
import math
from pathlib import Path
import statistics
import subprocess
import sys


ROOT = Path(__file__).resolve().parents[1]
RELEASE = ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"


def require(valid, message):
    if not valid:
        raise ValueError(message)


def check(file, cli):
    report = json.loads(file.read_bytes())
    require(report["configuration"] == "Release" and not report["recording"], "Expected release, no recording")
    command = [str(cli.resolve())] if cli else ["dotnet", str(RELEASE)]
    # Match the GUI's installed recipe, including its scenario ID. Supplying generation
    # parameters would produce a new, separately named map even when both seeds are 42.
    with TemporaryDirectory() as directory:
        dest = Path(directory)
        scenario, trace = dest / "installed.json", dest / "trace.ndjson"
        subprocess.run(command + ["field", "generate", "--preset", "integrated", "--out", str(scenario)],
                       check=True, stdout=subprocess.DEVNULL)
        headless = json.loads(subprocess.check_output(command + [
            "field", "run", "--preset", "integrated", "--trace", str(trace), "--out", str(dest / "match")]))
        content = json.loads(scenario.read_bytes())
        require(headless["scenarioId"] == content["scenarioId"], "Unexpected recipe")
        states = hashlib.sha256()
        rows = trace.read_bytes().splitlines()
        for i, data in enumerate(rows):
            row = json.loads(data)
            require(row["tick"] == row["state"]["tick"] == i, "Missing simulation tick in CLI")
            state = json.dumps(row["state"], separators=(",", ":")).encode()
            require(hashlib.sha256(state).hexdigest() == row["sha256"], "CLI state digest mismatch")
            states.update(state + b"\n")
        headless.update(generation=content["generation"], matchSeed=content["matchSeed"],
                        unitCount=len(content["roster"]), scenarioHash=hashlib.sha256(scenario.read_bytes()).hexdigest(),
                        tickHz=10, stateTraceSha256=states.hexdigest(), states=len(rows))
    for key in ("build", "generation", "matchSeed", "scenarioHash"):
        require(report[key] == headless[key], f"Different {key} between CLI and desktop")
    require(report["units"] == headless["unitCount"], "Different roster sizes")
    require(len(report["samples"]) == 9, "Expected nine render trials")
    modes = {}
    for mode in ("Standard", "Light", "High"):
        trials = [t for t in report["samples"] if t["quality"] == mode]
        require(sorted(t["trial"] for t in trials) == [1, 2, 3], f"Missing {mode} trial")
        for trial in trials:
            for key in ("states", "stateTraceSha256", "result"):
                require(trial[key] == headless[key], f"Different {key} in {mode} run {trial['trial']}")
            require(trial["low"] < 20 and trial["high"] > 500, "Incomplete camera travel")
            frames, elapsed = trial["framesMs"], trial["elapsedSeconds"]
            require(frames and all(0 < t < 100000 for t in frames), "Invalid frame times")
            require(math.isclose(sum(frames) * .001, elapsed, abs_tol=.001), "Incorrect timing sum")
            require(math.isclose(len(frames) / elapsed, trial["fps"]), "Incorrect frame rate")
            require(math.isclose(headless["result"]["tick"] / (headless["tickHz"] * elapsed),
                                 trial["speed"]), "Incorrect simulation rate")
        frames = sorted(value for t in trials for value in t["framesMs"])
        modes[mode] = dict(frames=len(frames), medianMs=statistics.median(frames),
                           p95Ms=frames[math.ceil(.95 * len(frames)) - 1],
                           medianFps=statistics.median(t["fps"] for t in trials),
                           medianSpeed=statistics.median(t["speed"] for t in trials),
                           peakProcessBytes=max(t["peakWorkingSetBytes"] for t in trials))
    return dict(passed=True, build=report["build"], adapter=report["adapter"], modes=modes,
                stateTraceSha256=headless["stateTraceSha256"], statesPerTrial=headless["states"],
                verifiedStates=headless["states"] * len(report["samples"]))


def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("view", type=Path)
    args.add_argument("--cli", type=Path, help="Release native executable")
    args.add_argument("--out", type=Path, help="New JSON file")
    opts = args.parse_args()
    try:
        summary = json.dumps(check(opts.view, opts.cli), ensure_ascii=False, indent=2)
        if opts.out:
            with opts.out.open("x", encoding="utf-8") as target:
                target.write(summary + "\n")
        print(summary)
        return 0
    except (OSError, ValueError, TypeError, KeyError, subprocess.CalledProcessError) as error:
        print(error, file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
