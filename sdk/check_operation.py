"""Validate P7 through P9 portable scenarios and published examples, optionally against the CLI."""

import argparse
from collections import Counter, defaultdict
from copy import deepcopy
import json
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory

from jsonschema import Draft202012Validator

SDK = Path(__file__).resolve().parent


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def read(text):
    def unique(pairs):
        obj = dict(pairs)
        require(len(pairs) == len(obj), "Duplicate key")
        return obj

    return json.loads(text, object_pairs_hook=unique)


def negative_cases(example):
    duplicate = deepcopy(example)
    duplicate["roster"].append(dict(duplicate["roster"][1], id="B2"))
    duplicate["budget"] = 10000
    yield "duplicate position", False, duplicate
    if example["ruleset"] == "operation-v3":
        for label, team, key, value in (
            ("attacker inland", 0, "x", 241),
            ("defender inland", 1, "x", 3855),
            ("ground in airbase", 0, "z", 900),
            ("aircraft in depot", 1, "kind", "Jet")
        ):
            data = deepcopy(example)
            data["roster"][team][key] = value
            yield label, True, data

    # The second field is false when only the product can check the error.
    for label, structural, location, value in (
        ("unknown field", True, ["unused"], 42),
        ("provider in shared file", True, ["provider"], "openai"),
        ("credential in shared file", True, ["apiKey"], "invalid placeholder"),
        ("invalid ruleset", True, ["ruleset"], "survey-v1"),
        ("invalid seed", True, ["seed"], -1),
        ("one side", True, ["roster", 1, "team"], 0),
        ("numeric kind", True, ["roster", 0, "kind"], 0),
        ("compound kind", True, ["roster", 0, "kind"], "Infantry, Infantry"),
        ("incorrect case", True, ["roster", 0, "kind"], "infantry"),
        ("sea on land", True, ["roster", 0, "kind"], "Boat"),
        ("land in sea", True, ["roster", 0, "z"], 2561),
        ("outside map", True, ["roster", 0, "x"], 4096),
        ("bad part", True, ["roster", 0, "gear", 0, "part"], "radio-6"),
        ("duplicate count", True, ["roster", 0, "gear", 0, "count"], 2),
        ("zero stack", True, ["roster", 0, "gear", 2, "count"], 0),
        ("budget exceeded by one", False, ["budget"], example["budget"] - 1),
        ("duplicate owner", False, ["roster", 1, "id"], "A1"),
        ("duplicate nested ID", False, ["roster", 0, "gear", 2, "id"], "chip"),
        ("incompatible child", False, ["roster", 0, "gear", 0, "children", 0, "part"], "memory-2"),
        ("capacity exceeded", False, ["roster", 0, "gear", 2, "count"], 99),
    ):
        data = deepcopy(example)
        if label == "capacity exceeded":
            data["budget"] = 10000
        obj = data
        for key in location[:-1]:
            obj = obj[key]
        obj[location[-1]] = value
        yield label, structural, data


def verify_catalog(validator, catalog):
    bodies = {body["kind"]: body for body in catalog["bodies"]}
    parts = {part["id"]: part for part in catalog["parts"]}
    require(len(bodies) == len(catalog["bodies"]) >= 21, "Incomplete or duplicate body kinds")
    require(len(parts) == len(catalog["parts"]) >= 250, "Incomplete or duplicate parts")
    families = defaultdict(list)

    def check_ref(name, data):
        validator.evolve(schema={"$ref": "#/$defs/" + name}).validate(data)

    for part in parts.values():
        families[part["family"]].append(part)
        check_ref("part", part["id"])
    require(len(families) >= 50, "Missing part families")
    for key, variants in families.items():
        require(len({p["price"] for p in variants}) >= 5, "Insufficient prices " + key)
        require(len({(p["weight"], p["power"], p["capacity"]) for p in variants}) >= 5,
                "Insufficient performance differences " + key)
    for kind, body in bodies.items():
        z = 2700 if body["domain"] in ("Sea", "Sub") else 2048
        check_ref("entry", dict(id="A1", team=0, kind=kind, x=1200, z=z, gear=body["gear"]))
    return bodies, parts, len(families)


