"""Exercise both extracted packages on Linux with a separate, user-provided x64 Wine runner.

The Windows extraction must be a direct folder in the Wine C: drive, outside symlinks.
All work goes into a temporary sibling folder. No native Windows or graphical test is implied.
"""

import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory


ROOT = Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "handoff/fixtures"


def require(ok, detail):
    if not ok:
        raise ValueError(detail)


def read(file):
    return json.loads(file.read_bytes())


def trace(file):
    return [json.loads(row) for row in file.read_bytes().splitlines()]


def trace_summary(file):
    # The exercise contains a separate inbox per unit. Avoid keeping several
    # complete copies of its trace in memory at the same time.
    digest, count = sha256(), 0
    with file.open("rb") as stream:
        for row in stream:
            digest.update(row)
            count += 1
    return count, digest.hexdigest()


def signatures(folder):
    return {path.relative_to(folder).as_posix(): sha256(path.read_bytes()).hexdigest()
            for path in sorted(folder.rglob("*")) if path.is_file()}


def scan(args, work):
    windows = args.windows.resolve()
    linux = args.linux.resolve()
    runner = str(args.runner.resolve())
    native = str(linux / "cli/Parallax.Cli")
    original = {p: signatures(p) for p in (windows, linux)}
    calls = 0
    env = dict(os.environ, XDG_DATA_HOME=str(work / "data"), XDG_CONFIG_HOME=str(work / "config"))
    env.pop("DOTNET_ROOT", None)

    def run(platform, *options, exit_code=0):
        nonlocal calls
        calls += 1
        # Keep all CLI paths relative so Wine uses the same files through a regular C: path.
        command = ([runner, "../" + windows.name + "/cli/Parallax.Cli.exe"]
                   if platform == "windows" else [native])
        proc = subprocess.run(command + list(options), env=env, cwd=work, capture_output=True, timeout=150)
        if proc.returncode != exit_code:
            detail = proc.stderr.decode("utf-8", "replace").splitlines()
            raise ValueError(f"{platform} {options[:2]} exited {proc.returncode}: {detail[-1:]}")
        return json.loads(proc.stdout) if exit_code == 0 else None

    game = subprocess.run([runner, "ParallaxFront.exe", "--headless", "--audio-driver", "Dummy", "--quit-after", "3"],
                          cwd=windows, env=env, capture_output=True, timeout=150)
    banner = next((line for line in game.stdout.decode("utf8").splitlines() if line.startswith("Parallax Front ")), "")
    require(game.returncode == 0 and " / Windows / boundary" in banner and b"ERROR:" not in game.stderr,
            "Windows headless startup under Wine failed")
    build = banner.split(" / ")[0].split()[-1]
    version = subprocess.check_output([runner, "--version"], text=True, env=env, timeout=30).strip()
    print(banner, version, flush=True)
    (work / "p0").mkdir()
    for test in (FIXTURES / "p0").glob("*.json"):
        shutil.copyfile(test, work / "p0" / test.name)
    shutil.copytree(windows / "sdk", work / "sdk")
    run("windows", "verify-suite", "p0", "--trace-dir", "standard")
    oracle = {}
    for test in (FIXTURES / "p0").glob("*.ndjson"):
        rows = trace(work / "standard" / test.name)
        require(rows == trace(test), f"Wrong reference states in {test.name}")
        oracle[test.stem] = len(rows)
    exchanges = []

    def exchange(name, options, field=False):
        prefix = ["field"] if field else []
        records = {}
        summaries = {}
        for platform in ("windows", "linux"):
            folder = f"{name}-{platform}"
            records[platform] = folder
            with TemporaryDirectory(dir=work) as scratch:
                dest = Path(scratch) / "trial.ndjson"
                data = run(platform, *prefix, *options, "--out", folder, "--trace", dest.relative_to(work).as_posix())
                summaries[platform] = trace_summary(dest)
                if not field:
                    golden = FIXTURES / ("mods" if name == "late-bell" else "p0") / f"{name}.ndjson"
                    require(trace(dest) == trace(golden), "Different marker trace")
            if "build" in data:
                require(build == data["build"], "Build identifiers differ")
        require(summaries["windows"] == summaries["linux"], f"Different Windows and Linux traces in {name}")
        states, digest = summaries["windows"]
        if not field:
            oracle[name] = states
            for folder in records.values():
                require(read(work / folder / "mods.lock.json") == read(FIXTURES / "mods" / f"{name}.lock.json"),
                        f"Different lock for {name}")
        for source_platform, host in (("windows", "linux"), ("linux", "windows")):
            folder = records[source_platform]
            before = signatures(work / folder)
            cmd = [*prefix, "replay", folder, "--verify"]
            with TemporaryDirectory(dir=work) as scratch:
                dest = Path(scratch) / "restored.ndjson"
                if field:
                    cmd.extend(["--trace", dest.relative_to(work).as_posix()])
                verified = run(host, *cmd)
                require(verified["verified"] and verified["states"] == states, f"Replay failed for {folder}")
                if field:
                    require(trace_summary(dest) == summaries[source_platform], f"Different replay in {folder}")
            require(before == signatures(work / folder), "Replay modified the recording")
        exchanges.append(dict(name=name, states=states, traceSha256=digest,
                              replayWindowsToLinux=True, replayLinuxToWindows=True))
        print(name, states, "states, both directions", flush=True)

    exchange("boundary", ["run"])
    exchange("late-bell", ["run", "--root", "sdk/mods", "--profile", "sdk/profiles/late-bell.json"])
    require(sum(oracle.values()) == 415, "Incomplete P0 suite")
    exchange("islands", ["run", "--preset", "integrated"], field=True)
    run("windows", "field", "generate", "--preset", "integrated", "--out", "generated.json")
    edited = read(work / "generated.json")
    edited["phaseTimesSeconds"] = [1, 3]
    edited["teams"][0]["name"] = "青葉"
    edited["environment"] = {"hour": 18, "weather": "haze"}
    (work / "edited.json").write_text(json.dumps(edited, ensure_ascii=False), encoding="utf8")
    exchange("phases", ["run", "--scenario", "edited.json"], field=True)
    exchange("branch", ["branch", "phases-linux", "--team", "A", "--tick", "9", "--choice", "bonus"], field=True)
    comparisons = [run(p, "field", "compare", "phases-linux", "branch-windows") for p in ("windows", "linux")]
    require(comparisons[0] == comparisons[1], "Comparison results differ")
    exchange("islands-512", ["run", "--preset", "integrated", "--seed", "42", "--match-seed", "42",
                             "--width", "128", "--depth", "128", "--count", "256"], field=True)
    require(exchanges[-1]["states"] == 122, "Large map has a different duration")
    if args.exercise:
        exchange("exercise", ["run", "--preset", "exercise"], field=True)
        require(exchanges[-1]["states"] == 561, "Exercise ended at a different tick")
        run("windows", "field", "generate", "--preset", "exercise", "--out", "kit.json")
        run("linux", "field", "equip", "--scenario", "kit.json", "--unit", "A1",
            "--socket", "link/channel", "--part", "regular", "--out", "regular.json")
        run("windows", "field", "budget", "--scenario", "regular.json", "--team", "A",
            "--limit", "875", "--out", "exact.json")
        bills = [run(p, "field", "costs", "--scenario", "exact.json") for p in ("windows", "linux")]
        require(bills[0] == bills[1] and bills[0]["teams"][0]["remaining"] == 0,
                "Inconsistent bill after nested part exchange")
        for platform in ("windows", "linux"):
            run(platform, "field", "budget", "--scenario", "exact.json", "--team", "A",
                "--limit", "874", "--out", "rejected.json", exit_code=2)
            require(not (work / "rejected.json").exists(), "Over-budget side effect")
        exchange("exercise-refitted", ["run", "--scenario", "exact.json"], field=True)
    if args.arena:
        exchange("arena", ["run", "--preset", "arena"], field=True)
        run("linux", "field", "generate", "--preset", "arena", "--out", "arena-copy.json")
        run("windows", "field", "fit", "--scenario", "arena-copy.json", "--unit", "A1",
            "--kit", "2", "--out", "arena-alt.json")
        exchange("arena-refitted", ["run", "--scenario", "arena-alt.json"], field=True)
        for tick in ("29", "30", "150", "577"):
            pair = [run(a, "field", "arena", "arena-" + b, "--tick", tick)
                    for a, b in (("windows", "linux"), ("linux", "windows"))]
            require(pair[0] == pair[1] and pair[0]["tick"] == int(tick), "Different equipment or round balance")
    # For a graphical Linux run, replay a byte-for-byte copy on both executables.
    gui = {}
    for kind, folder, field, count in (("markers", args.markers, False, 5), ("fields", args.fields, True, 9),
                                       ("exercise", args.exercise, True, 2), ("arena", args.arena, True, 1)):
        if folder is None:
            continue
        checks_file = "verification.json" if kind in ("exercise", "arena") else ("fields.json" if field else "ui.json")
        require(read(folder / checks_file)["passed"], "Missing GUI checks")
        recordings = folder / "user" / ("fields" if field else "matches")
        checks = []
        for file in sorted(recordings.glob("*/match.json")):
            if ".partial" in file.parent.name:
                continue
            name = f"desktop-{kind}-{len(checks)}"
            box = shutil.copytree(file.parent, work / name)
            before = signatures(box)
            cmd = (["field"] if field else []) + ["replay", name, "--verify"]
            linux_check = run("linux", *cmd)
            windows_check = run("windows", *cmd)
            require(linux_check["verified"] and linux_check == windows_check, "GUI recording differs on Windows")
            require(before == signatures(box), "GUI recording changed")
            checks.append(linux_check)
        require(len(checks) == count, f"Unexpected number of {kind} UI matches")
        gui[kind] = dict(count=len(checks), states=sum(c["states"] for c in checks), replays=checks)
    # Verify that a damaged copy produces a recording error on both platforms.
    damaged = shutil.copytree(work / "late-bell-windows", work / "damaged")
    with (damaged / "mods.lock.json").open("ab") as output:
        output.write(b"?")
    for platform in ("windows", "linux"):
        run(platform, "replay", "damaged", "--verify", exit_code=3)
    require(original == {p: signatures(p) for p in original}, "An installed file changed")
    return dict(passed=True, runner=version, startup=banner, nativeWindows=False, graphicalWindows=False,
                cliProcesses=calls, oracle=oracle, crossReplays=2 * len(exchanges),
                statesPerDirection=sum(item["states"] for item in exchanges), exchanges=exchanges,
                comparison=comparisons[0], linuxGuiRecordings=gui, corruptionRejected=True, installedFilesUnchanged=True)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--windows", type=Path, required=True)
    p.add_argument("--linux", type=Path, required=True)
    p.add_argument("--runner", type=Path, required=True)
    p.add_argument("--markers", type=Path, help="Successful tools/check-ui.sh output directory")
    p.add_argument("--fields", type=Path, help="Successful tools/check-fields.sh output directory")
    p.add_argument("--arena", type=Path, help="Include terminal and cargo exchanges and tools/check-arena.sh output")
    p.add_argument("--exercise", type=Path, help="Also verify equipment exchanges and tools/check-exercise.sh output")
    p.add_argument("--out", type=Path, required=True)
    args = p.parse_args()
    with TemporaryDirectory(dir=args.windows.resolve().parent) as directory:
        result = scan(args, Path(directory))
    with args.out.open("x", encoding="utf8") as output:
        json.dump(result, output, ensure_ascii=False, indent=2)
        output.write("\n")


if __name__ == "__main__":
    main()
