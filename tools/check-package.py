"""Inspect trusted local desktop exports, then smoke-test the extracted Linux build without a system SDK."""

import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import BadZipFile, ZipFile


ROOT = Path(__file__).resolve().parents[1]
HANDOFF = ROOT / "handoff"
# Deliberately invalid, never a usable credential. Do not inherit the user's key or OS session.
KEY_CANARY = "package check private marker 7248"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def digest(path):
    value = hashlib.sha256()
    with path.open("rb") as src:
        for block in iter(lambda: src.read(1024 * 1024), b""):
            value.update(block)
    return value.hexdigest()


def files(folder):
    return {p.relative_to(folder) for p in folder.rglob("*") if p.is_file()}


def extract(archive, directory):
    # zipfile.extractall does not restore executable permissions on Linux.
    seen = set()
    with ZipFile(archive) as package:
        for entry in package.infolist():
            name = entry.filename
            parts = name.split("/")
            mode = entry.external_attr >> 16
            require(parts[0] == "ParallaxFront" and len(parts) > 1 and not {"", ".", ".."}.intersection(parts)
                    and "\\" not in name and ":" not in name and name.casefold() not in seen
                    and stat.S_ISREG(mode), f"Unexpected path or type: {name}")
            seen.add(name.casefold())
            target = directory / name
            target.parent.mkdir(parents=True, exist_ok=True)
            with package.open(entry) as src, target.open("xb") as dest:
                shutil.copyfileobj(src, dest, 1024 * 1024)
            target.chmod(mode & 0o755)
    return directory / "ParallaxFront"


def architecture(path, elf=False, allow_anycpu=False):
    with path.open("rb") as f:
        header = f.read(64)
        if elf:
            require(header[:6] == b"\x7fELF\x02\x01" and header[18:20] == b"\x3e\x00",
                    f"Expected x86-64 ELF: {path.name}")
            return
        require(header[:2] == b"MZ", f"Missing PE header: {path.name}")
        offset = int.from_bytes(header[60:64], "little")
        f.seek(offset)
        pe = f.read(26)
        require(pe[:4] == b"PE\0\0", f"Invalid PE: {path.name}")
        # Shared managed libraries use the portable PE32 CLR header on both platforms.
        if allow_anycpu and pe[4:6] == b"\x4c\x01" and pe[24:26] == b"\x0b\x01":
            f.seek(offset + 24 + 96 + 14 * 8)
            require(int.from_bytes(f.read(4), "little") != 0, f"Missing CLR directory: {path.name}")
            return
        require(pe[4:6] == b"\x64\x86" and pe[24:26] == b"\x0b\x02", f"Expected AMD64 PE32+: {path.name}")


def verify_runtime(folder, assembly, rid):
    config = json.loads((folder / f"{assembly}.runtimeconfig.json").read_bytes())["runtimeOptions"]
    framework, = config["includedFrameworks"]
    version = framework["version"]
    require(config["tfm"] == "net10.0" and framework["name"] == "Microsoft.NETCore.App"
            and version.startswith("10."), f"Expected a self-contained .NET 10 runtime in {assembly}")
    deps = json.loads((folder / f"{assembly}.deps.json").read_bytes())
    target = deps["runtimeTarget"]["name"]
    libraries = deps["targets"][target]
    require(target.endswith("/" + rid) and f"runtimepack.Microsoft.NETCore.App.Runtime.{rid}/{version}" in libraries,
            f"Incorrect runtime pack for {assembly}")
    expected = {Path(f"{assembly}.runtimeconfig.json"), Path(f"{assembly}.deps.json")}
    for library in libraries.values():
        for kind in ("runtime", "native"):
            expected.update(Path(Path(key).name) for key in library.get(kind, {}))
    linux = rid == "linux-x64"
    if assembly == "Parallax.Cli":
        cli = folder / ("Parallax.Cli" if linux else "Parallax.Cli.exe")
        expected.add(Path(cli.name))
        architecture(cli, elf=linux)
        require(not linux or os.access(cli, os.X_OK), "Missing CLI executable bit")
    else:
        require("GodotSharp/4.8.0" in libraries, "GodotSharp version does not match the editor")
        architecture(folder / "GodotSharp.dll", allow_anycpu=True)
    architecture(folder / f"{assembly}.dll")
    for layer in ("Core", "App", "Adapters"):
        architecture(folder / f"Parallax.{layer}.dll", allow_anycpu=True)
    for name in ("coreclr", "hostfxr", "hostpolicy"):
        architecture(folder / (f"lib{name}.so" if linux else f"{name}.dll"), elf=linux)
    return version, expected


