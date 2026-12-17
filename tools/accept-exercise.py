"""Offline acceptance for the exercise field, equipment, budgets and recorded public tasks."""

import argparse
from collections import Counter
from hashlib import sha256
import json
import os
from pathlib import Path
import subprocess
import sys


ROOT = Path(__file__).resolve().parents[1]
RELEASE = ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli"
BODIES = {"infantry": 20, "tank": 120, "carrier": 75, "jet": 155, "ship": 180,
          "rover": 30, "skimmer": 45, "diver": 50, "tilt": 65}
PRICES = {"rig": 0, "radio": 6, "courier": 2, "all": 5, "regular": 2, "bonus": 3,
          "chart": 4, "stripe": 1, "pennant": 3, "sun": 2, "wave": 2}


def check(condition, message):
    if not condition:
        raise ValueError(message)


def digest(path):
    return sha256(path.read_bytes()).hexdigest()


def fingerprint(folder):
    return {p.relative_to(folder).as_posix(): digest(p) for p in folder.rglob("*") if p.is_file()}


def by_id(items):
    indexed = {item["id"]: item for item in items}
    check(len(items) == len(indexed), "Duplicate ID")
    return indexed


def cost(node):
    return PRICES[node["part"]] + sum(map(cost, node["children"]))


def check_bill(grid, bill, spent_a, limit_a=900):
    """Recompute each price from the saved tree, independently of field costs."""
    check(grid["scenarioId"] == bill["scenarioId"], "Wrong scenario in cost report")
    roster = by_id(grid["roster"])
    units = by_id(bill["units"])
    check(len(roster) == 18 and units.keys() == roster.keys(), "Wrong roster in cost report")
    totals = Counter()
    for uid, row in roster.items():
        item = units[uid]
        body, parts = BODIES[row["type"]], cost(row["equipment"])
        check((item["team"], item["type"], item["equipment"]) == (row["team"], row["type"], row["equipment"]),
              f"Cost report changed {uid}")
        check((item["body"], item["parts"], item["total"]) == (body, parts, body + parts),
              f"Incorrect base or nested cost for {uid}")
        totals[row["team"]] += body + parts
    check(totals == {"A": spent_a, "B": 878}, "Unexpected cost by team")
    limits = {"A": limit_a, "B": 900}
    check({t["id"]: t["budget"] for t in grid["teams"]} == limits, "Budget changed unexpectedly")
    expected = {k: dict(id=k, spent=totals[k], budget=n, remaining=n - totals[k]) for k, n in limits.items()}
    check(by_id(bill["teams"]) == expected, "Team charge or remaining budget differs")
    return units


def check_notices(folder, grid, end):
    # Only public tasks count here. Compute expected receipts from the opening/closing event log.
    events = [json.loads(line) for line in (folder / "events.ndjson").read_bytes().splitlines()]
    tasks = by_id(grid["tasks"])
    published = [e for e in events if e["reason"] in ("open", "closed")]
    counts = {}
    for uid, kind, delay in [("A1", "collect", 12), ("A8", None, 0), ("A9", "bonus", 0)]:
        expected = Counter((e["tick"] + delay, e["noticeId"], e["reason"]) for e in published
                           if tasks[e["taskId"]]["kind"] == kind and e["tick"] + delay <= end)
        own = [e for e in events if e["unitId"] == uid]
        actual = Counter((e["tick"], e["noticeId"], e["after"]) for e in own if e["reason"] == "received")
        check(actual == expected and (kind is None or actual), f"Unexpected public notices for {uid}")
        if uid in ("A8", "A9"):
            reason = "no-task" if uid == "A8" else "no-chart"
            check(any(e["reason"] == reason for e in own) and
                  not any(e["reason"] in ("toward-known", "unreachable") for e in own), f"{uid} used a missing part")
        counts[uid] = sum(actual.values())
    return counts


