"""Check the supplied survey-v1 examples offline. Optionally compare with a built CLI."""

import argparse
from copy import deepcopy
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
    entries = {}
    for folder in [DEMO, SDK.parent / "content/mods/pf.survey", SDK / "mods/pf.survey"]:
        if folder != DEMO and not folder.is_dir():
            continue
        pack = read(folder / "manifest.json")
        manifest.validate(pack)
        for entry in pack["content"]:
            data = read(folder / entry["file"])
            validators[entry["kind"]].validate(data)
            if folder == DEMO:
                entries[entry["id"]] = (entry, data)
        print(f"{pack['id']}: {len(pack['content'])} definitions OK")
    for name in PROFILES:
        profile.validate(read(SDK / "profiles" / f"{name}.json"))
    return entries


def mutations(entries, validators):
    for case in read(SDK / "tests/invalid.json"):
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


def check_cli(cli, cases, scratch):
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

    for file, data, code in cases:
        target = root / DEMO.name / file
        original = target.read_bytes()
        target.write_text(json.dumps(data), encoding="utf-8")
        name = "harbor-grid" if file == "scenarios/harbor-grid.json" else "harbor-recipe"
        execute("mods", "validate", *selection(name), code=code)
        target.write_bytes(original)
    print(f"CLI: {len(cases)} expected rejections OK")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, help="Path to a built Parallax.Cli executable")
    args = parser.parse_args()
    validators = schemas()
    cases = list(mutations(examples(validators), validators))
    print(f"Schema expectations OK for {len(cases)} mutations")
    if args.cli:
        with TemporaryDirectory(dir=SDK) as temp:
            check_cli(args.cli.resolve(), cases, Path(temp))
    else:
        print("CLI and semantic checks skipped. Supply --cli to include them.")


if __name__ == "__main__":
    main()
