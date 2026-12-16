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
    for folder in [DEMO, builtins / "mods/pf.survey", builtins / "mods/pf.exercise"]:
        pack = read(folder / "manifest.json")
        manifest.validate(pack)
        for entry in pack["content"]:
            data = read(folder / entry["file"])
            validators[entry["kind"]].validate(data)
            if folder == DEMO:
                entries[entry["id"]] = (entry, data)
            elif entry["kind"] == "unit":
                unit_files[entry["id"]] = data
            elif pack["id"] == "pf.exercise" and entry["id"] == "exercise":
                entries[entry["id"]] = (entry, data)
        print(f"{pack['id']}: {len(pack['content'])} definitions OK")
    for name in PROFILES:
        profile.validate(read(SDK / "profiles" / f"{name}.json"))
    profile.validate(read(builtins / "profiles/exercise.json"))
    catalog = entries["exercise"][1]["unitCatalog"]
    if len(catalog) != 9 or {unit["id"]: unit for unit in catalog} != unit_files:
        raise ValueError("Exercise catalog differs from the nine supplied unit definitions")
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
    def node(part, *children):
        return {"part": part, "children": list(children)}

    channels = [(), (node("all"),), (node("regular"),), (node("bonus"),)]
    links = [None] + [node(part, *ch) for part in ("radio", "courier") for ch in channels]
    trims = [None, node("stripe"), node("pennant"), node("pennant", node("sun")), node("pennant", node("wave"))]
    rig = validators["scenario"].evolve(schema={"$ref": "#/$defs/rig"})
    count = 0
    for slots in product(links, [None, node("chart")], trims):
        for order in permutations(child for child in slots if child is not None):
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
    return grid


def check_cli(cli, cases, gear_cases, grid, exercise, scratch):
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

    for batch in (cases, gear_cases):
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

    snapshot = scratch / "exercise.json"
    execute("generate", "--preset", "exercise", "--out", snapshot)
    if read(snapshot) != exercise:
        raise ValueError("Built-in exercise differs from the fixed grid")
    print("CLI: nested equipment, exact budget, replay and fixed exercise OK")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, help="Path to a built Parallax.Cli executable")
    args = parser.parse_args()
    validators = schemas()
    entries = examples(validators)
    grid = equipment_examples(entries, validators)
    cases = list(mutations(entries, validators, "invalid.json"))
    gear_cases = list(mutations(entries, validators, "equipment.invalid.json"))
    for batch in (cases, gear_cases):
        print(f"Schema expectations OK for {len(batch)} mutations")
    if args.cli:
        with TemporaryDirectory(dir=SDK) as temp:
            check_cli(args.cli.resolve(), cases, gear_cases, grid, entries["exercise"][1], Path(temp))
    else:
        print("CLI and semantic checks skipped. Supply --cli to include them.")


if __name__ == "__main__":
    main()