def verify_standard(standard, costs, bodies, parts):
    def cost(mount):
        return (parts[mount["part"]]["price"] * mount["count"]
                + sum(cost(child) for child in mount["children"]))

    def families(mounts):
        for item in mounts:
            yield parts[item["part"]]["family"]
            yield from families(item["children"])

    require(standard["budget"] == 250000 and len(standard["roster"]) == 1872, "Unexpected standard scale")
    require(standard["ruleset"] == costs["ruleset"], "Inconsistent ruleset")
    for team in range(2):
        units = [unit for unit in standard["roster"] if unit["team"] == team]
        totals = Counter("Foot" if u["kind"] == "Infantry" else bodies[u["kind"]]["domain"] for u in units)
        require(totals == {"Foot": 800, "Ground": 80, "Air": 40, "Sea": 16}, "Unexpected team composition")
        expected = sum(bodies[u["kind"]]["price"] + sum(map(cost, u["gear"])) for u in units)
        reported = costs["teams"][team]
        require(expected == reported["cost"] <= 200000, "Incorrect standard cost")
        require(reported["remaining"] == standard["budget"] - expected, "Incorrect remaining budget")
        require(reported["people"] == sum(bodies[u["kind"]]["crew"] for u in units), "Incorrect count")
        if standard["ruleset"] in ("operation-v2", "operation-v3"):
            equipped = {family for u in units for family in families(u["gear"])}
            require({"mine", "grenade", "aam"} <= equipped, "Missing P8 equipment")
        else:
            require(expected == 135412, "Changed P7 roster price")
        if standard["ruleset"] == "operation-v3":
            require(standard["seconds"] == 1500, "Unexpected v3 sortie window")
            require(bodies["Jet"]["speed"] >= 150, "Catalog reports legacy jet speed")
            upkeep = reported["upkeep"]
            require(upkeep["scouts"] == 36 and 0 < upkeep["baseRate"] * 10 < upkeep["deployedRate"],
                    "Incorrect scouts or standby upkeep")


def compare(cli, folder, validator, sample, invalid):
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("OPENAI_")}

    def run(*args, code=0):
        proc = subprocess.run([cli, "operation", *args], env=env, capture_output=True, encoding="utf-8", timeout=90)
        require(proc.returncode == code, f"{args}: exit {proc.returncode} (expected {code}) {proc.stderr}")
        return read(proc.stdout if code == 0 else proc.stderr)

    ruleset = sample["ruleset"]
    selection = () if ruleset == "operation-v3" else ("--ruleset", ruleset)
    catalog = run("catalog", *selection)
    require(catalog["ruleset"] == ruleset, "Wrong catalog ruleset")
    bodies, parts, family_count = verify_catalog(validator, catalog)
    path = folder / "standard.json"
    run("generate", *selection, "--out", path)
    standard = read(path.read_text(encoding="utf-8"))
    validator.validate(standard)
    require(standard["ruleset"] == ruleset, "Wrong generated ruleset")
    verify_standard(standard, run("validate", path), bodies, parts)
    path = folder / "sample.json"
    if ruleset == "operation-v1":
        implicit = {k: v for k, v in sample.items() if k != "ruleset"}
        validator.validate(implicit)
        path.write_text(json.dumps(implicit), encoding="utf-8")
        require(run("validate", path)["ruleset"] == ruleset, "Missing ruleset must retain P7 behavior")
    for discount in (0, 1):
        edited = deepcopy(sample)
        if discount:
            edited["roster"][0]["gear"][0]["children"][0]["part"] = "relay-1"
        path.write_text(json.dumps(edited), encoding="utf-8")
        require([t["cost"] for t in run("cost", path)["teams"]] == [sample["budget"] - discount, 29],
                "Example cost mismatch")
    for label, _, data in invalid:
        path.write_text(json.dumps(data), encoding="utf-8")
        require(run("validate", path, code=2)["code"] == "OPERATION", label)
    print(f"{ruleset} CLI OK: {len(bodies)} bodies, {family_count} families, {len(parts)} parts, "
          f"{len(standard['roster'])} units, 2 example budgets, {len(invalid)} rejected inputs")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, help="Path to the built Parallax.Cli executable")
    args = parser.parse_args()
    schema = read((SDK / "contracts/operation.scenario.schema.json").read_text(encoding="utf-8"))
    Draft202012Validator.check_schema(schema)
    validator = Draft202012Validator(schema)
    for number, ruleset in (("08", "operation-v1"), ("09", "operation-v2"), ("10", "operation-v3")):
        doc = (SDK / f"{number}_OPERATION_JA.md").read_text(encoding="utf-8")
        sample = read(doc.split("```json\n", 1)[1].split("```", 1)[0])
        require(sample["ruleset"] == ruleset, "Wrong example ruleset")
        validator.validate(sample)
        invalid = list(negative_cases(sample))
        for label, structural, data in invalid:
            require(validator.is_valid(data) != structural, f"Unexpected schema result: {label}")
        print(f"{ruleset} schema OK: SDK sample and {len(invalid)} boundary cases")
        if args.cli:
            with TemporaryDirectory(prefix="parallax-operation-") as path:
                compare(args.cli.resolve(), Path(path), validator, sample, invalid)


if __name__ == "__main__":
    main()