def verify_files(app, rid):
    linux = rid == "linux-x64"
    game = app / ("ParallaxFront.x86_64" if linux else "ParallaxFront.exe")
    data = app / ("data_Parallax.Godot_linuxbsd_x86_64" if linux else "data_Parallax.Godot_windows_x86_64")
    architecture(game, elf=linux)
    require(not linux or os.access(game, os.X_OK), "Missing game executable bit")
    with (app / "ParallaxFront.pck").open("rb") as pck:
        require(pck.read(4) == b"GDPC", "Invalid Godot pack")

    expected = {game, app / "ParallaxFront.pck"}

    def compare(source, destination):
        require(destination.read_bytes() == source.read_bytes(), f"Changed file: {destination.relative_to(app)}")
        expected.add(destination)

    compare(ROOT / "LICENSE", app / "LICENSE")
    compare(ROOT / "distribution/README_JA.md", app / "README_JA.md")
    compare(ROOT / "distribution/LLM_JA.md", app / "LLM_JA.md")
    for relative in files(ROOT / "distribution/LICENSES"):
        compare(ROOT / "distribution/LICENSES" / relative, app / "LICENSES" / relative)
    compare(HANDOFF / "03_MOD_SDK_v1.md", app / "sdk/03_MOD_SDK_v1.md")
    for section in ("contracts", "mods", "profiles"):
        for source in (HANDOFF / section).rglob("*.json"):
            compare(source, app / "sdk" / source.relative_to(HANDOFF))

    for source_folder in ("content", "sdk"):
        for source in (ROOT / source_folder).rglob("*"):
            if source.is_file() and source.suffix in (".json", ".md"):
                compare(source, app / "sdk" / source.relative_to(ROOT / source_folder))

    versions = set()
    for directory, assembly in ((data, "Parallax.Godot"), (app / "cli", "Parallax.Cli")):
        version, runtime_files = verify_runtime(directory, assembly, rid)
        versions.add(version)
        expected.update(directory / item for item in runtime_files)
        for source in (ROOT / "content").rglob("*.json"):
            compare(source, directory / source.relative_to(ROOT))
        for group, pack, profile in (("content", "pf.base", "boundary"), ("examples", "example.latebell", "late-bell")):
            for source in (HANDOFF / "mods" / pack).rglob("*.json"):
                compare(source, directory / group / source.relative_to(HANDOFF))
            name = Path(f"profiles/{profile}.json")
            compare(HANDOFF / name, directory / group / name)
    require(len(versions) == 1, "Different game and CLI runtime versions")
    version = versions.pop()
    require(version in (app / "LICENSES/SOURCES.md").read_text(encoding="utf-8"), "Update .NET license notices")
    actual = files(app)
    difference = actual ^ {p.relative_to(app) for p in expected}
    require(not difference, f"Unexpected or missing package files: {sorted(map(str, difference))}")
    return {"fileCount": len(actual), "runtime": version, "architecture": "x86_64"}


