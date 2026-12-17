"""Offline acceptance for the arena, equipment trees and private round receipts."""

import argparse
from collections import Counter
from hashlib import sha256
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys


ROOT = Path(__file__).resolve().parents[1]
RELEASE = ROOT / "src/Parallax.Cli/bin/Release/net10.0" / ("Parallax.Cli.exe" if os.name == "nt" else "Parallax.Cli")
BODIES = {"infantry": 20, "tank": 120, "carrier": 75, "jet": 155, "ship": 180,
          "rover": 30, "skimmer": 45, "diver": 50, "tilt": 65}
BASE = {"rig": 0, "radio": 6, "courier": 2, "all": 5, "regular": 2, "bonus": 3,
        "chart": 4, "stripe": 1, "pennant": 3, "sun": 2, "wave": 2}
# Numbered parts in ascending ID order. The CLI price table is itself under test.
PRICES = {
    "arena": [10, 11, 14, 13, 13, 11, 14, 12, 15, 9],
    "deck": [5, 5, 5, 7, 6, 5, 6, 6, 5, 6],
    "charm": [6, 6, 6, 5, 7, 5, 6, 6, 5, 5],
    "cell": [2, 4, 6, 8, 8, 9, 6, 5, 6, 7],
    "vest": [3, 5, 7, 7, 8, 10, 9, 7, 8, 9],
    "mind": [2, 2, 3, 3, 4, 5, 4, 3, 3, 5],
    "pack": [3, 6, 5, 4, 5, 5, 3, 6, 7, 7],
    "roll": [2, 3, 3, 5, 4, 2, 5, 5, 3, 5],
    "supply": [3, 5, 4, 5, 5, 3, 4, 6, 2, 4],
    "cover": [1, 1, 1, 1, 2, 1, 1, 1, 1, 1],
}
EXTRAS = {f"{slot}-{i:02d}": price for slot, prices in PRICES.items() for i, price in enumerate(prices, 1)}
COST = BASE | EXTRAS
SOCKETS = {"arena": ["deck", "cell", "vest", "mind"], "deck": ["charm"], "pack": ["roll", "supply", "cover"]}
PERIOD, AWARD = 30, 3


class Failure(Exception):
    pass


def check(ok, message):
    if not ok:
        raise Failure(message)


def read(path):
    return json.loads(path.read_bytes())


def digest(path):
    return sha256(path.read_bytes()).hexdigest()


def fingerprint(path):
    if path.is_file():
        return digest(path)
    return {p.relative_to(path).as_posix(): digest(p) for p in path.rglob("*") if p.is_file()}


def indexed(rows, key="id"):
    result = {r[key]: r for r in rows}
    check(len(result) == len(rows), "Duplicate identifier")
    return result


def walk(node):
    yield node["part"]
    for child in node["children"]:
        yield from walk(child)


def cost(node):
    return sum(COST[part] for part in walk(node))


def slot(node):
    return node["part"].split("-")[0]


def child(node, name):
    match, = (c for c in node["children"] if slot(c) == name)
    return match


def check_catalog(kits, catalog):
    check((kits["periodTicks"], kits["koPoints"]) == (PERIOD, AWARD), "Wrong round or award")
    parts = indexed(kits["parts"])
    check(parts.keys() == EXTRAS.keys(), "Expected 60 arena parts and 40 cargo parts")
    check({p["id"]: p["price"] for p in catalog} == COST and len(catalog) == 111, "Price list changed")
    entries = indexed(catalog)
    seen = Counter()
    for key, root in (("kits", "arena"), ("cargo", "pack")):
        choices = indexed(kits[key], "number")
        check(set(choices) == set(range(1, 11)), "Missing preset")
        for number, selection in choices.items():
            node = selection["equipment"]
            check(node["part"] == f"{root}-{number:02d}" and selection["name"] and
                  selection["price"] == cost(node), "Wrong preset contents or price")
            seen.update(walk(node))
    check(seen == Counter(EXTRAS.keys()), "Presets must use every new part exactly once")
    for name, item in parts.items():
        group = name.split("-")[0]
        expected = dict(id=name, slot=group, price=EXTRAS[name], sockets=SOCKETS.get(group, []))
        check(entries[name] == expected and item["name"] and item["effect"] and
              all(item[k] == v for k, v in expected.items()), "Kit and catalog disagree")
    return {k["equipment"]["part"]: k for name in ("kits", "cargo") for k in kits[name]}


