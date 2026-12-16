"""Verify an offline, hand-authored field from empty grid to draft, exported pack and replay."""

import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
RELEASE = ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"


def check(condition, detail):
    if not condition:
        raise ValueError(detail)


def fingerprint(folder):
    return {p.relative_to(folder).as_posix(): sha256(p.read_bytes()).hexdigest()
            for p in sorted(folder.rglob("*")) if p.is_file()}


def edit(grid):
    """All edits happen in the saved grid. The original generator recipe deliberately stays unchanged."""
    grid["scenarioId"] = "tidepool"
    grid["environment"] = {"hour": 17, "weather": "haze"}
    grid["matchSeed"] = 109
    grid["timeLimitSeconds"] = 10
    grid["phaseTimesSeconds"] = [1]
    grid["scoreRule"] = {"collectPoints": 3, "bonusPoints": 5, "limit": 3, "simultaneous": "share"}
    grid["teams"][0].update(name="夕凪", color="#C55422")
    grid["teams"][1].update(name="潮風", color="#32749A")
    terrain = grid["map"]
    terrain["seaLevel"] = -1
    for z in range(terrain["depth"]):
        for x in range(terrain["width"]):
            i = z * terrain["width"] + x
            height = 1 + x % 3 if z < 7 else 6 - z
            terrain["heights"][i] = height
            terrain["land"][i] = height > terrain["seaLevel"]
            grid["regions"]["ground"][i] = z < 6
            grid["regions"]["air"][i] = x < 12

    def rover(team, x, delay):
        return {"id": team + "1", "team": team, "type": "rover", "position": {"x": x, "y": 1 + x % 3, "z": 2},
                "fixed": False, "delayTicks": delay, "readyTick": 0}

    grid["roster"] = [rover("A", 1, 0), rover("B", 11, 2)]
    grid["tasks"] = [{"id": "bell", "kind": "collect", "layer": "ground", "x": 3, "z": 2, "opensAt": 0}]
    grid["slots"] = [{"id": "quay", "team": "B", "layer": "surface", "position": {"x": 5, "y": -1, "z": 9}}]