def accept(entry, out, report):
    home = str(out / "home")
    env = dict(os.environ, HOME=home, XDG_DATA_HOME=home, APPDATA=home, LOCALAPPDATA=home,
               DOTNET_CLI_HOME=home, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", OLLAMA_NO_CLOUD="1")
    cli = ["dotnet", str(entry)] if entry.suffix.lower() == ".dll" else [str(entry)]
    content = entry.parent / "content"
    installed = fingerprint(content)
    sources = {}

    def read(name):
        return json.loads((out / name).read_bytes())

    def remember(name):
        path = out / name
        sources[name] = fingerprint(path) if path.is_dir() else digest(path)

    def run(*args, error=None):
        args = list(map(str, args))
        item = {"args": args, "expectedError": error}
        report["commands"].append(item)
        proc = subprocess.run([*cli, "field", *args], capture_output=True, stdin=subprocess.DEVNULL,
                              cwd=out, env=env, timeout=180)
        item["exitCode"] = proc.returncode
        check(proc.returncode == (2 if error else 0), f"field {args[0]} returned {proc.returncode}")
        result = json.loads(proc.stderr if error else proc.stdout)
        if error:
            item["code"] = result["code"]
            check(result["code"] == error, f"field {args[0]} expected {error}")
            if "--out" in args:
                check(not (out / args[args.index("--out") + 1]).exists(), "Rejected operation created output")
        return result

    preset = ("--preset", "exercise")
    info = run("generate", *preset, "--out", "exercise.json")
    remember("exercise.json")
    grid = read("exercise.json")
    check(info["valid"] and info == run("validate", "exercise.json") and info["scenarioId"] == "exercise"
          and info["units"] == 18 and info["teams"] == 2, "Invalid generated exercise")
    check(by_id(grid["unitCatalog"]).keys() == BODIES.keys(), "Wrong exercise catalog")
    for side in ("A", "B"):
        types = [u["type"] for u in grid["roster"] if u["team"] == side]
        check(sorted(types) == sorted(BODIES), f"Team {side} must have one unit of each type")
    base = run("costs", *preset)
    check(base == run("costs", "--scenario", "exercise.json"), "Generated and built-in costs disagree")
    check_bill(grid, base, 878)
    report.update(standard=base["teams"], types=sorted(BODIES), terrainHash=info["terrainHash"])
    slots = {p["id"]: p["slot"] for p in base["catalog"]}

    def equip(src, dest, uid, socket, part, total):
        expected = read(src)
        node = by_id(expected["roster"])[uid]["equipment"]
        for slot in socket.split("/"):
            parent = node
            node, = [c for c in parent["children"] if slots[c["part"]] == slot]
        if part == "none":
            parent["children"].remove(node)
        else:
            node["part"] = part
        bill = run("equip", "--scenario", src, "--unit", uid, "--socket", socket, "--part", part, "--out", dest)
        remember(dest)
        check(read(dest) == expected, f"Refit changed more than {uid} {socket}")
        return check_bill(expected, bill, total)[uid]

    courier = equip("exercise.json", "courier.json", "A1", "link", "courier", 874)
    check(courier["regularDelay"] == courier["bonusDelay"] == 12, "Link swap lost its child")
    regular = equip("courier.json", "regular.json", "A1", "link/channel", "regular", 871)
    check(regular["regularDelay"] == 12 and regular["bonusDelay"] is None, "Channel swap did not filter")
    equip("regular.json", "badge.json", "A1", "trim/badge", "wave", 871)
    detached = equip("badge.json", "detached.json", "A8", "link", "none", 860)
    check(detached["regularDelay"] is None and detached["bonusDelay"] is None, "Detached link still active")
    no_map = equip("detached.json", "edited.json", "A9", "map", "none", 856)
    check(not no_map["chart"] and no_map["bonusDelay"] == 0, "Removing map affected unrelated parts")
    for unit, part in (("A8", "all"), ("A1", "wave")):
        run("equip", "--scenario", "edited.json", "--unit", unit, "--socket", "link/channel",
            "--part", part, "--out", "invalid.json", error="EQUIPMENT")

    budget = ("budget", "--scenario", "edited.json", "--team", "A", "--limit")
    run(*budget, 855, "--out", "below.json", error="BUDGET")
    exact = run(*budget, 856, "--out", "exact.json")
    remember("exact.json")
    final = read("edited.json")
    by_id(final["teams"])["A"]["budget"] = 856
    check(read("exact.json") == final, "Changing a budget changed the scenario")
    check_bill(final, exact, 856, 856)
    run("equip", "--scenario", "exact.json", "--unit", "A6", "--socket", "trim", "--part", "stripe",
        "--out", "excess.json", error="BUDGET")
    over = read("exact.json")
    by_id(over["teams"])["A"]["budget"] -= 1
    (out / "over.json").write_text(json.dumps(over), encoding="utf-8")
    remember("over.json")
    run("run", "--scenario", "over.json", "--out", "blocked", error="BUDGET")
    report.update(edited=exact["teams"], overByOneRejected=True, invalidSocketsRejected=True)

    user = ("--user", "user")
    scenario = ("--scenario", "exact.json")
    draft = ("--draft", "user/drafts/Exercise.json")
    profile = ("--profile", "user/profiles/test.exercise.json")
    saved = run("draft", *scenario, "--name", "Exercise", *user)
    check(saved["saved"] and saved["canPlay"] and not saved["issues"], "Draft was not playable")
    remember(draft[1])
    copy = read(draft[1])["scenario"]
    check(copy == dict(final, scenarioId=copy["scenarioId"]), "Draft lost equipment or other inputs")
    published = run("export", *draft, *user, "--id", "test.exercise", "--name", "Exercise")
    check(published["published"] and published["scenario"]["terrainHash"] == info["terrainHash"], "Export failed")
    remember(profile[1])
    remember("user/mods/test.exercise")
    mod = read("user/mods/test.exercise/scenarios/grid.json")
    types = [dict(a, nameKey=b["nameKey"]) for a, b in zip(final["unitCatalog"], mod["unitCatalog"], strict=True)]
    check(mod == dict(final, scenarioId=mod["scenarioId"], unitCatalog=types), "Export changed simulation inputs")
    run("mods", "validate", *profile, *user)

    def verify_recording(label, game, expected):
        remember(label)
        folder = out / label
        check(read(folder / "initial.json")["scenario"] == expected, f"{label} loaded different inputs")
        replay = run("replay", label, "--verify")
        check(replay["verified"] and replay["states"] == game["result"]["tick"] + 1
              and all(game[k] == replay[k] for k in ("matchId", "teams", "result")), f"{label} replay mismatch")
        notices = check_notices(folder, expected, game["result"]["tick"])
        evidence = {name: digest(folder / (name + ".ndjson")) for name in ("events", "checks", "inputs")}
        evidence["snapshots"] = fingerprint(folder / "snapshots")
        check(evidence["snapshots"], f"{label} missing snapshots")
        report["cases"][label] = dict(result=game["result"], teams=game["teams"], states=replay["states"],
                                      verified=True, receipts=notices, checksSha256=evidence["checks"],
                                      eventsSha256=evidence["events"], snapshots=len(evidence["snapshots"]))
        return evidence

    baseline = None
    for label, source, expected in [("plain", scenario, final), ("draft", draft, copy), ("mod", profile, mod)]:
        check(run("costs", *source, *user) == dict(exact, scenarioId=expected["scenarioId"]),
              f"{label} reloaded different equipment or costs")
        game = run("run", *source, *user, "--out", label)
        check(game["placementCalls"] == game["phaseCalls"] == 0, "Unexpected model call")
        original = verify_recording(label, game, expected)
        child = label + "-branch"
        fork = run("branch", label, "--tick", 37, "--team", "A", "--choice", "bonus", "--out", child)
        check(fork["parentId"] == game["matchId"] and fork["comparison"]["firstDifferentTick"] == 38,
              f"{label} did not preserve the prefix through tick 37")
        branched = verify_recording(child, fork, expected)
        if baseline is None:
            baseline = (original, branched)
            check(run("compare", label, child) == fork["comparison"], "Independent comparison disagrees")
        else:
            check((original, branched) == baseline, f"{label} diverged from plain scenario or its branch")
    for name, original in sources.items():
        path = out / name
        check(original == (fingerprint(path) if path.is_dir() else digest(path)), f"Input changed: {name}")
    check(installed == fingerprint(content), "Installed content changed")
    report.update(sourcesUnchanged=True, equivalentRecordings=True, equivalentBranches=True, firstChangedTick=38)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, default=RELEASE, help="Linux CLI executable or Release DLL")
    parser.add_argument("--out", type=Path, required=True, help="New evidence directory")
    args = parser.parse_args()
    entry, out = args.cli.resolve(), args.out.resolve()
    if not entry.is_file():
        parser.error("Build the Release CLI first or use --cli.")
    try:
        out.mkdir(parents=True, exist_ok=False)
    except OSError:
        parser.error("Choose a new writable --out directory.")
    report = {"passed": False, "commands": [], "cases": {}}
    try:
        accept(entry, out, report)
        report["passed"] = True
    except (ValueError, LookupError, TypeError, OSError, subprocess.SubprocessError) as error:
        report["error"] = str(error) if isinstance(error, (ValueError, KeyError)) else type(error).__name__
    text = json.dumps(report, indent=2, ensure_ascii=False) + "\n"
    (out / "report.json").write_text(text, encoding="utf-8")
    print(text, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
