"""Exercise survey replay branches and independently compare their full tick traces."""

import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from uuid import UUID


ROOT = Path(__file__).resolve().parents[1]
RELEASE = ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"


class Failure(Exception):
    """Safe, static diagnostics for the acceptance report."""


def require(condition, message):
    if not condition:
        raise Failure(message)


def read(path):
    return json.loads(path.read_bytes())


def rows(path):
    return [json.loads(line) for line in path.read_bytes().splitlines()]


def digest(path):
    return sha256(path.read_bytes()).hexdigest()


def fingerprint(folder):
    return {p.relative_to(folder): digest(p) if p.is_file() else None for p in folder.rglob("*")}


def detached_runtime(entry, target):
    # No installed profiles, packs or previous user directories in this copy.
    target.mkdir()
    for file in entry.parent.iterdir():
        if file.is_file() and (file == entry or file.suffix in (".dll", ".so", ".dylib")
                               or file.name.endswith((".runtimeconfig.json", ".deps.json"))):
            shutil.copy2(file, target / file.name)
    require(not (target / "content").exists(), "Runtime contains installed content")
    return target / entry.name


def command(entry, native, cwd):
    home = str(cwd / "user")
    env = dict(os.environ, HOME=home, XDG_DATA_HOME=home, APPDATA=home, LOCALAPPDATA=home,
               DOTNET_CLI_HOME=home, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", OLLAMA_NO_CLOUD="1")
    cli = [str(entry)] if native else ["dotnet", str(entry)]

    def run(*args, expected=0):
        proc = subprocess.run([*cli, "field", *map(str, args)], cwd=cwd, env=env, timeout=45,
                              stdin=subprocess.DEVNULL, capture_output=True)
        require(proc.returncode == expected, f"field {args[0]} expected exit {expected}, got {proc.returncode}")
        return json.loads(proc.stderr if expected else proc.stdout)

    return run


def fixture(grid):
    # At tick 11 A can collect exactly one of two tasks on the same cell. B still has a pending notice.
    grid.update(timeLimitSeconds=4, phaseTimesSeconds=[1, 2, 4],
                scoreRule=dict(collectPoints=1, bonusPoints=4, limit=99, simultaneous="share"))
    grid["roster"] = [{"id": side + "1", "team": side, "type": "rover", "fixed": True,
                       "position": dict(x=x, y=1, z=1), "delayTicks": delay, "readyTick": ready}
                      for side, x, delay, ready in [("A", 1, 0, 11), ("B", 10, 17, 0)]]
    grid["tasks"] = [dict(id=name, kind=kind, layer="ground", x=x, z=1, opensAt=tick)
                     for name, kind, x, tick in [("public", "collect", 7, 0), ("regular", "collect", 2, 11),
                                                ("extra", "bonus", 2, 11)]]
    return grid


def scores(state):
    return {t["id"]: t["score"] for t in state["teams"]}


def policy(state, side):
    return next(t["policy"] for t in state["teams"] if t["id"] == side)


def compare(report, first, second, left, right):
    # Compute expected deltas from raw frames, not the stored result or sparse checkpoints.
    require(report["firstId"] == first["matchId"] and report["secondId"] == second["matchId"],
            "Comparison reversed match IDs")
    require(report["firstResult"] == left[-1]["result"] and report["secondResult"] == right[-1]["result"],
            "Comparison changed the outcome")
    different = next((a["tick"] for a, b in zip(left, right) if a != b), None)
    changed = next((a["tick"] for a, b in zip(left, right) if scores(a) != scores(b)), None)
    require(report["firstDifferentTick"] == different and report["firstScoreTick"] == changed,
            "First differing tick or first score change does not match the traces")
    a, b = scores(left[-1]), scores(right[-1])
    require(report["teams"] == [dict(teamId=k, first=a[k], second=b[k], delta=b[k] - a[k]) for k in sorted(a)],
            "Team deltas do not match the traces")


def verify_origin(root, parent, name, game, tick, side, choice, end):
    origin = read(root / name / "branch.json")
    old = root / parent / "branch.json"
    last = game["result"]["tick"]
    prior = read(old) if old.exists() else {"changes": [], "recordedUntil": last}
    changes = {(c["atTick"], c["teamId"]): c["choice"] for c in prior["changes"]}
    changes[tick, side] = choice
    restored = max(int(p.stem) for p in (root / parent / "snapshots").glob("*.json") if int(p.stem) <= tick)
    require((origin["parentId"], origin["atTick"], origin["teamId"], origin["choice"], origin["parentLastTick"],
             origin["restoredTick"], origin["recordedUntil"])
            == (game["matchId"], tick, side, choice, last, restored, min(last, prior["recordedUntil"])),
            "Branch origin or checkpoint is inconsistent")
    require(origin["changes"] == [dict(atTick=t, teamId=k, choice=changes[t, k]) for t, k in sorted(changes)],
            "Incorrect revision history")
    batches = rows(root / name / "inputs.ndjson")
    schedule = read(root / parent / "initial.json")["scenario"]["phaseTimesSeconds"]
    times = {seconds * 10 for seconds in schedule} | {t for t, _ in changes}
    require([b["atTick"] for b in batches] == sorted(t for t in times if t < end),
            "Missing or duplicate phase in a branch")
    previous = {"A": "score", "B": "score"}
    for batch in batches:
        t = batch["atTick"]
        expected = []
        for k in previous:
            changed = (t, k) in changes
            if changed:
                previous[k] = changes[t, k]
            expected.append(dict(teamId=k, source="branch" if changed else "keep", choice=changes.get((t, k), "keep"),
                                 applied=previous[k], reason="ok" if changed else "keep"))
        require(batch["applyTick"] == t + 1 and batch["choices"] == expected, "Incorrect applied branch decision")


def accept(entry, root, report):
    def case(name):
        item = {"case": name, "passed": False}
        report["checks"].append(item)
        return item

    source = root / "installed"
    source.mkdir()
    installed = command(entry, report["native"], source)
    run = command(detached_runtime(entry, root / "runtime"), report["native"], root)
    item = case("unattended")
    installed("empty", "--width", 12, "--depth", 12, "--out", "empty.json")
    grid = fixture(read(source / "empty.json"))
    games, traces, saved = {}, {}, {}

    def record(name):
        (source / "fixture.json").write_text(json.dumps(grid), encoding="utf-8")
        game = installed("run", "--scenario", "fixture.json", "--out", name, "--trace", name + ".ndjson")
        require(game["placementCalls"] == game["phaseCalls"] == 0, "Model used for an unattended match")
        shutil.copytree(source / name, root / name)
        shutil.copyfile(source / (name + ".ndjson"), root / (name + ".ndjson"))
        remember(name, game)

    def remember(name, game):
        folder, trace = root / name, root / (name + ".ndjson")
        header = read(folder / "match.json")
        require(header["matchId"] == game["matchId"] and UUID(game["matchId"]).int
                and all(g["matchId"] != game["matchId"] for g in games.values()), "Missing or reused match ID")
        require(header["parentId"] == game.get("parentId"), "Lost parent link")
        states = [r["state"] for r in rows(trace)]
        require([s["tick"] for s in states] == list(range(game["result"]["tick"] + 1))
                and states[-1]["result"] == game["result"] and states[-1]["teams"] == game["teams"],
                "Incomplete trace or wrong final summary")
        saved[name] = fingerprint(folder)
        games[name], traces[name] = game, states

    record("parent")
    require(games["parent"]["result"]["tick"] == 40 and scores(traces["parent"][11]) == {"A": 1, "B": 0}
            and [p["atTick"] for p in rows(root / "parent/inputs.ndjson")] == [10, 20],
            "Unexpected public-task fixture")
    grid["scoreRule"]["limit"] = 4
    record("limit")
    grid["scoreRule"]["limit"] = 99
    grid["roster"][0]["position"]["x"] = 0
    record("moved")
    grid["roster"][0]["position"]["x"] = 1
    grid["phaseTimesSeconds"] = []
    record("unscheduled")
    item.update(passed=True, phaseCalls=0, placementCalls=0)

    def branch(parent, name, tick, side, choice, score_tick, end):
        item = case(name)
        child = run("branch", parent, "--tick", tick, "--team", side, "--choice", choice,
                    "--out", name, "--trace", name + ".ndjson")
        require((child["parentId"], child["atTick"], child["teamId"], child["choice"], child["recording"])
                == (games[parent]["matchId"], tick, side, choice, name), "Incorrect branch provenance")
        remember(name, child)
        verify_origin(root, parent, name, games[parent], tick, side, choice, end)
        for relative in ("initial.json", "mods.lock.json", "content"):
            prefix = Path(relative)
            require({k: v for k, v in saved[parent].items() if k == prefix or prefix in k.parents}
                    == {k: v for k, v in saved[name].items() if k == prefix or prefix in k.parents},
                    "Branch changed the frozen content or initial state")
        left, right = traces[parent], traces[name]
        require(left[:tick + 1] == right[:tick + 1] and policy(right[tick + 1], side) == choice,
                "Branch changed prior ticks or applied the new policy late")
        other = "B" if side == "A" else "A"
        require(policy(right[tick + 1], other) == policy(left[tick + 1], other), "Other team changed")
        require(right[-1]["tick"] == end, "Unexpected terminal tick")
        comparison = run("compare", parent, name)
        require(comparison == child["comparison"], "Standalone comparison differs from branch summary")
        compare(comparison, games[parent], child, left, right)
        require(comparison["firstDifferentTick"] == tick + 1 and comparison["firstScoreTick"] == score_tick,
                "Wrong policy or score change tick")
        item.update(passed=True, atTick=tick, firstDifferentTick=tick + 1, firstScoreTick=score_tick,
                    endTick=end, scores=scores(right[-1]), traceSha256=digest(root / (name + ".ndjson")))

    branch("parent", "between", 9, "A", "bonus", 11, 40)
    require(all(policy(s, "A") == "bonus" for s in traces["between"][10:])
            and scores(traces["between"][11]) == {"A": 4, "B": 0}, "Scheduled keep discarded the branch")
    branch("between", "boundary", 10, "A", "score", 11, 40)
    branch("parent", "start", 0, "A", "bonus", 11, 40)
    branch("parent", "last", 39, "B", "bonus", None, 40)
    branch("limit", "short", 9, "A", "bonus", 11, 11)
    branch("short", "extended", 10, "A", "score", 11, 40)
    branch("boundary", "earlier", 5, "B", "bonus", None, 40)
    branch("unscheduled", "injected", 7, "A", "bonus", 11, 40)
    branch("injected", "replace", 7, "A", "score", 11, 40)
    item = case("without-trace")
    again = run("branch", "parent", "--tick", 9, "--team", "A", "--choice", "bonus", "--out", "repeat")
    require(again["matchId"] != games["between"]["matchId"] and not (root / "repeat.ndjson").exists(),
            "Repeated branch reused ID or created an unrequested trace")
    run("replay", "repeat", "--verify", "--trace", "repeat.ndjson")
    remember("repeat", again)
    require(traces["repeat"] == traces["between"], "Repeated branch was not deterministic")
    item.update(passed=True)
    item = case("compare-both-directions")
    for first, second in [("parent", "parent"), ("between", "parent"), ("parent", "boundary")]:
        compare(run("compare", first, second), games[first], games[second], traces[first], traces[second])
    item.update(passed=True)

    # IDs alone cannot prove that separately loaded matches have identical histories.
    item = case("reused-id")
    sibling = shutil.copytree(root / "last", root / "reused")
    old_id, same_id = games["last"]["matchId"], games["between"]["matchId"]
    result = sibling / "result.json"
    result.write_bytes(result.read_bytes().replace(old_id.encode(), same_id.encode()))
    header = read(sibling / "match.json")
    header["matchId"] = same_id
    header["files"]["result.json"] = digest(result)
    (sibling / "match.json").write_text(json.dumps(header, separators=(",", ":")), encoding="utf-8")
    compare(run("compare", "between", "reused"), games["between"], dict(games["last"], matchId=same_id),
            traces["between"], traces["last"])
    item.update(passed=True)

    item = case("offline-replay")
    for name, game in games.items():
        # Even the parent match is absent from this working directory.
        with TemporaryDirectory(dir=root) as scratch:
            cwd = Path(scratch)
            shutil.copytree(root / name, cwd / "only")
            replay = command(root / "runtime" / entry.name, report["native"], cwd)
            verified = replay("replay", "only", "--verify", "--trace", "trace.ndjson")
            require(verified["verified"] and verified["matchId"] == game["matchId"]
                    and verified["result"] == game["result"] and verified["teams"] == game["teams"]
                    and verified["states"] == len(traces[name])
                    and digest(cwd / "trace.ndjson") == digest(root / (name + ".ndjson"))
                    and fingerprint(cwd / "only") == saved[name], "Detached replay diverged or modified the match")
    item.update(passed=True, recordings=len(games), states=sum(map(len, traces.values())))

    item = case("unrelated-initial-position")
    error = run("compare", "parent", "moved", expected=2)
    require(error["code"] == "INITIAL_STATE", "Wrong rejection reason for different starting positions")
    item.update(passed=True, rejected=error["code"])

    item = case("damaged-recording")
    damaged = shutil.copytree(root / "between", root / "damaged")
    with (damaged / "inputs.ndjson").open("ab") as stream:
        stream.write(b"\n")
    for args in [("compare", "damaged", "parent"), ("compare", "parent", "damaged"),
                 ("branch", "damaged", "--tick", 1, "--team", "A", "--choice", "bonus", "--out", "reject")]:
        require(run(*args, expected=3)["code"] == "REPLAY_MISMATCH", "Damaged match was accepted")
    require(not (root / "reject").exists(), "Damaged match produced a branch")
    item.update(passed=True)

    item = case("rehashed-parent-id")
    altered = shutil.copytree(root / "between", root / "altered")
    origin = read(altered / "branch.json")
    origin["parentId"] = games["moved"]["matchId"]
    (altered / "branch.json").write_text(json.dumps(origin, separators=(",", ":")), encoding="utf-8")
    header = read(altered / "match.json")
    header["files"]["branch.json"] = digest(altered / "branch.json")
    (altered / "match.json").write_text(json.dumps(header, separators=(",", ":")), encoding="utf-8")
    require(run("replay", "altered", "--verify", expected=3)["code"] == "REPLAY_MISMATCH",
            "Rehashed parent substitution was accepted")
    item.update(passed=True)

    first_trace = digest(root / "parent.ndjson")
    if os.name == "posix":
        item = case("parent-alias")
        (root / "alias").symlink_to("parent", target_is_directory=True)
        for folder, trace in [("alias/nested", "reject.ndjson"), ("reject", "alias/nested/trace")]:
            error = run("branch", "parent", "--tick", 9, "--team", "A", "--choice", "bonus",
                        "--out", folder, "--trace", trace, expected=2)
            require(error["code"] == "PATH" and not list(root.glob("reject*")), "Unsafe parent alias")
        item.update(passed=True)
    for name, tick, side, choice, folder, trace, expected in [
        ("negative", -1, "A", "bonus", "reject", "reject.ndjson", 2),
        ("terminal", 40, "A", "bonus", "reject", "reject.ndjson", 2),
        ("unknown-team", 9, "X", "bonus", "reject", "reject.ndjson", 2),
        ("keep", 9, "A", "keep", "reject", "reject.ndjson", 2),
        ("existing", 9, "A", "bonus", "between", "reject.ndjson", 4),
        ("existing-trace", 9, "A", "bonus", "reject", "parent.ndjson", 4),
        ("nested-output", 9, "A", "bonus", "parent/nested", "reject.ndjson", 2),
        ("nested-trace", 9, "A", "bonus", "reject", "parent/nested/trace", 2),
        ("normalized-path", 9, "A", "bonus", "reject", "between/../parent/nested/trace", 2),
        ("other-recording", 9, "A", "bonus", "between/nested", "reject.ndjson", 2),
        ("same-target", 9, "A", "bonus", "reject", "reject", 2),
        ("overlap", 9, "A", "bonus", "reject", "reject/trace", 2),
        ("overlap-reverse", 9, "A", "bonus", "reject/branch", "reject", 2),
    ]:
        item = case(name)
        error = run("branch", "parent", "--tick", tick, "--team", side, "--choice", choice,
                    "--out", folder, "--trace", trace, expected=expected)
        require(not list(root.glob("reject*")) and not list((root / "parent").glob("nested*")),
                "Rejected branch left partial files")
        item.update(passed=True, rejected=error["code"], exitCode=expected)

    item = case("immutable-recordings")
    require(first_trace == digest(root / "parent.ndjson")
            and all(snapshot == fingerprint(root / name) for name, snapshot in saved.items()),
            "Prior recording changed while branching, comparing or replaying")
    item.update(passed=True, recordings=len(saved))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, help="Published executable instead of the Release DLL")
    parser.add_argument("--out", type=Path, required=True, help="New evidence directory")
    args = parser.parse_args()
    entry = args.cli.resolve() if args.cli else RELEASE
    out = args.out.absolute()
    try:
        out.mkdir(parents=True, exist_ok=False)
    except OSError:
        parser.error("Choose a new writable directory.")
    report = {"passed": False, "native": bool(args.cli), "checks": []}
    try:
        with TemporaryDirectory(dir=out) as scratch:
            accept(entry, Path(scratch), report)
        report["passed"] = True
    except Failure as exc:
        report["error"] = str(exc)
    except Exception as exc:
        report["error"] = type(exc).__name__
    data = json.dumps(report, indent=2, ensure_ascii=False) + "\n"
    (out / "report.json").write_text(data, encoding="utf-8")
    print(data, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