def smoke_operation(run, cli, home, version, *, legacy=False):
    """Exercise the catalog, formation, recording and replay using only the published CLI."""
    ruleset = f"operation-v{version}"
    prefix = ruleset + "-" if legacy else "operation-"
    selection = ("--ruleset", ruleset) if legacy else ()

    def invoke(name, *args):
        return json.loads(run(prefix + name, cli, "operation", name, *args))

    catalog = invoke("catalog", *selection)
    families = Counter(item["family"] for item in catalog["parts"])
    require(catalog["ruleset"] == ruleset and len(catalog["bodies"]) >= 21
            and len(families) >= 50 and min(families.values()) >= 5, "Operation catalog incomplete")
    scenario = home / (prefix + "standard.json")
    match = home / (prefix + "standard.pfop")
    initial = invoke("generate", *selection, "--out", scenario)["formation"]
    validated = invoke("validate", scenario)
    require(initial == validated and initial["ruleset"] == ruleset and initial["valid"] and initial["units"] == 1872
            and initial["budget"] == 250000 and len(initial["teams"]) == 2, "Operation formation mismatch")
    for team in initial["teams"]:
        counts = {row["kind"]: row["count"] for row in team["breakdown"]}
        require(team["units"] == 936 and counts.get("Infantry") == 800 and team["cost"] <= 200000
                and team["remaining"] == initial["budget"] - team["cost"], "Operation budget or units mismatch")
    if version == 3:
        roster = json.loads(scenario.read_bytes())["roster"]
        require(all(0 <= u["x"] <= 250 for u in roster if u["team"] == 0),
                "The attacking force did not start on the western edge")
    # Check the zero-request fallback without using a live API. Step across the first checkpoint.
    tick = 310 if version >= 2 else 120
    limits = ("--phase-a", "openai", "--phase-seconds", "1", "--max-calls", "0") if version >= 2 else ()
    output = invoke("run", "--scenario", scenario, "--until", str(tick), *limits, "--out", match)
    result = output["result"]
    if version >= 2:
        require(output["calls"] == 0 and len(output["usage"]) == 1 and not output["usage"][0]["sent"],
                "The zero-call limit did not prevent a model request")
        plans = result["plans"]
        require(len(plans) == 1 and plans[0]["provider"] == "openai" and plans[0]["reason"] == "limit"
                and plans[0]["choice"] == "keep" and plans[0]["tick"] == 10,
                f"Incorrect model fallback in {ruleset}")
    if version == 3:
        ledger = result["economy"]
        require([row["team"] for row in ledger] == [0, 1] and
                all(row["budget"] == initial["budget"] * 1000 and 0 < row["spent"] < row["budget"]
                    and row["rate"] > 0 and 0 < row["airborne"] < 40 for row in ledger),
                "Missing upkeep or uncontrolled deployment in the standard game")
    elif version == 2:
        require(result["digest"] == "433f6177029cabbfc82a1c55a8731e18db9dee1b2b1dc03cb6ac31ecef849a34",
                "The P8 standard game changed at tick 310")
    else:
        require(result["digest"] == "71fd486ec9f24cbcff0230bbe10b361b33d48c2322d8e7efda9cc00538683007",
                "The P7 standard game changed at tick 120")
    with ZipFile(match) as record:
        header = json.loads(record.read("match.json"))
        require(header["format"] == version and header["ruleset"] == ruleset, "Recording version mismatch")
        if version >= 2:
            decisions = json.loads(record.read("directives.json"))
            require(decisions == {"plans": result["plans"], "directives": result["directives"]},
                    "Recorded choices differ from the operation result")
            blocks = [json.loads(record.read(f"events/{start:05d}.json")) for start in range(0, tick + 1, 300)]
            objects = Counter(obj["kind"] for block in blocks for obj in block["objects"])
            require(sum(len(block["events"]) for block in blocks) == header["eventCount"] == result["events"]
                    and sum(objects.values()) == result["objectEvents"] and objects == result["objectHistory"],
                    "Operation event counts differ from the recording")
        for name in record.namelist():
            require(KEY_CANARY.encode() not in record.read(name), "Credential marker in recording")
    replay = invoke("replay", match, "--verify")
    require(replay["verified"] and replay["result"] == result and result["tick"] == tick
            and result["ruleset"] == ruleset and result["units"] == 1872, "Operation replay mismatch")
    return {"ruleset": ruleset, "families": len(families), "parts": len(catalog["parts"]),
            "bodies": len(catalog["bodies"]), "units": initial["units"],
            "costs": [team["cost"] for team in initial["teams"]],
            "modelCalls": output.get("calls", 0), "replayedTick": result["tick"], "digest": result["digest"]}


