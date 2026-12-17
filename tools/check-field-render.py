"""Replay every GUI test recording, including a state-by-state cross-check of the 512-unit run."""

import argparse
import hashlib
from itertools import zip_longest
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory


def require(ok, message):
    if not ok:
        raise ValueError(message)


def compare(original, replay):
    state = hashlib.sha256()
    count = 0
    with original.open("rb") as a, replay.open("rb") as b:
        for row, check in zip_longest(a, b):
            require(row == check, f"Different GUI/CLI state at T{count}")
            state.update(row)
            count += 1
    require(count == 122, "Incomplete 512-unit comparison")
    return {"states": count, "traceSha256": state.hexdigest()}


def verify(folder, cli):
    def run(*args):
        return json.loads(subprocess.check_output([*cli, "field", *args]))

    results = []
    large = []
    for match in sorted((folder / "user/fields").glob("*/match.json")):
        scenario = json.loads(match.with_name("initial.json").read_bytes())["scenario"]
        if len(scenario["roster"]) == 512:
            large.append(match.parent)
        else:
            results.append(run("replay", match.parent, "--verify"))
    require(len(large) == 1, "Missing or duplicate 512-unit run")
    with TemporaryDirectory() as scratch:
        dest = Path(scratch)
        trace, replay = dest / "cli.ndjson", dest / "ui.ndjson"
        generated = run("run", "--preset", "integrated", "--width", "128", "--depth", "128",
                        "--seed", "42", "--match-seed", "42", "--count", "256",
                        "--trace", trace, "--out", dest / "standalone")
        restored = run("replay", large[0], "--verify", "--trace", replay)
        for key in ("result", "teams"):
            require(generated[key] == restored[key], f"Different {key} in the 512-unit run")
        comparison = compare(trace, replay)
        results.append(restored)
    require(all(r["verified"] for r in results), "A replay did not verify")
    report = json.loads((folder / "fields.json").read_bytes())
    require(report["passed"] and report["build"] == generated["build"], "Missing or incompatible test report")
    for name, tick in (("truck", 56), ("detailed", 56), ("light", 56), ("bank", 42), ("wake", 12),
                       ("large-low", 11), ("large-overview", 0)):
        require(json.loads((folder / (name + ".json")).read_bytes())["tick"] == tick, name + " has stale data")
    return dict(passed=True, build=report["build"], checks=len(report["checks"]), matches=len(results),
                states=sum(r["states"] for r in results), large=comparison, replays=results)


def main():
    default = Path(__file__).resolve().parents[1] / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("folder", type=Path)
    p.add_argument("--out", required=True, type=Path)
    p.add_argument("--cli", type=Path)
    args = p.parse_args()
    result = verify(args.folder.resolve(), [str(args.cli.resolve())] if args.cli else ["dotnet", str(default)])
    with args.out.open("x", encoding="utf8") as output:
        json.dump(result, output, indent=2)
        output.write("\n")
    print(f'{result["checks"]} checks, {result["matches"]} replays, {result["states"]} states. '
          f'512-unit GUI and CLI traces identical for all {result["large"]["states"]} states.')


if __name__ == "__main__":
    main()
