"""Verify the standalone Twin Cape example against the released field CLI."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parents[1]
PROFILES = {"morning": (8, "clear"), "sunset": (18, "clear"), "rain": (13, "rain")}


def require(condition, description):
    if not condition:
        raise ValueError(description)


def snapshot(folder):
    return {p.relative_to(folder).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in folder.rglob("*") if p.is_file()}


def read(path):
    return json.loads(path.read_bytes())


def check(cli, pack, work):
    def call(*args):
        return json.loads(subprocess.check_output([cli, "field", *args], cwd=work, timeout=120))

    original = snapshot(pack)
    mods = work / "mods"
    shutil.copytree(pack / "mods", mods)
    shutil.copytree(ROOT / "handoff/mods/pf.base", mods / "pf.base")
    shutil.copytree(pack / "profiles", work / "profiles")
    files = snapshot(mods)
    reference = None
    digest = None
    checks = []
    for name, (hour, weather) in PROFILES.items():
        scenario = f"twincape-{name}"
        source = ["--root", "mods", "--profile", f"profiles/{scenario}.json"]
        call("mods", "validate", *source)
        trace = f"{name}.ndjson"
        obj = call("run", *source, "--out", name, "--trace", trace)
        require(obj["placementCalls"] == obj["phaseCalls"] == 0, "Unexpected model access")
        committed = read(work / name / "initial.json")["scenario"]
        require(committed == read(pack / f"mods/demo.twincape/scenarios/{scenario}.json"), "Scenario changed")
        require(committed.pop("environment") == dict(hour=hour, weather=weather), "Wrong weather or hour")
        require(committed.pop("scenarioId") == scenario, "Wrong scenario")
        reference = reference or committed
        require(committed == reference, "Starting conditions differ between profiles")
        actual = hashlib.sha256((work / trace).read_bytes()).hexdigest()
        digest = digest or actual
        require(actual == digest, "Different match when time or weather changes")
        require(obj["result"] == dict(tick=1000, reason="time", winner="B"), "Unexpected end")
        require([team["score"] for team in obj["teams"]] == [15, 16], "Unexpected scores")
        checks.append(dict(profile=name, result=obj["result"], teams=obj["teams"]))
    require(snapshot(mods) == files and snapshot(pack) == original, "Content was modified")
    # Replay uses the saved copy of the content. Take the test installation out of the search path.
    mods.rename(work / "detached")
    for item in checks:
        name = item["profile"]
        before = snapshot(work / name)
        trace = f"{name}-replay.ndjson"
        replay = call("replay", name, "--verify", "--trace", trace)
        require(replay["verified"] and replay["states"] == 1001, "Incomplete replay")
        require(hashlib.sha256((work / trace).read_bytes()).hexdigest() == digest, "Replay changed")
        require(before == snapshot(work / name), "Replay modified the recording")
        item["states"] = replay["states"]
    return dict(passed=True, traceSha256=digest, checks=checks)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, required=True, help="Release CLI executable")
    parser.add_argument("--pack", type=Path, default=ROOT / "examples/TwinCape", help="Unpacked TwinCape folder")
    parser.add_argument("--out", type=Path, required=True, help="New report file")
    args = parser.parse_args()
    if args.out.exists():
        parser.error("Choose a new report file")
    with tempfile.TemporaryDirectory() as work:
        data = check(args.cli.resolve(), args.pack.resolve(), Path(work))
    with args.out.open("x", encoding="utf-8") as stream:
        json.dump(data, stream, ensure_ascii=False, indent=2)
        stream.write("\n")
    print(f"Three Twin Cape profiles, 3,003 verified states. Trace SHA-256 {data['traceSha256']}")


if __name__ == "__main__":
    main()