def verify(entry, out, report):
    home = str(out / "home")
    env = dict(os.environ, HOME=home, XDG_DATA_HOME=home, APPDATA=home, LOCALAPPDATA=home, DOTNET_CLI_HOME=home,
               DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    cli = ["dotnet", str(entry)] if entry.suffix.lower() == ".dll" else [str(entry)]

    def run(*args, exit_code=0, error=None):
        result = subprocess.run([*cli, "field", *args], capture_output=True, cwd=out, env=env, timeout=60)
        item = {"args": args, "expected": exit_code, "exitCode": result.returncode}
        report["commands"].append(item)
        payload = json.loads(result.stderr if result.returncode else result.stdout)
        if "code" in payload:
            item["code"] = payload["code"]
        check(result.returncode == exit_code, f"{args[0]} returned {result.returncode}, expected {exit_code}")
        if error:
            check(payload.get("code") == error, f"{args[0]} expected error {error}")
        return payload

    def read(path):
        return json.loads((out / path).read_bytes())

    content = entry.parent / "content"
    original = fingerprint(content)
    check("mods/pf.survey/manifest.json" in original, "Missing built-in survey pack")
    user = ("--user", "user")
    blank = ("empty", "--width", "16", "--depth", "12", "--out", "empty.json")
    check(not run(*blank)["canPlay"], "New grid should need units and tasks")
    empty_bytes = (out / "empty.json").read_bytes()
    grid = json.loads(empty_bytes)
    check(not grid["roster"] and not grid["tasks"] and len(grid["map"]["land"]) == 192, "Wrong empty grid")
    run(*blank, exit_code=4, error="SAVE")
    incomplete = run("draft", "--scenario", "empty.json", "--name", "未完成", *user)
    check(incomplete["saved"] and not incomplete["canPlay"] and incomplete["issues"], "Missing draft diagnostics")
    unfinished = ("--draft", "user/drafts/未完成.json")
    run("run", *unfinished, *user, "--out", "blocked", exit_code=2, error="EMPTY")
    run("export", *unfinished, *user, "--name", "Incomplete", "--id", "test.empty", exit_code=2, error="EMPTY")
    check(not (out / "blocked").exists() and not (out / "user/mods/test.empty").exists(),
          "Invalid draft produced a recording or pack")

    edit(grid)
    edited = json.dumps(grid, ensure_ascii=False, indent=2).encode("utf-8")
    (out / "manual.json").write_bytes(edited)
    plain = ("--scenario", "manual.json")
    draft = ("--draft", "user/drafts/磯辺.json")
    profile = ("--profile", "user/profiles/test.tidepool.json")
    info = run("validate", "manual.json")
    save = ("draft", *plain, *user, "--name", "磯辺")
    saved = run(*save)
    check(saved["canPlay"] and not saved["issues"], "Completed draft failed validation")
    drafts = fingerprint(out / "user/drafts")
    run(*save, exit_code=4, error="SAVE")
    document = read(draft[1])
    copy = document["scenario"]
    check(copy["scenarioId"] != grid["scenarioId"] and copy == dict(grid, scenarioId=copy["scenarioId"]),
          "Save As must preserve all scenario data except the new ID")
    expected_packs = {p["id"]: p["version"] for p in document["origin"]["packs"]}
    check(set(expected_packs) == {"pf.base", "pf.survey"}, "Draft did not bind the standard pack set")
    run("run", *draft, *plain, "--out", "blocked", exit_code=2, error="USAGE")
    run("run", *draft, "--seed", "9", "--out", "blocked", exit_code=2, error="USAGE")
    run("run", *user, "--root", "user/mods", "--out", "blocked", exit_code=2, error="USAGE")
    check(not (out / "blocked").exists(), "Multiple inputs were accepted")

    # Every operation starts a separate CLI process. No model name, placement override or service is supplied.
    def play(label, source, expected):
        trace = label + ".ndjson"
        again = label + "-replay.ndjson"
        game = run("run", *source, "--out", label, "--trace", trace)
        check(game["placementCalls"] == 0 and game["result"]["winner"] == "A"
              and game["result"]["reason"] == "score", f"{label} manual result differs")
        check(read(label + "/initial.json")["scenario"] == expected, f"{label} changed scenario on load")
        replay = run("replay", label, "--verify", "--trace", again)
        check(replay["verified"] and replay["matchId"] == game["matchId"]
              and replay["teams"] == game["teams"] and replay["result"] == game["result"],
              f"{label} replay result differs")
        raw = (out / trace).read_bytes()
        check(raw == (out / again).read_bytes() and replay["states"] == len(raw.splitlines())
              and replay["states"] == game["result"]["tick"] + 1, f"{label} replay trace differs")
        outcome = {"result": game["result"], "teams": game["teams"], "placementCalls": game["placementCalls"],
                   "states": replay["states"], "traceSha256": sha256(raw).hexdigest(), "replay": True}
        report["cases"][label] = outcome
        return outcome

    baseline = play("manual", (*plain, *user), grid)
    check(play("draft", (*draft, *user), copy) == baseline, "Draft diverged from typed input")
    publish = ("export", *draft, *user, "--name", "磯辺の調査", "--id", "test.tidepool")
    published = run(*publish)
    check(published["published"] and published["scenario"]["terrainHash"] == info["terrainHash"],
          "Export changed the grid")
    pack = out / "user/mods/test.tidepool"
    files = fingerprint(pack)
    profile_bytes = (out / profile[1]).read_bytes()
    manifest = read(pack / "manifest.json")
    check({p["id"]: p["version"] for p in manifest["requires"]} == expected_packs,
          "Exported dependencies are not pinned")
    entries = {item["kind"]: read(pack / item["file"]) for item in manifest["content"]}
    published_grid = entries["scenario"]
    locale = entries["locale"]
    check(locale["language"] == "ja" and all(locale["strings"].get(t["nameKey"]) for t in published_grid["unitCatalog"]),
          "Missing published unit translations")
    check(published_grid == dict(grid, scenarioId=published_grid["scenarioId"], unitCatalog=[
        dict(t, nameKey=u["nameKey"]) for t, u in zip(grid["unitCatalog"], published_grid["unitCatalog"], strict=True)
    ]), "Export changed simulation inputs")
    run(*publish, exit_code=4, error="SAVE")
    installed = run("mods", "validate", *profile, *user)
    check(play("export", (*profile, *user), published_grid) == baseline, "Published result differs")
    check(run("mods", "validate", *profile, "--root", "export/content") == installed,
          "Explicit full pack root differs from built-ins plus user packs")
    run("export", *plain, *user, "--id", "test.plain", "--name", "手入力")
    run("export", *profile, *user, "--id", "test.copy", "--name", "写し")
    check(play("copy", ("--profile", "user/profiles/test.copy.json", *user),
               read("user/mods/test.copy/scenarios/grid.json")) == baseline, "Profile Save As diverged")
    check(files == fingerprint(pack) and profile_bytes == (out / profile[1]).read_bytes()
          and drafts == fingerprint(out / "user/drafts") and edited == (out / "manual.json").read_bytes()
          and empty_bytes == (out / "empty.json").read_bytes() and original == fingerprint(content),
          "An existing source, draft, profile or pack changed")
    report.update(sourcesUnchanged=True, incompleteBlocked=True, dependencies=expected_packs,
                  terrainHash=info["terrainHash"], equalTraces=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, default=RELEASE, help="Published CLI executable or Release DLL")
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
        verify(entry, out, report)
        report["passed"] = True
    except (ValueError, TypeError, KeyError, OSError, subprocess.SubprocessError) as exc:
        report["error"] = str(exc) if isinstance(exc, ValueError) else type(exc).__name__
    data = json.dumps(report, ensure_ascii=False, indent=2) + "\n"
    (out / "report.json").write_text(data, encoding="utf-8")
    print(data, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
