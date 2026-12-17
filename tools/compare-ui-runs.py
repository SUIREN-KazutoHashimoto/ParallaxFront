"""Compare two graphical test runs from the same build, including every saved spectator view.

Pass the two --check-ui folders in the same order as the two --check-fields folders.
The simulation data must agree. PNG hashes are reported separately since the graphics
driver, window system and real-time effects can produce different pixels.
"""

import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import struct


def require(ok, detail):
    if not ok:
        raise ValueError(detail)


def read(path):
    return json.loads(path.read_bytes())


def image(path):
    data = path.read_bytes()
    require(data.startswith(b"\x89PNG\r\n\x1a\n\0\0\0\rIHDR") and
            data.endswith(b"\0\0\0\0IEND\xaeB\x60\x82"), f"Invalid or incomplete PNG: {path.name}")
    return struct.unpack(">II", data[16:24]), sha256(data).hexdigest()


def compare_saved_drafts(folders, views):
    # Save As assigns a new ID. Check each against its own saved source before
    # comparing the remaining bytes, including the complete content lock.
    scenarios, originals, ids = [], [], []
    for folder, view in zip(folders, views):
        raw = (folder / "user/drafts/coast.json").read_bytes()
        source = json.loads(raw)
        require(source["name"] == "coast" and source["scenario"] == json.loads(view)
                and view in raw, "Export view differs from its saved coast draft")
        identity = source["scenario"]["scenarioId"]
        require(re.fullmatch(r"draft-[0-9a-f]{32}", identity), "Invalid saved draft identifier")
        token = f'"scenarioId":"{identity}"'.encode("ascii")
        require(view.count(token) == raw.count(token) == 1, "Ambiguous saved draft identifier")
        scenarios.append(view.replace(token, b'"scenarioId":null'))
        originals.append(raw.replace(token, b'"scenarioId":null'))
        ids.append(identity)
    require(scenarios[0] == scenarios[1] and originals[0] == originals[1],
            "Different draft content or origin at export.json")
    return dict(independentIds=ids[0] != ids[1], sourceVerified=True,
                comparedWithoutIdSha256=sha256(originals[0]).hexdigest())


def compare_views(folders, report, expected):
    first, second = folders
    a, b = [read(folder / report) for folder in folders]
    require(a["passed"] and b["passed"] and a["build"] == b["build"], f"{report}: failed or different build")
    require(a["checks"] and a["checks"] == b["checks"], f"{report}: different checks")
    for key in ("engine", "result", "teams"):
        require(a.get(key) == b.get(key), f"{report}: different {key}")
    shots = {f.name for f in first.glob("*.png")}
    require(len(shots) == expected and shots == {f.name for f in second.glob("*.png")},
            f"{report}: incomplete or different screen list")
    require(all(Path(name).stem in a["checks"] for name in shots), f"{report}: unreported screenshot")
    if report == "fields.json":
        require("export.png" in shots, "Missing saved draft comparison")
    matches = {}
    for name in sorted(shots):
        data = Path(name).with_suffix(".json")
        raw = [(folder / data).read_bytes() for folder in folders]
        json.loads(raw[0])
        row = dict(viewSha256=[sha256(content).hexdigest() for content in raw])
        if report == "fields.json" and name == "export.png":
            row["savedDraft"] = compare_saved_drafts(folders, raw)
        else:
            require(raw[0] == raw[1], f"Different view data at {data}")
        (size, digest_a), (other, digest_b) = [image(folder / name) for folder in folders]
        require(min(size) > 0 and size == other, f"Different image dimensions at {name}: {size} vs {other}")
        matches[name] = dict(row, size=size, imageSha256=[digest_a, digest_b])
    same = sum(row["imageSha256"][0] == row["imageSha256"][1] for row in matches.values())
    identical = sum(row["viewSha256"][0] == row["viewSha256"][1] for row in matches.values())
    return dict(build=a["build"], checks=len(a["checks"]), screens=len(matches), identicalPngFiles=same,
                identicalViewFiles=identical, views=matches)


