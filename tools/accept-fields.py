"""Check generated survey grids, state traces and replay with an isolated CLI."""

import argparse
from hashlib import sha256
from itertools import zip_longest
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory


ROOT = Path(__file__).resolve().parents[1]
RELEASE = ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"
LAYERS = {"ground": {"ground", "air"}, "sea": {"air", "surface", "underwater"},
          "integrated": {"ground", "surface", "underwater", "air"}}


def check(condition, detail):
    if not condition:
        raise ValueError(detail)


def read(path):
    return json.loads(path.read_bytes())


def compact(data):
    return json.dumps(data, separators=(",", ":")).encode("ascii")


def digest(path):
    result = sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            result.update(block)
    return result.hexdigest()


def runtime_copy(entry, target):
    # Copy only adjacent runtime files. In particular, no content, examples or profile folders.
    target.mkdir()
    for file in entry.parent.iterdir():
        if file.is_file() and (file == entry or file.suffix in {".dll", ".so", ".dylib"}
                               or file.name.endswith((".deps.json", ".runtimeconfig.json"))):
            shutil.copy2(file, target / file.name)
    check(not (target / "content").exists(), "The replay runtime must not contain installed packs.")
    return target / entry.name


def command(entry, native, root, report, isolated=False):
    data = str(root / "user-data")
    env = dict(os.environ, HOME=data, XDG_DATA_HOME=data, APPDATA=data, LOCALAPPDATA=data,
               DOTNET_CLI_HOME=data, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    cli = [str(entry)] if native else ["dotnet", str(entry)]

    def run(*args, exit_code=0):
        arguments = [os.path.relpath(a, root) if isinstance(a, Path) else str(a) for a in args]
        invocation = {"runtime": "detached" if isolated else "installed",
                      "args": arguments, "expectedExit": exit_code}
        report["commands"].append(invocation)
        proc = subprocess.run([*cli, *arguments], cwd=root, capture_output=True, timeout=90,
                              env=env, text=True, encoding="utf-8")
        invocation["exitCode"] = proc.returncode
        payload = proc.stdout if proc.returncode == 0 else proc.stderr
        invocation["result"] = json.loads(payload)
        check(proc.returncode == exit_code,
              f"{arguments[:2]} expected exit {exit_code}, got {proc.returncode}")
        return invocation["result"]

    return run


def valid_position(scenario, unit):
    grid, region = scenario["map"], scenario["regions"]
    x, y, z = (unit["position"][axis] for axis in ("x", "y", "z"))
    if not (0 <= x < grid["width"] and 0 <= z < grid["depth"]):
        return False
    i = z * grid["width"] + x
    height, sea = grid["heights"][i], grid["seaLevel"]
    layer = unit["layer"]
    if layer == "ground":
        return region["ground"][i] and sea < height == y
    if layer == "air":
        return region["air"][i] and max(height, sea) < y <= region["airCeiling"]
    if layer == "surface":
        return region["surface"] and height <= sea == y
    return layer == "underwater" and region["underwater"] and height < y < sea


def verify_trace(record, trace, scenario, result):
    initial, header = read(record / "initial.json"), read(record / "match.json")
    check(header["formatVersion"] == 3 and header["ruleset"] == "survey-v1", "Wrong recording format")
    check(initial["scenario"] == scenario, "The CLI regenerated or changed the saved grid")
    check(header["matchId"] == result["matchId"], "Wrong match ID")
    files = {p.relative_to(record).as_posix(): digest(p) for p in record.rglob("*")
             if p.is_file() and p != record / "match.json"}
    check(header["files"] == files, "Recording files and header hashes differ")
    check((record / "inputs.ndjson").stat().st_size == 0, "Unexpected match input")
    points = {int(p.stem): read(p) for p in (record / "snapshots").glob("*.json")}
    check(0 in points and len(points) > 1, "Missing persisted checkpoints")
    final = result["result"]["tick"]
    preset = scenario["generation"]["preset"]
    unit_ids = sorted(u["id"] for u in scenario["roster"])
    hashes = []
    tick = -1
    with trace.open("rb") as lines:
        for tick, line in enumerate(lines):
            row = json.loads(line)
            state = row["state"]
            check(state["tick"] == row["tick"] == tick, f"Non-contiguous trace at tick {tick}")
            check(sha256(compact(state)).hexdigest() == row["sha256"], f"Bad state hash at tick {tick}")
            if tick in points:
                point = points[tick]
                check(point["state"] == state, f"Snapshot differs from live state at tick {tick}")
                check(point["inputCursor"] == 0 and point["nextPhaseIndex"] == 0, "Unexpected phase cursor")
                check(point["terrainSeed"] == scenario["generation"]["seed"]
                      and point["matchSeed"] == scenario["matchSeed"], "Lost seeds")
            if tick == 0:
                check(state == initial["state"], "Initial state and tick 0 differ")
            check(state["result"] == (result["result"] if tick == final else None), f"Wrong result at tick {tick}")
            check([u["id"] for u in state["units"]] == unit_ids, f"Unexpected units at tick {tick}")
            check({u["layer"] for u in state["units"]} == LAYERS[preset], f"Unexpected layers at tick {tick}")
            check(all(valid_position(scenario, u) for u in state["units"]), f"Out of domain at tick {tick}")
            for unit in state["units"]:
                check(all(n["recipient"] == unit["id"] and n["created"] <= n["due"] <= tick
                          for n in unit["known"]), f"Invalid delivery at tick {tick}")
            check(all(n["due"] > tick for n in state["pending"]), f"Overdue delivery at tick {tick}")
            if tick % 10 == 0 or tick == final:
                hashes.append({"tick": tick, "sha256": row["sha256"]})
    check(hashes and hashes[-1]["tick"] == final and tick == final, "Trace length differs from final tick")
    check([json.loads(line) for line in (record / "checks.ndjson").read_bytes().splitlines()] == hashes,
          "Checkpoints differ from actual states")
    check(state["teams"] == result["teams"], "Final scores differ")
    events = [json.loads(line) for line in (record / "events.ndjson").read_bytes().splitlines()]
    check(len({e["tick"] for e in events if e["reason"] == "open"}) >= 2, "No later task publication")
    for team in state["teams"]:
        points = sum(e["points"] for e in events if e["reason"] == "point" and e["teamId"] == team["id"])
        check(points == team["score"], "Recorded points do not add up")
    return {"states": final + 1, "checks": len(hashes), "events": len(events), "traceSha256": digest(trace),
            "result": result["result"], "teams": result["teams"]}


def generate_and_record(entry, native, out, report):
    with TemporaryDirectory(dir=out) as folder:
        root = Path(folder)
        run = command(entry, native, root, report)
        content = entry.parent / "content"
        for pack in ("pf.base", "pf.survey"):
            shutil.copytree(content / "mods" / pack, root / "mods" / pack)
        for preset in LAYERS:
            profile = shutil.copyfile(content / "profiles" / f"{preset}.json", root / f"{preset}.json")
            options = ["--root", root / "mods", "--profile", profile]
            lock = out / f"{preset}.lock.json"
            scenario = out / f"{preset}.json"
            trace, record = out / f"{preset}.ndjson", out / preset
            resolved = run("field", "mods", "validate", *options, "--lock", lock)
            check(resolved == read(lock) and [p["id"] for p in resolved["packs"]] == ["pf.base", "pf.survey"],
                  "Pack resolution differs")
            generated = run("field", "generate", "--preset", preset, "--out", scenario)
            saved = read(scenario)
            check(generated["valid"] and generated["units"] == 8 and generated["generation"]["preset"] == preset,
                  f"Invalid {preset} scenario")
            check(generated == run("field", "validate", scenario), "Generating and loading differ")
            check(generated["scenarioHash"] == digest(scenario), "Incorrect generated scenario hash")
            check(generated["terrainHash"] == sha256(compact(saved["map"])).hexdigest(), "Bad terrain hash")
            result = run("field", "run", *options, "--trace", trace, "--out", record)
            check(read(record / "mods.lock.json") == resolved, "Recording differs from selected packs")
            report["cases"][preset] = verify_trace(record, trace, saved, result)
            report["cases"][preset]["terrainHash"] = generated["terrainHash"]

        # Change an unoccupied cell while preserving the recipe and the shape of the land.
        saved = read(out / "integrated.json")
        grid = saved["map"]
        occupied = {p["position"]["x"] + grid["width"] * p["position"]["z"]
                    for p in saved["slots"] + saved["roster"]}
        index = next(i for i, land in enumerate(grid["land"]) if land and i not in occupied)
        grid["heights"][index] += 1
        saved["environment"] = {"hour": 18, "weather": "rain"}
        saved["roster"][0].update(fixed=True, delayTicks=17)
        edited = out / "edited.json"
        edited.write_bytes(compact(saved))
        loaded = run("field", "validate", edited)
        baseline = report["cases"]["integrated"]
        check(loaded["terrainHash"] == sha256(compact(grid)).hexdigest()
              and loaded["terrainHash"] != baseline["terrainHash"], "Edited terrain was not preserved")
        record, trace = out / "edited", out / "edited.ndjson"
        result = run("field", "run", "--scenario", edited, "--out", record, "--trace", trace)
        report["cases"]["edited"] = verify_trace(record, trace, saved, result)
        report["cases"]["edited"]["terrainHash"] = loaded["terrainHash"]
        check(report["cases"]["edited"]["traceSha256"] != baseline["traceSha256"],
              "Saved delay edit did not change the trace")
        error = run("field", "run", "--scenario", edited, "--seed", "7", "--out", root / "mixed", exit_code=2)
        check(error["code"] == "USAGE" and not (root / "mixed").exists(), "Mixed scenario sources accepted")

        bad = root / "disabled.json"
        saved["regions"]["underwater"] = False
        bad.write_bytes(compact(saved))
        check(run("field", "validate", bad, exit_code=2)["code"] == "DOMAIN", "Disabled domain accepted")
        run("field", "run", "--scenario", bad, "--out", root / "invalid", exit_code=2)
        check(not (root / "invalid").exists(), "Invalid input produced a recording")
        before = {p: digest(p) for p in record.rglob("*") if p.is_file()}
        run("field", "run", "--scenario", edited, "--out", record, exit_code=4)
        check(before == {p: digest(p) for p in record.rglob("*") if p.is_file()}, "Overwrote existing recording")
        run("validate", edited, exit_code=2)
        run("replay", record, "--verify", exit_code=3)
        run("run", "--out", root / "p0")
        run("field", "replay", root / "p0", "--verify", exit_code=3)
        p0 = run("replay", root / "p0", "--verify")
        check(p0["verified"] and p0["states"] == 91, "Marker-v1 regression")
        report["markerStates"] = p0["states"]
        output_paths(root, run, record)


def output_paths(root, run, record):
    def snapshot():
        return {p: digest(p) if p.is_file() else None for folder in (record, root / "p0")
                for p in folder.rglob("*")}

    before = snapshot()
    for command in (("run",), ("field", "run", "--auto", "A")):
        for output, trace in (("reject", "reject/trace"), ("reject/child", "reject"), ("reject", "reject")):
            error = run(*command, "--out", output, "--trace", trace, exit_code=2)
            check(error["code"] == "PATH" and not list(root.glob("reject*")),
                  "Overlapping outputs were not rejected before setup")
    for args in (("field", "replay", record, "--verify", "--trace", record / "new/trace"),
                 ("field", "run", "--out", "p0/content/new"),
                 ("run", "--out", "reject", "--trace", record / "new/trace"),
                 ("field", "mods", "validate", "--lock", "p0/new/lock"),
                 ("field", "empty", "--width", 12, "--depth", 12, "--out", record / "new/grid")):
        check(run(*args, exit_code=2)["code"] == "PATH", "Recording accepted a new output")
    check(before == snapshot() and not list(root.glob("reject*")), "Protected recording or output changed")


def replay_without_packs(entry, native, out, report):
    with TemporaryDirectory(dir=out) as folder:
        root = Path(folder)
        isolated = runtime_copy(entry, root / "runtime")
        run = command(isolated, native, root, report, isolated=True)
        for case, summary in report["cases"].items():
            detached = shutil.copytree(out / case, root / case)
            trace = root / f"{case}.ndjson"
            replay = run("field", "replay", detached, "--verify", "--trace", trace)
            check(replay["verified"] and replay["matchId"] == read(detached / "match.json")["matchId"]
                  and replay["states"] == summary["states"] and replay["result"] == summary["result"]
                  and replay["teams"] == summary["teams"], f"Detached replay mismatch for {case}")
            with (out / f"{case}.ndjson").open("rb") as expected, trace.open("rb") as actual:
                for tick, (a, b) in enumerate(zip_longest(expected, actual)):
                    check(a == b, f"{case} replay first differs at tick {tick}")
            summary["detachedReplay"] = True

        palette = root / "ground/content/pf.base/palettes/standard.json"
        palette.write_bytes(palette.read_bytes() + b" ")
        mismatch = run("field", "replay", root / "ground", "--verify", exit_code=3)
        check(mismatch["code"] == "REPLAY_MISMATCH", "Changed content accepted")
        report["corruptPackTarget"] = mismatch["target"]

        # Test semantic checking too. The changed checkpoint has a matching outer file digest.
        record = root / "integrated"
        checks = record / "checks.ndjson"
        rows = checks.read_bytes().splitlines()
        bad = json.loads(rows[1])
        bad["sha256"] = "0" * 64
        rows[1] = compact(bad)
        checks.write_bytes(b"\n".join(rows) + b"\n")
        header = read(record / "match.json")
        header["files"]["checks.ndjson"] = digest(checks)
        (record / "match.json").write_bytes(compact(header))
        mismatch = run("field", "replay", record, "--verify", exit_code=3)
        check(mismatch["target"] == "checks.ndjson" and mismatch["tick"] == bad["tick"],
              "The first bad checkpoint was not identified")
        report["firstBadTick"] = mismatch["tick"]
        rows[1] = compact({"tick": bad["tick"]})
        checks.write_bytes(b"\n".join(rows) + b"\n")
        header["files"]["checks.ndjson"] = digest(checks)
        (record / "match.json").write_bytes(compact(header))
        malformed = run("field", "replay", record, "--verify", exit_code=3)
        check(malformed["target"] == "checks.ndjson" and malformed["tick"] == bad["tick"]
              and malformed["actual"] == "malformed row", "Malformed checkpoint misreported as a phase error")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True, help="New evidence directory")
    parser.add_argument("--cli", type=Path, help="Native CLI executable instead of the Release DLL")
    args = parser.parse_args()
    native = args.cli is not None
    entry = args.cli.resolve() if native else RELEASE
    out = args.out.resolve()
    try:
        out.mkdir(parents=True, exist_ok=False)
    except OSError as exc:
        parser.error(str(exc))
    report = {"passed": False, "native": native, "cases": {}, "commands": []}
    try:
        generate_and_record(entry, native, out, report)
        replay_without_packs(entry, native, out, report)
        report["totalStates"] = sum(case["states"] for case in report["cases"].values())
        report["passed"] = True
    except (OSError, ValueError, KeyError, TypeError, StopIteration, subprocess.SubprocessError) as exc:
        report["error"] = f"{type(exc).__name__}: {exc}"
    finally:
        data = json.dumps(report, indent=2, ensure_ascii=False) + "\n"
        (out / "report.json").write_text(data, encoding="utf-8")
        print(data, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
