"""Check the supplied survey-v1 examples offline. Optionally compare with a built CLI."""

import argparse
from copy import deepcopy
from itertools import permutations, product
import json
import os
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory

from jsonschema import Draft202012Validator
from referencing import Registry, Resource


SDK = Path(__file__).resolve().parent
CONTRACTS = SDK / "contracts"
DEMO = SDK / "mods/demo.harbor"
PROFILES = ("harbor-recipe", "harbor-grid")
FIXED_SCENARIOS = ("exercise", "arena")
LEGACY_PARTS = {"rig": "root", "radio": "link", "courier": "link", "all": "channel",
                "regular": "channel", "bonus": "channel", "chart": "map", "stripe": "trim",
                "pennant": "trim", "sun": "badge", "wave": "badge"}
LEGACY_SOCKETS = {"rig": ["link", "map", "trim", "arena", "pack"], "radio": ["channel"],
                  "courier": ["channel"], "pennant": ["badge"]}
EXTRA_SOCKETS = {"arena": ["deck", "cell", "vest", "mind"], "deck": ["charm"],
                 "charm": [], "cell": [], "vest": [], "mind": [],
                 "pack": ["roll", "supply", "cover"], "roll": [], "supply": [], "cover": []}
EXTRA_PARTS = {f"{slot}-{i:02}": slot for slot in EXTRA_SOCKETS for i in range(1, 11)}


def read(path):
    def unique(pairs):
        if len(dict(pairs)) != len(pairs):
            raise ValueError(f"Duplicate property in {path.name}")
        return dict(pairs)

    def invalid(number):
        raise ValueError(f"Expected an integer in {path.name}: {number}")

    return json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique,
                      parse_float=invalid, parse_constant=invalid)


def schemas():
    documents = {p.name: read(p) for p in CONTRACTS.glob("survey.*.schema.json")}
    registry = Registry().with_resources((name, Resource.from_contents(doc)) for name, doc in documents.items())
    validators = {}
    for name, doc in documents.items():
        Draft202012Validator.check_schema(doc)
        validators[name.split(".")[1]] = Draft202012Validator(doc, registry=registry)
    return validators


def examples(validators):
    # Source checkout and packaged SDK keep the original MOD contracts in different places.
    common = CONTRACTS if (CONTRACTS / "mod.manifest.schema.json").is_file() else SDK.parent / "handoff/contracts"
    manifest = Draft202012Validator(read(common / "mod.manifest.schema.json"))
    profile = Draft202012Validator(read(common / "mod.profile.schema.json"))
    entries, unit_files = {}, {}
    builtins = SDK.parent / "content" if (SDK.parent / "content/mods").is_dir() else SDK
    fixed_packs = [builtins / f"mods/pf.{name}" for name in FIXED_SCENARIOS]
    for folder in [DEMO, builtins / "mods/pf.survey", *fixed_packs]:
        pack = read(folder / "manifest.json")
        manifest.validate(pack)
        for entry in pack["content"]:
            data = read(folder / entry["file"])
            validators[entry["kind"]].validate(data)
            if folder == DEMO:
                entries[entry["id"]] = (entry, data)
            elif entry["kind"] == "unit":
                unit_files[entry["id"]] = data
            elif entry["kind"] == "scenario" and pack["id"] == f"pf.{entry['id']}":
                entries[entry["id"]] = (entry, data)
        print(f"{pack['id']}: {len(pack['content'])} definitions OK")
    for name in PROFILES:
        profile.validate(read(SDK / "profiles" / f"{name}.json"))
    for name in FIXED_SCENARIOS:
        selected = read(builtins / f"profiles/{name}.json")
        profile.validate(selected)
        grid = entries[name][1]
        if selected["scenario"] != f"pf.{name}:{name}" or grid["scenarioId"] != name:
            raise ValueError(f"Fixed scenario and profile disagree for {name}")
        catalog = grid["unitCatalog"]
        if len(catalog) != 9 or {unit["id"]: unit for unit in catalog} != unit_files:
            raise ValueError(f"{name} catalog differs from the nine supplied unit definitions")
    return entries


def mutations(entries, validators, filename):
    for case in read(SDK / "tests" / filename):
        entry, original = entries[case["entry"]]
        data = deepcopy(original)
        parent = data
        for key in case["path"][:-1]:
            parent = parent[key]
        parent[case["path"][-1]] = case["value"]
        # Semantic cases are intentionally well-formed. The product validator must reject them.
        if validators[entry["kind"]].is_valid(data) != case.get("semantic", False):
            raise ValueError(f"Unexpected schema result for {case}")
        yield entry["file"], data, case["code"]


def node(part, *children):
    return {"part": part, "children": list(children)}


def socket_orders(*choices):
    for slots in product(*choices):
        yield from permutations(child for child in slots if child is not None)