def compare(line, fields):
    clips = compare_views(line, "ui.json", 16)
    world = compare_views(fields, "fields.json", 56)
    require(clips["build"] == world["build"], "Different builds between modes")
    traces = {}
    fixtures = Path(__file__).resolve().parents[1] / "handoff/fixtures"
    for name in ("boundary", "boundary-4x", "boundary-restored", "late-bell"):
        golden = "mods/late-bell.ndjson" if name == "late-bell" else "p0/boundary.ndjson"
        data = (fixtures / golden).read_bytes().splitlines()
        for folder in line:
            require((folder / (name + ".ndjson")).read_bytes().splitlines() == data,
                    f"Different trace at {name}")
        traces[name] = len(data)
    for folder in line:
        require(read(folder / "late-bell.lock.json") == read(fixtures / "mods/late-bell.lock.json"),
                "Different MOD lock")
    displays = [read(folder / "ui.json")["display"] for folder in line]
    return dict(passed=True, displays=displays, line=clips, fields=world, referenceTraces=traces)


def exercise_records(folder, build):
    records = {}
    for manifest in (folder / "user/fields").glob("*/match.json"):
        meta, game = read(manifest), manifest.parent
        require(meta["build"] == build and meta["ruleset"] == "survey-v1", "Unexpected exercise build")
        scenario = read(game / "initial.json")["scenario"]
        require(scenario["scenarioId"] == "exercise", "Expected the exercise scenario")
        unit, = (u for u in scenario["roster"] if u["id"] == "A1")
        chart = any(p["part"] == "chart" for p in unit["equipment"]["children"])
        key = "withChart" if chart else "withoutChart"
        require(key not in records, "Duplicate exercise loadout")
        # Only read local files from the game folder. Never resolve a path supplied by a manifest.
        checksums = {p.relative_to(game).as_posix(): sha256(p.read_bytes()).hexdigest()
                     for p in game.rglob("*") if p.is_file() and p != manifest}
        require(meta["files"] == checksums, "A saved exercise file changed")
        result = read(game / "result.json")
        require(result.pop("matchId") == meta["matchId"], "Wrong result ID")
        del checksums["result.json"]
        records[key] = dict(files=checksums, result=result,
                            events=len((game / "events.ndjson").read_bytes().splitlines()),
                            checks=len((game / "checks.ndjson").read_bytes().splitlines()))
    require(len(records) == 2, "Both exercise loadouts are required")
    return records


def compare_exercise(folders, build):
    reports = [read(folder / "exercise.json") for folder in folders]
    require(reports[0] == reports[1] and reports[0]["checks"], "Exercise checks or result differ")
    records = [exercise_records(folder, build) for folder in folders]
    require(records[0] == records[1], "Different exercise inputs, checkpoints, events or outcomes")
    names = [{p.name for p in folder.glob("*.png")} for folder in folders]
    require(len(names[0]) == 19 and names[0] == names[1], "Expected 19 corresponding exercise screenshots")
    pairs = {}
    for name in sorted(names[0]):
        require(Path(name).stem in reports[0]["checks"], "Missing exercise screenshot assertion")
        (size, a), (other, b) = [image(folder / name) for folder in folders]
        require(size == other == (1280, 800), "Inconsistent exercise image size")
        pairs[name] = [a, b]
    for i in range(2):
        require(len({d[i] for d in pairs.values()}) == len(pairs), "Duplicate exercise image")
    return dict(checks=len(reports[0]["checks"]), screens=len(pairs), imageSha256=pairs,
                identicalPngFiles=sum(a == b for a, b in pairs.values()), recordings=records[0])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for mode in ("line", "fields"):
        parser.add_argument("--" + mode, nargs=2, type=Path, required=True, metavar=("FIRST", "SECOND"))
    parser.add_argument("--exercise", nargs=2, type=Path, metavar=("FIRST", "SECOND"))
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    try:
        report = compare(args.line, args.fields)
        if args.exercise:
            report["exercise"] = compare_exercise(args.exercise, report["fields"]["build"])
        with args.out.open("x", encoding="utf8") as stream:
            json.dump(report, stream, indent=2)
            stream.write("\n")
    except (KeyError, OSError, ValueError, TypeError) as error:
        parser.exit(1, f"UI comparison failed: {error}\n")
    for key in ("line", "fields"):
        group = report[key]
        print(f"{key}: {group['checks']} checks, {group['screens']} screens, "
              f"{group['identicalViewFiles']} identical JSON files, {group['identicalPngFiles']} identical PNGs")
    if report["fields"]["views"]["export.png"]["savedDraft"]["independentIds"]:
        print("export.json differs only in the Save As ID. Both saved coast drafts verified.")
    if args.exercise:
        group = report["exercise"]
        print(f"exercise: {group['checks']} checks, {group['screens']} screens, both loadouts reproduced")


if __name__ == "__main__":
    main()