def smoke_linux(app, logs, milestone):
    original = {p: digest(app / p) for p in files(app)}
    home = app.parent / "home"
    home.mkdir()
    env = {"HOME": str(home), "PATH": str(home / "empty"), "LANG": "C.UTF-8",
           "XDG_DATA_HOME": str(home / "data"), "XDG_CACHE_HOME": str(home / "cache"),
           "XDG_CONFIG_HOME": str(home / "config"), "DOTNET_MULTILEVEL_LOOKUP": "0",
           "OPENAI_API_KEY": KEY_CANARY}

    def run(name, *args):
        log = logs / (name + ".log")
        with log.open("xb") as output:
            result = subprocess.run(args, cwd=home, env=env, stdout=output, stderr=subprocess.STDOUT, timeout=180)
        require(result.returncode == 0, f"{name} failed. See {log}")
        text = log.read_text(encoding="utf-8")
        require(KEY_CANARY not in text, f"Credential marker in {name} output")
        return text

    game = (app / "ParallaxFront.x86_64", "--headless", "--audio-driver", "Dummy", "--quit-after", "4")
    startup = run("game", *game)
    version = 3 if milestone >= 9 else 2 if milestone >= 8 else 1
    if milestone >= 7:
        require(f"operation-v{version}" in startup and "ERROR:" not in startup and "Startup failed" not in startup,
                "Operation startup failed. See game.log")
        require("ObjectDB instances were leaked" not in startup, "Resources leaked at startup. See game.log")
        startup += "\n" + run("game-legacy", *game, "--", "--legacy")
    build = re.search(r"Parallax Front (\S+) / Linux / boundary", startup)
    require(build and "Startup failed" not in startup and "ERROR:" not in startup,
            "Startup check failed. See game.log")
    cli = app / "cli/Parallax.Cli"
    additional = {}
    if milestone >= 7:
        additional["operation"] = smoke_operation(run, cli, home, version)
    if milestone >= 8:
        additional["legacyOperation"] = smoke_operation(run, cli, home, 1, legacy=True)
    if milestone >= 9:
        additional["legacyOperationV2"] = smoke_operation(run, cli, home, 2, legacy=True)
    acceptance = logs / "accept-p0"
    run("cli", sys.executable, "-B", ROOT / "tools/accept-p0.py", "--cli", cli, "--out", acceptance)
    report = json.loads((acceptance / "report.json").read_bytes())
    require(report["passed"] and report["totalStates"] == 415, "CLI acceptance failed")
    fields = logs / "accept-fields"
    run("fields", sys.executable, "-B", ROOT / "tools/accept-fields.py", "--cli", cli, "--out", fields)
    survey = json.loads((fields / "report.json").read_bytes())
    require(survey["passed"] and survey["firstBadTick"] == 10, "Field recording check failed")
    for name in ("harbor-grid", "harbor-recipe"):
        recording = home / name
        result = json.loads(run(name, cli, "field", "run", "--root", app / "sdk/mods", "--profile",
                                app / f"sdk/profiles/{name}.json", "--out", recording))
        replay = json.loads(run(name + "-replay", cli, "field", "replay", recording, "--verify"))
        require(result["result"] == replay["result"] and replay["verified"], f"Bad shipped field sample: {name}")
    editor = logs / "accept-editor"
    run("editor", sys.executable, "-B", ROOT / "tools/accept-editor.py", "--cli", cli, "--out", editor)
    manual = json.loads((editor / "report.json").read_bytes())
    require(manual["passed"] and manual["sourcesUnchanged"] and manual["incompleteBlocked"], "Manual editor verification failed")
    planning = logs / "accept-planning"
    run("planning", sys.executable, "-B", ROOT / "tools/accept-planning.py", "--cli", cli, "--out", planning)
    placement = json.loads((planning / "report.json").read_bytes())
    require(placement["passed"] and placement["afterAcceptanceCalls"] == 0, "Planning boundary check failed")
    phases = logs / "accept-phases"
    run("phases", sys.executable, "-B", ROOT / "tools/accept-phases.py", "--cli", cli, "--out", phases)
    policy = json.loads((phases / "report.json").read_bytes())
    require(policy["passed"] and all(c.get("replayCalls", 0) == 0 for c in policy["checks"]), "Phase replay check failed")
    branches = logs / "accept-branches"
    run("branches", sys.executable, "-B", ROOT / "tools/accept-branches.py", "--cli", cli, "--out", branches)
    branch = json.loads((branches / "report.json").read_bytes())
    require(branch["passed"] and any(c.get("firstDifferentTick") == 10 and c.get("firstScoreTick") == 11
                                    for c in branch["checks"]), "Branch check failed")
    series = logs / "accept-series"
    run("series", sys.executable, "-B", ROOT / "tools/accept-series.py", "--cli", cli, "--out", series)
    runs = json.loads((series / "report.json").read_bytes())
    require(runs["passed"] and any(c.get("statesMatched") is True for c in runs["checks"]), "Series check failed")
    exercise = logs / "accept-exercise"
    run("exercise", sys.executable, "-B", ROOT / "tools/accept-exercise.py", "--cli", cli, "--out", exercise)
    refit = json.loads((exercise / "report.json").read_bytes())
    require(refit["passed"] and len(refit["cases"]) == 6 and refit["overByOneRejected"]
            and refit["equivalentRecordings"] and refit["equivalentBranches"], "Exercise check failed")
    arena = logs / "accept-arena"
    run("arena", sys.executable, "-B", ROOT / "tools/accept-arena.py", "--cli", cli, "--out", arena)
    sport = json.loads((arena / "report.json").read_bytes())
    require(sport["passed"] and sport["parts"] == 100 and sport["catalogSize"] == 111 and
            sport["overByOneRejected"] and sport["tamperRejected"] and sport["sourcesUnchanged"] and
            sport["outputProtected"] and len(sport["cases"]) == 3, "Arena acceptance failed")
    # The oracle suite supplies external inputs. Check shipping defaults and the SDK example too.
    for profile, options in (("boundary", ()), ("late-bell", ("--root", app / "sdk/mods",
                                                              "--profile", app / "sdk/profiles/late-bell.json"))):
        trace = home / f"{profile}.ndjson"
        result = json.loads(run(profile, cli, "run", *options, "--trace", trace, "--out", home / profile))
        require(result["build"] == build.group(1), "Game and CLI build identifiers differ")
        expected = acceptance / ("traces/boundary.ndjson" if profile == "boundary" else "late-bell.ndjson")
        require(trace.read_bytes() == expected.read_bytes(), f"Incorrect shipped scenario: {profile}")
    require(original == {p: digest(app / p) for p in files(app)}, "Installed files changed while running")
    return {**additional, "headlessStartup": True, "build": build.group(1), "startupWarnings": startup.count("WARNING:"),
            "verifiedStates": report["totalStates"], "surveyStates": survey["totalStates"],
            "phaseChecks": len(policy["checks"]), "phaseStates": sum(c.get("states", 0) for c in policy["checks"]),
            "editorCommands": len(manual["commands"]), "planningChecks": len(placement["checks"]),
            "branchChecks": len(branch["checks"]), "branchStates": sum(c.get("states", 0) for c in branch["checks"]),
            "seriesChecks": len(runs["checks"]), "seriesStates": sum(c.get("replayStates", 0) for c in runs["checks"]),
            "exerciseCommands": len(refit["commands"]), "exerciseMatches": len(refit["cases"]),
            "exerciseStates": sum(c["states"] for c in refit["cases"].values()),
            "arenaCommands": len(sport["commands"]), "arenaMatches": len(sport["cases"]),
            "arenaStates": sum(c["states"] for c in sport["cases"].values()),
            "installedFilesUnchanged": True}