def check_bill(grid, bill):
    roster, charged = indexed(grid["roster"]), indexed(bill["units"])
    check(grid["scenarioId"] == bill["scenarioId"] and roster.keys() == charged.keys(), "Cost roster changed")
    limits = {t["id"]: t["budget"] for t in grid["teams"]}
    totals = Counter()
    for uid, u in roster.items():
        body, gear = BODIES[u["type"]], cost(u["equipment"])
        line = charged[uid]
        check(all(line[k] == u[k] for k in ("team", "type", "equipment")), "Wrong equipment in bill")
        check((line["body"], line["parts"], line["total"]) == (body, gear, body + gear), "Wrong unit price")
        totals[u["team"]] += body + gear
    expected = {k: dict(id=k, budget=n, spent=totals[k], remaining=n - totals[k]) for k, n in limits.items()}
    check(indexed(bill["teams"]) == expected and all(row["remaining"] >= 0 for row in expected.values()),
          "Incorrect charge or unplayable budget")
    return totals


def profile(root, kits):
    terminal, cargo = (child(root, name) for name in ("arena", "pack"))
    for part in (terminal, cargo):
        check(kits[part["part"]]["equipment"] == part, "Unexpected preset tree in match")
    result = kits[terminal["part"]]["profile"].copy()
    modifiers = kits[cargo["part"]]["profile"]
    for key, stat in (("maxHp", "hp"), ("maxEnergy", "energy"), ("guard", "guard"), ("healing", "healing")):
        result[key] += modifiers[stat]
    return result


# All ten presets have five-card cycles. Express the routines as repeating index patterns.
ORDER = {2: (4, 3, 2, 1, 0), 3: (0, 2, 4, 1, 3), 4: (0, 0, 1, 1, 2, 2, 3, 3, 4, 4),
         9: (0, 1, 2, 3, 4, 3, 2, 1)}
ENERGY = {1: 4, 2: 3, 3: 2}


def own_choice(own, stats):
    """Predict a card from the unit's own equipment and previous receipt only."""
    en, routine = own["energy"], stats["technique"]
    if en < 2:
        return 4, "empty"
    if routine == 5 and en == 2:
        return 4, "save"
    if routine == 6 and own["hp"] * 100 <= stats["maxHp"] * 35 and own["lastCard"] != 4:
        return 4, "heal"
    deck = ["光波葉".index(kind) + 1 for kind in stats["cycle"]]
    pattern = ORDER.get(routine, (0, 1, 2, 3, 4))
    start = pattern[own["plays"] % len(pattern)]
    cards = deck[start:] + deck[:start]
    selected = cards[0]
    if routine == 7 and en < ENERGY[selected]:
        return next((c, "cheap") for c in cards if ENERGY[c] <= en)
    if routine == 8 and selected == own["lastCard"]:
        other = next(c for c in cards if c != selected)
        return (other, "change") if ENERGY[other] <= en else (4, "empty")
    if routine == 10 and en == stats["maxEnergy"] and selected != min(cards):
        return min(cards), "full"
    return (selected, "cycle") if ENERGY[selected] <= en else (4, "empty")


def apply_receipt(e, previous, stats):
    # Rebuild only the recipient's ledger. No other unit, position or task can be part of this event.
    check(e.keys() == {"tick", "sequence", "reason", "unitId", "teamId", "taskId", "noticeId", "before",
                       "after", "points"} and e["taskId"] is None and e["noticeId"] is None,
          "Receipt disclosed additional information")
    hp, en, card = map(int, e["after"].split("/"))
    check(e["before"] == f"{previous['hp']}/{previous['energy']}" and e["after"] == f"{hp}/{en}/{card}",
          "Receipt continuity failure")
    outcome = e["reason"].removeprefix("arena-")
    check(outcome in ("win", "lose", "draw", "play", "recover", "ko", "down", "double", "return", "bye"),
          "Unknown receipt outcome")
    check(0 <= hp <= stats["maxHp"] and 0 <= en <= stats["maxEnergy"] and 0 <= card <= 4, "Invalid balance")
    check((hp == 0) == (outcome in ("down", "double")) and
          (previous["hp"] == 0) == (outcome == "return"), "Wrong reset or fall")
    if outcome in ("return", "bye"):
        expected, choice = (previous["hp"], previous["energy"]), "idle"
        if outcome == "return":
            expected, choice = (stats["maxHp"], stats["maxEnergy"]), "reset"
        check(card == 0 and (hp, en) == expected, "Bad inactive round")
    else:
        predicted, choice = own_choice(previous, stats)
        check(card == predicted, "Submitted card cannot be explained by local data")
    if card == 4:
        check(en == stats["maxEnergy"], "Recovery did not restore energy")
    elif card in ENERGY:
        remaining = previous["energy"] - ENERGY[card]
        check(remaining >= 0 and en == min(stats["maxEnergy"], remaining + stats["regen"]), "Bad energy cost")
    ko = outcome in ("ko", "double")
    check(e["points"] == AWARD * ko, "Incorrect award")
    return dict(hp=hp, energy=en, plays=previous["plays"] + (1 <= card <= 3), lastCard=card,
                outcome=outcome, change=hp - previous["hp"], knockouts=previous["knockouts"] + ko,
                points=previous["points"] + e["points"], falls=previous["falls"] + (hp == 0), choice=choice)