def arena_examples(rig, legacy):
    # Check order and optional sockets separately from the ten variants of each part.
    decks = [None, node("deck-02"), node("deck-02", node("charm-03"))]
    count = 0
    for order in socket_orders(decks, [None, node("cell-04")], [None, node("vest-05")], [None, node("mind-06")]):
        rig.validate(node("rig", node("arena-01", *order)))
        count += 1
    for order in socket_orders([None, node("roll-02")], [None, node("supply-03")], [None, node("cover-04")]):
        rig.validate(node("rig", node("pack-01", *order)))
        count += 1
    arena, pack = node("arena-10"), node("pack-10")
    for extra in ([arena], [pack], [arena, pack]):
        for order in permutations([*legacy["children"], *extra]):
            rig.validate(node("rig", *order))
            count += 1
    for i in range(1, 11):
        suffix = f"-{i:02}"
        deck = node("deck" + suffix, node("charm" + suffix))
        leaves = [node(slot + suffix) for slot in ("cell", "vest", "mind")]
        supplies = [node(slot + suffix) for slot in ("roll", "supply", "cover")]
        rig.validate(node("rig", *legacy["children"], node("arena" + suffix, deck, *leaves),
                          node("pack" + suffix, *supplies)))
    print(f"Schema: {len(EXTRA_PARTS)} new parts (arena + pack), {count} socket layouts OK")


def equipment_examples(entries, validators):
    unit = entries["skiff"][1]
    limits = {
        "truck": ("ground", 10), "infantry": ("ground", 60), "tank": ("ground", 30),
        "carrier": ("ground", 30), "boat": ("surface", 10), "ship": ("surface", 30),
        "sub": ("underwater", 10), "vtol": ("air", 10), "jet": ("air", 10)
    }
    for shape, (layer, maximum) in limits.items():
        for candidate_layer in ("ground", "surface", "underwater", "air"):
            for ticks in (0, 1, maximum, maximum + 1):
                candidate = dict(unit, shapeId=shape, layer=candidate_layer, stepTicks=ticks)
                if validators["unit"].is_valid(candidate) != (candidate_layer == layer and 1 <= ticks <= maximum):
                    raise ValueError(f"Unexpected unit limits: {candidate}")

    # Empty sockets, optional children and every ordering of occupied sockets.
    channels = [(), (node("all"),), (node("regular"),), (node("bonus"),)]
    links = [None] + [node(part, *ch) for part in ("radio", "courier") for ch in channels]
    trims = [None, node("stripe"), node("pennant"), node("pennant", node("sun")), node("pennant", node("wave"))]
    rig = validators["scenario"].evolve(schema={"$ref": "#/$defs/rig"})
    count = 0
    for order in socket_orders(links, [None, node("chart")], trims):
        rig.validate(node("rig", *order))
        count += 1

    grid = deepcopy(entries["harbor-grid"][1])
    for budget in (None, 0, 1000000):
        grid["teams"][0]["budget"] = budget
        grid["roster"][0]["equipment"] = None
        validators["scenario"].validate(grid)
    grid["teams"][0]["budget"] = 65
    grid["teams"][1]["budget"] = 45
    grid["roster"][0]["equipment"] = read(SDK / "tests/equipment.valid.json")
    grid["roster"][1]["equipment"] = node("rig")
    validators["scenario"].validate(grid)
    print(f"Schema: {len(limits)} shapes and {count} ordered equipment trees OK")
    arena_examples(rig, grid["roster"][0]["equipment"])
    return grid


