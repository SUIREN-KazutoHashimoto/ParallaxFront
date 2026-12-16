"""Release field timings. Each trial uses a new process and one unmeasured full-match warmup."""

import argparse
from math import ceil, isclose
import json
import os
from pathlib import Path
from statistics import median
import subprocess
import sys
from tempfile import TemporaryDirectory


RELEASE = Path(__file__).resolve().parents[1] / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"
# Width, depth, units per team, air width, air depth. Only one parameter changes from baseline.
CASES = {"baseline": (48, 32, 4, 48, 32), "units": (48, 32, 8, 48, 32), "width": (64, 32, 4, 48, 32),
         "depth": (48, 48, 4, 48, 32), "air": (48, 32, 4, 24, 32)}
# Largest supported map. Share the terrain and vary only the requested number of units per team.
SCALE = {f"scale-{count * 2}": (128, 128, count, 128, 128) for count in (4, 16, 64, 128, 256)}
MACHINE = ("build", "configuration", "runtime", "os", "architecture", "cpu", "logicalProcessors",
           "gcAvailableBytes", "timerHz", "tickHz", "rendering", "warmupMatches")
CONTENT = ("generation", "matchSeed", "ruleset", "unitCount", "taskCount", "groundCells", "airWidth", "airDepth",
           "airCells", "terrainHash", "scenarioHash", "states", "stateTraceSha256", "result")
METHOD = {
    "scope": "Measured workloads only. These samples do not establish product limits.",
    "process": "One Release CLI process per trial. Each uses the same generated scenario for one full warmup and one measured match.",
    "grid": "The width and depth cases regenerate the ground at fixed seeds. The centered air mask keeps its area. The air case retains the baseline terrain.",
    "tick": "Stopwatch nanoseconds for each FieldSession.SingleStep after tick 0, including in-memory checkpoints and any recording callbacks. Median and nearest-rank p95 pool all measured ticks in that case and mode.",
    "elapsed": "Wall milliseconds from session creation through finish and any verified commit. Excludes generation, warmup, diagnostic hashing, file sizing and cleanup. Trial times are summarized by their median.",
    "setup": "Milliseconds creating the session, any FieldRecording and initial files, and preparing tick stepping.",
    "update": "Sum of individual update intervals, in milliseconds. Total elapsed also includes timing and state reference bookkeeping.",
    "commit": "Milliseconds inside FieldRecording.Commit including the verification replay and final rename. Zero with recording off.",
    "factor": "Simulated seconds divided by elapsed seconds including setup and commit. Aggregated using median elapsed time.",
    "memory": "Maximum process peak working set in bytes through the measured run. Includes runtime, warmup and immutable state references retained for validation.",
    "recording": "Sum of committed file lengths in bytes including frozen dependencies and checkpoints. Trial recordings retained under recordings/.",
    "agreement": "SHA-256 of one compact state JSON plus LF per tick, including tick 0 and final state. Computed after timing. Must match warmup and all repetitions of both modes for each case."
}


class Failure(Exception):
    pass


def require(ok, message):
    if not ok:
        raise Failure(message)


def p95(values):
    return sorted(values)[ceil(.95 * len(values)) - 1]


def sample(cli, env, out, case, record, index, dimensions):
    w, d, count, aw, ad = dimensions
    key = f"{case}-{'record' if record else 'memory'}-{index:02}"
    command = [*cli, "field", "measure", "--preset", "integrated", "--width", str(w), "--depth", str(d),
               "--count", str(count), "--air-width", str(aw), "--air-depth", str(ad), "--seed", "42",
               "--match-seed", "42"]
    destination = "recordings/" + key
    if record:
        command.extend(["--record", destination])
    proc = subprocess.run(command, cwd=out, env=env, timeout=180, capture_output=True)
    require(proc.returncode == 0, f"{key} CLI exit {proc.returncode}")
    data = json.loads(proc.stdout)
    recipe, ticks = data["generation"], data["tickNs"]
    require(data["configuration"] == "Release" and not data["rendering"] and data["warmupMatches"] >= 1,
            f"{key} incorrect timing configuration")
    require((recipe["width"], recipe["depth"], data["unitCount"], data["airWidth"], data["airDepth"])
            == (w, d, 2 * count, aw, ad) and data["airCells"] == aw * ad
            and recipe["seed"] == data["matchSeed"] == 42, f"{key} wrong scenario")
    require(len(ticks) == data["result"]["tick"] == data["states"] - 1 and min(ticks) >= 0 and max(ticks) > 0,
            f"{key} incomplete tick timing")
    require(data["medianTickNs"] == median(ticks) and data["p95TickNs"] == p95(ticks)
            and isclose(sum(ticks) * 1e-6, data["updateMs"]) and data["peakWorkingSetBytes"] > 0
            and data["elapsedMs"] >= data["updateMs"] + data["setupMs"] + data["commitMs"]
            and isclose(data["realtimeFactor"], len(ticks) * 1000 / data["tickHz"] / data["elapsedMs"]),
            f"{key} inconsistent metrics")
    size = sum(f.stat().st_size for f in (out / destination).rglob("*") if f.is_file())
    require(data["recording"] == record == (size > 0) == (data["commitMs"] > 0)
            and data["recordingBytes"] == size, f"{key} wrong recording size or mode")
    data["sample"] = "samples/" + key + ".json"
    (out / data["sample"]).write_bytes(proc.stdout)
    return data


