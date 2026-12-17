"""Exercise all recommended pairs on A1 and prove that other assignments stay independent."""

import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha256
from itertools import product
import json
import os
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
CLI = ROOT / "src/Parallax.Cli/bin/Release/net10.0" / ("Parallax.Cli.exe" if os.name == "nt" else "Parallax.Cli")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def read(path):
    return json.loads(path.read_bytes())


def public_ticks(recording, end):
    """One digest per tick. Keep all non-arena activity, without the early stop marker."""
    batch = [sha256() for _ in range(end + 1)]
    with (recording / "events.ndjson").open("rb") as stream:
        for raw in stream:
            row = json.loads(raw)
            if not (row["reason"].startswith("arena-") or row["reason"] in ("time", "score")):
                batch[row["tick"]].update(raw)
    return [item.digest() for item in batch]


def check(cli, out, jobs):
    with tempfile.TemporaryDirectory(dir=out) as temp:
        work = Path(temp).resolve()
        home = work / "home"
        home.mkdir()
        env = dict(os.environ, HOME=str(home), XDG_DATA_HOME=str(home), LOCALAPPDATA=str(home))

        def run(*args):
            command = [str(cli), "field", *map(str, args)]
            result = subprocess.run(command, stdin=subprocess.DEVNULL, capture_output=True, check=True,
                                    cwd=work, env=env, timeout=180)
            return json.loads(result.stdout)

        catalog = run("kits")
        require(len(catalog["parts"]) == 100 and len(catalog["kits"]) == len(catalog["cargo"]) == 10,
                "Unexpected catalogue")
        run("generate", "--preset", "arena", "--out", "base.json")
        original = read(work / "base.json")
        a1 = next(u for u in original["roster"] if u["id"] == "A1")
        ordinary = [p for p in a1["equipment"]["children"] if not p["part"].startswith(("arena-", "pack-"))]

        def play(pair):
            kit, cargo = pair
            k, c = kit["number"], cargo["number"]
            with tempfile.TemporaryDirectory(dir=work) as folder:
                scenario = Path(folder) / "test.json"
                recording = Path(folder) / "match"
                bill = run("fit", "--scenario", "base.json", "--unit", "A1", "--kit", k, "--pack", c,
                           "--out", scenario)
                grid = read(scenario)
                unit = next(u for u in grid["roster"] if u["id"] == "A1")
                require(unit["equipment"]["children"] == [*ordinary, kit["equipment"], cargo["equipment"]],
                        f"Wrong branches for {k}/{c}")
                unit["equipment"] = a1["equipment"]
                require(grid == original, f"Unexpected change outside A1 equipment for {k}/{c}")
                cost = kit["price"] + cargo["price"] + 40
                require(next(u["total"] for u in bill["units"] if u["id"] == "A1") == cost and
                        {t["id"]: t["spent"] for t in bill["teams"]} == {"A": 1283 + cost, "B": 1365},
                        f"Incorrect cost for {k}/{c}")
                game = run("run", "--scenario", scenario, "--out", recording)
                require(game["phaseCalls"] == game["placementCalls"] == 0, "External model call")
                require(read(recording / "initial.json")["scenario"] == read(scenario), "Wrong initial state")
                # This command checks every saved file and reruns the match before returning the final view.
                final = run("arena", recording)
                end = game["result"]["tick"]
                require(final["verified"] and final["tick"] == end and len(final["units"]) == 18, "Replay failed")
                player = next(u for u in final["units"] if u["id"] == "A1")
                expected = dict(kit["profile"])
                for field, bonus in [("maxHp", "hp"), ("maxEnergy", "energy"), ("guard", "guard"),
                                     ("healing", "healing")]:
                    expected[field] += cargo["profile"][bonus]
                require(player["profile"] == expected, f"Wrong component bonuses for {k}/{c}")
                scores = {t["id"]: t["score"] for t in game["teams"]}
                for team in final["teams"]:
                    gained = sum(u["state"]["knockouts"] * 3 for u in final["units"] if u["team"] == team["id"])
                    require(team["arena"] == gained and scores[team["id"]] == gained + team["survey"] == team["score"],
                            "Inconsistent score breakdown")
                winner = max(scores, key=scores.get) if scores["A"] != scores["B"] else None
                require(game["result"]["winner"] == winner, "Inconsistent result")
                return (dict(kit=k, pack=c, cost=cost, tick=end, winner=winner, scores=scores,
                             ko=player["state"]["knockouts"], falls=player["state"]["falls"],
                             eventsSha256=sha256((recording / "events.ndjson").read_bytes()).hexdigest()),
                        public_ticks(recording, end))

        rows, reference = [], []
        with ThreadPoolExecutor(max_workers=jobs) as pool:
            for row, ticks in pool.map(play, product(catalog["kits"], catalog["cargo"])):
                n = min(len(ticks), len(reference))
                require(reference[:n] == ticks[:n], f"Assignment history differs for {row['kit']}/{row['pack']}")
                if len(ticks) > len(reference):
                    reference = ticks
                rows.append(row)
                if len(rows) % 10 == 0:
                    print(f"{len(rows)} verified combinations", flush=True)
        require(read(work / "base.json") == original and len({(r["kit"], r["pack"]) for r in rows}) == 100,
                "Modified base or missing combinations")
        return dict(passed=True, cases=rows, states=sum(r["tick"] + 1 for r in rows),
                    counts=Counter(r["winner"] or "draw" for r in rows),
                    commonEventsVerified=True, longest=len(reference) - 1,
                    kits=[p["name"] for p in catalog["kits"]], packs=[p["name"] for p in catalog["cargo"]])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, default=CLI)
    parser.add_argument("--out", required=True, type=Path, help="New evidence directory")
    parser.add_argument("--jobs", type=int, default=2, choices=(1, 2, 3, 4))
    args = parser.parse_args()
    target = args.out.resolve()
    if not args.cli.is_file() or any((p / "match.json").is_file() for p in target.parents):
        parser.error("Build the CLI and use a new directory outside recordings")
    target.mkdir(parents=True, exist_ok=False)
    report = check(args.cli.resolve(), target, args.jobs)
    with (target / "report.json").open("x", encoding="utf-8") as f:
        json.dump(report, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(report["counts"], report["states"], "states")


if __name__ == "__main__":
    main()