def check(out, stage, logs, report):
    lines = (out / "SHA256SUMS").read_text(encoding="ascii").splitlines()
    require(len(lines) == 2, "Expected two archive checksums")
    for rid in ("win-x64", "linux-x64"):
        name = f"ParallaxFront-{stage}-{rid}.zip"
        checksum = digest(out / name)
        require(f"{checksum}  {name}" in lines, f"SHA-256 mismatch: {name}")
        with TemporaryDirectory(dir=logs) as temp:
            app = extract(out / name, Path(temp))
            details = verify_files(app, rid)
            report[rid] = dict(details, sha256=checksum)
            if rid == "linux-x64":
                report[rid].update(smoke_linux(app, logs, int(stage.split("-")[0][1:])))
            else:
                report[rid]["execution"] = "not run (static inspection only)"
    require(report["linux-x64"]["runtime"] == report["win-x64"]["runtime"], "Platform runtime mismatch")
    report["passed"] = True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True, help="Directory produced by package.py")
    parser.add_argument("--stage", default="P9")
    parser.add_argument("--evidence", type=Path, help="New evidence directory. Defaults to OUT/logs/check")
    args = parser.parse_args()
    if not args.out.is_dir() or not re.fullmatch(r"P[0-9]+(?:-r[1-9][0-9]*)?", args.stage):
        parser.error("Expected an existing package directory and a stage such as P0 or P4-r2.")
    logs = (args.evidence or args.out / "logs/check").absolute()
    try:
        logs.mkdir(parents=True, exist_ok=False)
    except OSError as error:
        parser.error(str(error))
    report = {"stage": args.stage, "passed": False}
    try:
        check(args.out, args.stage, logs, report)
    except (BadZipFile, KeyError, ValueError, OSError, subprocess.SubprocessError) as error:
        report["error"] = str(error)
        print(error, file=sys.stderr)
    path = logs / "report.json"
    path.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(path)
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