def check_cli(cli, batches, grid, entries, scratch):
    root = scratch / "mods"
    base = SDK / "mods/pf.base"
    if not base.exists():
        base = SDK.parent / "handoff/mods/pf.base"
    shutil.copytree(base, root / "pf.base")
    shutil.copytree(DEMO, root / DEMO.name)
    env = dict(os.environ, XDG_DATA_HOME=str(scratch / "data"), LOCALAPPDATA=str(scratch / "data"))

    def execute(*args, code=None):
        run = subprocess.run([cli, "field", *args], capture_output=True, cwd=scratch, env=env, timeout=60)
        if code is None and run.returncode == 0:
            return json.loads(run.stdout)
        if code and run.returncode == 2 and json.loads(run.stderr)["code"] == code:
            return None
        raise ValueError(f"Expected {code or 'success'} for {args[0]}, exit {run.returncode}: {run.stderr!r}")

    def selection(name):
        return "--root", root, "--profile", SDK / "profiles" / f"{name}.json"

    for name in PROFILES:
        execute("mods", "validate", *selection(name))
        result = execute("run", *selection(name), "--out", scratch / name)
        replay = execute("replay", scratch / name, "--verify")
        if not replay["verified"] or result["result"] != replay["result"] or result["teams"] != replay["teams"]:
            raise ValueError(f"Replay mismatch: {name}")
        print(name, result["result"], result["teams"])

    for batch in batches:
        for file, data, code in batch:
            target = root / DEMO.name / file
            original = target.read_bytes()
            target.write_text(json.dumps(data), encoding="utf-8")
            name = "harbor-grid" if file == "scenarios/harbor-grid.json" else "harbor-recipe"
            execute("mods", "validate", *selection(name), code=code)
            target.write_bytes(original)
        print(f"CLI: {len(batch)} expected rejections OK")

    target = root / DEMO.name / "scenarios/harbor-grid.json"
    target.write_text(json.dumps(grid), encoding="utf-8")
    result = execute("run", *selection("harbor-grid"), "--out", scratch / "gear")
    replay = execute("replay", scratch / "gear", "--verify")
    if (result["result"] != {"tick": 7, "reason": "score", "winner": "A"}
            or not replay["verified"] or result["result"] != replay["result"] or result["teams"] != replay["teams"]):
        raise ValueError("Unexpected result with nested equipment or empty rig")
    grid["teams"][0]["budget"] -= 1
    target.write_text(json.dumps(grid), encoding="utf-8")
    execute("mods", "validate", *selection("harbor-grid"), code="BUDGET")

    for name in FIXED_SCENARIOS:
        snapshot = scratch / f"{name}.json"
        execute("generate", "--preset", name, "--out", snapshot)
        if read(snapshot) != entries[name][1]:
            raise ValueError(f"Built-in {name} differs from the fixed grid")
    check_swaps(execute, grid, target, scratch)
    print("CLI: nested equipment, exact budgets, replay, fixed scenarios, catalog and swaps OK")


def check_swaps(execute, grid, target, scratch):
    catalog = execute("costs", "--preset", "arena")["catalog"]
    expected_parts = LEGACY_PARTS | EXTRA_PARTS
    if len(catalog) != len(expected_parts) or {part["id"]: part["slot"] for part in catalog} != expected_parts:
        raise ValueError("Unexpected equipment in CLI catalog")
    for part in catalog:
        sockets = EXTRA_SOCKETS.get(part["slot"], LEGACY_SOCKETS.get(part["id"], []))
        if sorted(part["sockets"]) != sorted(sockets):
            raise ValueError(f"Unexpected sockets for {part['id']}")

    # Replacing a parent must preserve and charge for children as well as sibling branches.
    prices = {part["id"]: part["price"] for part in catalog}

    def price(tree):
        return prices[tree["part"]] + sum(price(child) for child in tree["children"])

    def loadout(arena, pack):
        deck = node("deck-02", node("charm-03"))
        supplies = node(pack, node("roll-02"), node("supply-03"), node("cover-04"))
        return node("rig", node(arena, deck), supplies)

    grid["teams"][0]["budget"] = 1000000
    grid["roster"][0]["equipment"] = loadout("arena-01", "pack-01")
    target.write_text(json.dumps(grid), encoding="utf-8")
    for socket, expected in (("arena", loadout("arena-10", "pack-01")), ("pack", loadout("arena-10", "pack-10"))):
        output = scratch / f"{socket}-swap.json"
        swapped = execute("equip", "--scenario", target, "--unit", grid["roster"][0]["id"],
                          "--socket", socket, "--part", f"{socket}-10", "--out", output)
        unit = swapped["units"][0]
        if read(output)["roster"][0]["equipment"] != expected or unit["parts"] != price(expected):
            raise ValueError(f"{socket} swap lost a nested part or charged the wrong price")
        target = output

    # This harbor team has one unit. Derive the limit from the CLI catalog, independent of balance updates.
    total = unit["body"] + price(expected)
    budget = ("budget", "--scenario", target, "--team", unit["team"])
    execute(*budget, "--limit", str(total), "--out", scratch / "exact.json")
    execute(*budget, "--limit", str(total - 1), "--out", scratch / "short.json", code="BUDGET")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, help="Path to a built Parallax.Cli executable")
    args = parser.parse_args()
    validators = schemas()
    entries = examples(validators)
    grid = equipment_examples(entries, validators)
    batches = [list(mutations(entries, validators, name))
               for name in ("invalid.json", "equipment.invalid.json", "arena.invalid.json")]
    for batch in batches:
        print(f"Schema expectations OK for {len(batch)} mutations")
    if args.cli:
        # Keep transient recordings out of the tree scanned by both desktop packagers.
        with TemporaryDirectory(prefix="parallax-survey-") as temp:
            check_cli(args.cli.resolve(), batches, grid, entries, Path(temp))
    else:
        print("CLI and semantic checks skipped. Supply --cli to include them.")


if __name__ == "__main__":
    main()