def aggregate(rows):
    ticks = [tick for row in rows for tick in row["tickNs"]]
    elapsed = median(row["elapsedMs"] for row in rows)
    return {"recording": rows[0]["recording"], "trials": len(rows), "measuredTicks": len(ticks),
            "medianTickNs": median(ticks), "p95TickNs": p95(ticks), "medianElapsedMs": elapsed,
            "medianSetupMs": median(row["setupMs"] for row in rows),
            "medianUpdateMs": median(row["updateMs"] for row in rows),
            "medianCommitMs": median(row["commitMs"] for row in rows),
            "peakWorkingSetBytes": max(row["peakWorkingSetBytes"] for row in rows),
            "medianRecordingBytes": median(row["recordingBytes"] for row in rows),
            "realtimeFactor": (rows[0]["states"] - 1) * 1000 / rows[0]["tickHz"] / elapsed,
            "samples": [row["sample"] for row in rows]}


def measure(cli, out, env, repeats, report, scale=False):
    matrix = {**CASES, **SCALE} if scale else CASES
    (out / "samples").mkdir()
    samples = {case: {False: [], True: []} for case in matrix}
    # Interleave modes, reversing the order on alternating trials to reduce order effects.
    for index in range(1, repeats + 1):
        for case in matrix:
            for record in ((False, True) if index % 2 else (True, False)):
                data = sample(cli, env, out, case, record, index, matrix[case])
                hardware = {k: data[k] for k in MACHINE}
                require(report.setdefault("environment", hardware) == hardware, "Runtime environment changed")
                inputs = {k: data[k] for k in CONTENT}
                require(report["cases"].setdefault(case, inputs) == inputs, f"{case} input or state mismatch")
                samples[case][record].append(data)
    cases = report["cases"]
    require(cases["air"]["terrainHash"] == cases["baseline"]["terrainHash"] == cases["units"]["terrainHash"],
            "Unit or air mask changes altered baseline terrain")
    if scale:
        require(len({cases[k]["terrainHash"] for k in SCALE}) == 1, "Unit count altered the large terrain")
    for case, modes in samples.items():
        cases[case]["modes"] = [aggregate(rows) for rows in modes.values()]
        report["checks"].append({"case": case, "passed": True, "matchingTrials": repeats * 2,
                                 "comparedStates": cases[case]["states"] * repeats * 2})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, help="Native Release executable instead of the Release DLL")
    parser.add_argument("--out", type=Path, required=True, help="New evidence directory")
    parser.add_argument("--repeats", type=int, default=3, help="Trials per case and recording mode, minimum 3")
    parser.add_argument("--scale", action="store_true", help="Add 128 x 128 maps with 8 to 512 units in total")
    args = parser.parse_args()
    if args.repeats < 3:
        parser.error("At least 3 trials per condition are required.")
    cli = [str(args.cli.resolve())] if args.cli else ["dotnet", str(RELEASE)]
    out = args.out.resolve()
    try:
        out.mkdir(parents=True, exist_ok=False)
    except OSError:
        parser.error("Choose an unused writable directory.")
    report = {"passed": False, "native": bool(args.cli), "repeats": args.repeats, "method": METHOD,
              "cases": {}, "checks": []}
    try:
        with TemporaryDirectory(dir=out) as home:
            env = dict(os.environ, HOME=home, APPDATA=home, LOCALAPPDATA=home, XDG_DATA_HOME=home, DOTNET_CLI_HOME=home,
                       DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
            measure(cli, out, env, args.repeats, report, args.scale)
        report["passed"] = True
    except Failure as exc:
        report["error"] = str(exc)
    except Exception as exc:
        report["error"] = type(exc).__name__
    text = json.dumps(report, indent=2) + "\n"
    (out / "report.json").write_text(text, encoding="utf-8")
    print(text, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