def check_ledger(folder, initial, profiles, tick, summary):
    roster = indexed(initial["scenario"]["roster"])
    check(summary["verified"] and summary["scenarioId"] == initial["scenario"]["scenarioId"] and
          (summary["tick"], summary["round"]) == (tick, tick // PERIOD), "Incorrect arena seek")
    current = {uid: dict(hp=p["maxHp"], energy=p["maxEnergy"], plays=0, lastCard=0, outcome="ready",
                         change=0, knockouts=0, points=0, falls=0, choice="idle") for uid, p in profiles.items()}
    check(current == {u["id"]: u["arena"] for u in initial["state"]["units"] if "arena" in u},
          "Initial balances disagree with installed equipment")
    survey, counts, actions = Counter(), Counter(), Counter()
    for sequence, line in enumerate((folder / "events.ndjson").read_bytes().splitlines()):
        e = json.loads(line)
        if e["tick"] > tick:
            break
        check(e["sequence"] == sequence, "Non-contiguous events")
        uid, team = e["unitId"], e["teamId"]
        if e["reason"] == "point":
            survey[team] += e["points"]
        elif e["reason"].startswith("arena-"):
            counts[uid] += 1
            check(uid in current and team == roster[uid]["team"] and e["tick"] == PERIOD * counts[uid],
                  "Wrong recipient or missing round")
            current[uid] = apply_receipt(e, current[uid], profiles[uid])
            actions[current[uid]["choice"]] += 1
        else:
            check(e["points"] == 0, "Unexplained score")
    units = indexed(summary["units"])
    check(units.keys() == profiles.keys(), "Missing or unexpected terminal")
    arena = {"A": 0, "B": 0}
    for uid, state in current.items():
        row = units[uid]
        check(counts[uid] == tick // PERIOD and row["profile"] == profiles[uid] and row["team"] == roster[uid]["team"],
              "Arena report lost equipment, team or rounds")
        check(row["state"] == state, "Personal ledger disagrees")
        arena[row["team"]] += state["points"]
    teams = {t: dict(id=t, arena=n, survey=survey[t], score=n + survey[t]) for t, n in arena.items()}
    check(indexed(summary["teams"]) == teams, "Survey and arena scores do not balance")
    return sum(counts.values()), arena, dict(actions)


def accept(entry, out, report):
    home = str(out / "home")
    env = dict(os.environ, HOME=home, XDG_DATA_HOME=home, APPDATA=home, LOCALAPPDATA=home,
               DOTNET_CLI_HOME=home, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", OLLAMA_NO_CLOUD="1")
    cli = ["dotnet", str(entry)] if entry.suffix.lower() == ".dll" else [str(entry)]
    content = entry.parent / "content"
    installed = fingerprint(content)
    sources = {}

    def remember(name):
        sources[name] = fingerprint(out / name)

    def run(*args, error=None):
        args = list(map(str, args))
        item = {"args": args, "expectedError": error}
        report["commands"].append(item)
        dest = out / args[args.index("--out") + 1] if "--out" in args else None
        used = dest is not None and dest.exists()
        proc = subprocess.run([*cli, "field", *args], capture_output=True, stdin=subprocess.DEVNULL,
                              cwd=out, env=env, timeout=180)
        item["exitCode"] = proc.returncode
        expected = {None: 0, "REPLAY_MISMATCH": 3, "SAVE": 4}.get(error, 2)
        check(proc.returncode == expected, f"Unexpected field {args[0]} exit code")
        result = json.loads(proc.stderr if error else proc.stdout)
        if error:
            check(result["code"] == error, f"Expected {error} from field {args[0]}")
            item["code"] = error
            check(dest is None or used or not dest.exists(), "Rejected operation created output")
        elif dest is not None:
            check(dest.exists() and not used, "Output must use a fresh path")
            remember(args[args.index("--out") + 1])
        return result

    info = run("generate", "--preset", "arena", "--out", "arena.json")
    grid = read(out / "arena.json")
    check(info["valid"] and info["scenarioId"] == "arena" and info["units"] == 18 and info["teams"] == 2 and
          indexed(grid["unitCatalog"]).keys() == BODIES.keys(), "Invalid arena scenario")
    for team in ("A", "B"):
        check(sorted(u["type"] for u in grid["roster"] if u["team"] == team) == sorted(BODIES), "Missing type")
    bill = run("costs", "--preset", "arena")
    totals = check_bill(grid, bill)
    check(totals == {"A": 1373, "B": 1365}, "Initial charges changed")
    kits = check_catalog(run("kits"), bill["catalog"])
    report.update(parts=len(EXTRAS), catalogSize=len(COST), standard=bill["teams"], terrainHash=info["terrainHash"],
                  kits=10, cargo=10, arenaParts=60, cargoParts=40)

    def edit(src, dest, command, *options):
        expected = read(out / src)
        root = indexed(expected["roster"])["A1"]["equipment"]
        opts = dict(zip(options[::2], options[1::2], strict=True))
        if command == "fit":
            # The two fitted subtrees follow all existing base sockets in canonical order.
            existing = {slot(c): c for c in root["children"]}
            root["children"] = [c for c in root["children"] if slot(c) not in ("arena", "pack")]
            for opt, name in (("--kit", "arena"), ("--pack", "pack")):
                if opt not in opts and name in existing:
                    root["children"].append(existing[name])
                elif opts.get(opt, "none") != "none":
                    root["children"].append(kits[f"{name}-{opts[opt]:02d}"]["equipment"])
        else:
            node = root
            for part in opts["--socket"].split("/"):
                node = child(node, part)
            node["part"] = opts["--part"]
        charges = run(command, "--scenario", src, "--unit", "A1", *options, "--out", dest)
        check(read(out / dest) == expected, "Edit altered unrelated parts or dropped children")
        return check_bill(expected, charges)

    edit("arena.json", "solo.json", "fit", "--pack", "none")
    edit("solo.json", "blank.json", "fit", "--kit", "none")
    for n in range(1, 11):
        edit("blank.json", f"set{n}.json", "fit", "--kit", n, "--pack", 11 - n)
    changed = edit("arena.json", "refit.json", "fit", "--kit", 2)
    edit("arena.json", "deck.json", "equip", "--socket", "arena/deck", "--part", "deck-10")
    edit("deck.json", "pack.json", "equip", "--socket", "pack", "--part", "pack-01")
    plus = edit("pack.json", "charm.json", "equip", "--socket", "arena/deck/charm", "--part", "charm-05")
    check(plus["A"] == totals["A"] - 1 and changed["A"] == totals["A"] - 3, "Unexpected price delta")
    fit = ("fit", "--scenario", "arena.json", "--unit", "A1")
    for args, error in [((), "USAGE"), (("--kit", 0), "EQUIPMENT"), (("--pack", 11), "EQUIPMENT")]:
        run(*fit, *args, "--out", "invalid.json", error=error)
    for src, socket, part in (("blank.json", "pack/supply", "supply-01"),
                              ("arena.json", "arena/deck/charm", "cover-02")):
        run("equip", "--scenario", src, "--unit", "A1", "--socket", socket, "--part", part, "--out", "invalid.json",
            error="EQUIPMENT")
    run(*fit, "--kit", 2, "--out", "arena.json", error="SAVE")
    exact = run("budget", "--scenario", "arena.json", "--team", "A", "--limit", totals["A"], "--out", "exact.json")
    limited = read(out / "arena.json")
    indexed(limited["teams"])["A"]["budget"] = totals["A"]
    check(read(out / "exact.json") == limited, "Budget altered equipment")
    check_bill(limited, exact)
    run("equip", "--scenario", "exact.json", "--unit", "A1", "--socket", "arena/deck/charm", "--part", "charm-05",
        "--out", "invalid.json", error="BUDGET")
    run("fit", "--scenario", "exact.json", "--unit", "A1", "--kit", 3, "--out", "invalid.json", error="BUDGET")
    indexed(limited["teams"])["A"]["budget"] -= 1
    (out / "over.json").write_text(json.dumps(limited), encoding="utf-8")
    remember("over.json")
    run("run", "--scenario", "over.json", "--out", "blocked", error="BUDGET")
    report.update(overByOneRejected=True, invalidSocketsRejected=True)

    def match(name, source, expected, end, winner, scores):
        game = run("run", *source, "--out", name)
        folder = out / name
        initial = read(folder / "initial.json")
        check(initial["scenario"] == expected and game["placementCalls"] == game["phaseCalls"] == 0,
              "Match used different settings or contacted a model")
        replay = run("replay", name, "--verify")
        check(replay["verified"] and replay["states"] == end + 1 and replay["matchId"] == game["matchId"] and
              replay["teams"] == game["teams"] and replay["result"] == game["result"] ==
              dict(tick=end, reason="score", winner=winner), "Run and replay disagree")
        check({t["id"]: t["score"] for t in game["teams"]} == scores, "Wrong final score")
        profiles = {u["id"]: profile(u["equipment"], kits) for u in expected["roster"]
                    if any(slot(c) == "arena" for c in u["equipment"]["children"])}
        check(len(profiles) == (0 if name == "exercise" else 18), "Wrong number of participants")
        if name == "standard":
            for tick in (29, 30):
                view = run("arena", name, "--tick", tick)
                check_ledger(folder, initial, profiles, tick, view)
            run("arena", name, "--tick", end + 1, error="TICK")
        summary = run("arena", name)
        count, points, choices = check_ledger(folder, initial, profiles, end, summary)
        check({t["id"]: t["score"] for t in summary["teams"]} == scores, "Arena and replay disagree")
        last = read(folder / f"snapshots/{end:06d}.json")["state"]
        recorded = {u["id"]: u["arena"] for u in last["units"] if "arena" in u}
        check(recorded == {u["id"]: u["state"] for u in summary["units"]}, "Snapshot and terminal disagree")
        report["cases"][name] = dict(result=game["result"], teams=game["teams"], states=replay["states"],
                                     verified=True, receipts=count, arenaPoints=points, choices=choices,
                                     checksSha256=digest(folder / "checks.ndjson"),
                                     eventsSha256=digest(folder / "events.ndjson"))

    match("standard", ("--preset", "arena"), grid, 577, "A", {"A": 100, "B": 99})
    match("refit", ("--scenario", "refit.json"), read(out / "refit.json"), 600, "B", {"A": 98, "B": 103})
    legacy = read(content / "mods/pf.exercise/scenarios/exercise.json")
    match("exercise", ("--preset", "exercise"), legacy, 560, "B", {"A": 42, "B": 44})
    run(*fit, "--kit", 2, "--out", "standard/changed.json", error="PATH")

    # Change one private award on a copy and update the envelope. Even a seek to tick zero must verify the suffix.
    copy = out / "altered"
    shutil.copytree(out / "standard", copy)
    events = copy / "events.ndjson"
    rows = events.read_bytes().splitlines(keepends=True)
    index = next(i for i, row in enumerate(rows) if b'"reason":"arena-' in row and b'"points":0' in row)
    rows[index] = rows[index].replace(b'"points":0', b'"points":1')
    events.write_bytes(b"".join(rows))
    header = read(copy / "match.json")
    header["files"]["events.ndjson"] = digest(events)
    (copy / "match.json").write_text(json.dumps(header), encoding="utf-8")
    remember("altered")
    failure = run("arena", "altered", "--tick", 0, error="REPLAY_MISMATCH")
    check(failure["target"] == "events.ndjson" and failure["expected"] == digest(events)
          and failure["actual"] == digest(out / "standard/events.ndjson"), "Altered award was not detected")
    check(all(fingerprint(out / src) == value for src, value in sources.items()), "An input changed")
    check(fingerprint(content) == installed, "Installed content changed")
    report.update(tamperRejected=True, sourcesUnchanged=True, outputProtected=True,
                  totalStates=sum(case["states"] for case in report["cases"].values()))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, default=RELEASE, help="CLI executable or Release DLL")
    parser.add_argument("--out", type=Path, required=True, help="Unused evidence directory")
    args = parser.parse_args()
    entry, out = args.cli.resolve(), args.out.absolute()
    if not entry.is_file():
        parser.error("Build the Release CLI first or specify --cli.")
    if out.resolve().is_relative_to(entry.parent / "content") or any(
            (p / "initial.json").is_file() and (p / "match.json").is_file() for p in out.parents):
        parser.error("Choose a directory outside content and recordings.")
    try:
        out.mkdir(parents=True, exist_ok=False)
    except OSError:
        parser.error("Choose a new writable --out directory.")
    report = {"passed": False, "successful": False, "commands": [], "cases": {}}
    try:
        accept(entry, out, report)
        report.update(passed=True, successful=True)
    except Failure as error:
        report["error"] = str(error)
    except (ValueError, LookupError, TypeError, StopIteration, OSError, subprocess.SubprocessError) as error:
        report["error"] = type(error).__name__
    text = json.dumps(report, indent=2, ensure_ascii=True) + "\n"
    (out / "report.json").write_text(text, encoding="utf-8")
    print(text, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
