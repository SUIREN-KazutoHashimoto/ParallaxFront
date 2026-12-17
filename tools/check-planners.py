#!/usr/bin/env python3
"""Exercise both planner CLIs and their recordings against an isolated Ollama fixture."""
import argparse
from hashlib import sha256
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
from threading import Thread
import zipfile


ROOT = Path(__file__).resolve().parents[1]
MODELS = {"A": "fixture-red:tiny", "B": "fixture-blue:tiny"}
MARKER = "provider-metadata-must-not-persist"


def require(condition, message):
    if not condition:
        raise AssertionError(message)


def private_check(data):
    require(not any(s.encode() in data for s in (*MODELS.values(), MARKER)),
            "A model name or a raw response was persisted")


def answer(request, side, tick, action):
    require(request["model"] == MODELS[side] and request["stream"] is False,
            "Wrong team model or streaming mode")
    require(request["format"]["additionalProperties"] is False, "Response schema is open")
    messages = request["messages"]
    require([m["role"] for m in messages] == ["system", "user"], "Unexpected chat context")
    view = json.loads(messages[1]["content"])
    if "facts" in view:
        team = "AB".index(side)
        if tick == 0:
            require(view == {"facts": [team, 800, 80, 40, 16], "choiceCounts": [3] * 4},
                    "Unexpected operation placement projection")
        else:
            facts = view["facts"]
            require(set(view) == {"facts", "choiceCounts"} and view["choiceCounts"] == [3]
                    and len(facts) == 7 and facts[:2] == [team, tick] and facts[2] in (0, 1, 2)
                    and 0 <= sum(facts[3:6]) <= 936 and facts[6] in (1, 2),
                    "Unexpected operation phase projection")
        return {"choices": action}

    require(view["teamId"] == side, "Wrong field team")
    if tick == 0:
        require(set(view) == {"teamId", "units"}
                and {u["unitId"] for u in view["units"]} == {f"{side}{i}" for i in range(1, 6)},
                "Unexpected field placement projection")
        assignments = []
        used = set()
        for unit in view["units"]:
            require(set(unit) == {"unitId", "allowedSlots"}
                    and all(s.startswith(f"slot-{side}-") for s in unit["allowedSlots"]),
                    "Unexpected field unit or slot data")
            slot = next(s for s in unit["allowedSlots"] if s not in used)
            used.add(slot)
            assignments.append({"unitId": unit["unitId"], "slotId": slot})
        return {"assignments": assignments}
    require(set(view) == {"teamId", "tick", "score", "policy", "publicTasks", "allowedChoices"}
            and view["tick"] == tick and action in view["allowedChoices"]
            and set(view["publicTasks"]) <= {"collect", "bonus"}, "Unexpected field phase projection")
    return {"choice": action}


class Chat(BaseHTTPRequestHandler):
    timeout = 5

    def log_message(self, *args):
        pass

    def do_GET(self):
        self.server.errors.append("Unexpected discovery call")
        self.send_error(405)

    def do_POST(self):
        server = self.server
        server.calls += 1
        try:
            require(self.path == "/api/chat" and self.headers["Host"] == f"127.0.0.1:{server.server_port}",
                    "Wrong endpoint")
            require(not any(k in self.headers for k in ("Authorization", "Proxy-Authorization", "Cookie")),
                    "Credentials were forwarded to Ollama")
            size = int(self.headers["Content-Length"])
            require(0 < size < 1024 * 1024, "Unexpected input size")
            require(server.expected, "Unscheduled request or retry")
            side, tick, action = server.expected.pop(0)
            reply = answer(json.loads(self.rfile.read(size)), side, tick, action)
            body = json.dumps({"message": {"role": "assistant", "content": json.dumps(reply)},
                               "done": True, "prompt_eval_count": 17, "eval_count": 4, "probe": MARKER}).encode()
        except Exception as error:
            server.errors.append(str(error) if isinstance(error, AssertionError) else type(error).__name__)
            self.send_error(400)
            return
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body[:12] if action == "disconnect" else body)


def check_usage(rows, expected):
    require(len(rows) == len(expected), "Wrong number of model decisions")
    for row, (side, tick, reason) in zip(rows, expected):
        sent = reason != "limit"
        tokens = (17, 4) if reason in ("ok", "invalid") else (0, 0)
        require(row["teamId"] == side and row["tick"] == tick and row["reason"] == reason
                and row["purpose"] == ("phase" if tick else "placement") and row["provider"] == "ollama"
                and row["sent"] is sent and row["modelId"] == sha256(MODELS[side].encode()).hexdigest()
                and (row["inputTokens"], row["outputTokens"]) == tokens,
                f"Wrong receipt for team {side}, tick {tick}, expected {reason}")


def exercise(cli, folder, server):
    env = {k: os.environ[k] for k in ("PATH", "DOTNET_ROOT", "SystemRoot", "WINDIR", "LANG") if k in os.environ}
    env.update({k: str(folder) for k in ("HOME", "XDG_DATA_HOME", "APPDATA", "LOCALAPPDATA", "DOTNET_CLI_HOME")})
    env.update(DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    server.calls, server.errors = 0, []
    local = ["--port", str(server.server_port), "--timeout", "5", "--model-a", MODELS["A"]]
    both = [*local, "--model-b", MODELS["B"], "--place-a", "ollama", "--phase-b", "ollama",
            "--phase-seconds", "1,2"]
    op = ["operation", "run", "--until", "25"]
    report = {"transport": "Ollama fixture on 127.0.0.1", "checks": []}

    def call(label, args, expected=(), error=None):
        server.expected = list(expected)
        before = server.calls
        result = subprocess.run([*cli, *args], cwd=folder, env=env, capture_output=True, timeout=90)
        private_check(result.stdout + result.stderr)
        require(not server.errors, f"{label} fixture errors {server.errors}")
        require(not server.expected and server.calls - before == len(expected), f"{label} request count")
        require(result.returncode == (2 if error else 0), f"{label} unexpected exit {result.returncode}")
        if error:
            require(not result.stdout and json.loads(result.stderr)["code"] == error, f"{label} rejection code")
        report["checks"].append({"case": label, "requests": server.calls - before})
        return None if error else json.loads(result.stdout)

    field = call("field", ["field", "run", "--preset", "integrated", "--count", "5", *both, "--out", "field"],
                 [("A", 0, None), ("B", 10, "bonus"), ("B", 20, "score")])
    check_usage(field["modelCalls"], [("A", 0, "ok"), ("B", 10, "ok"), ("B", 20, "ok")])
    require((field["placementCalls"], field["phaseCalls"], field["phases"]) == (1, 2, 2), "Field call totals")
    batches = [json.loads(s) for s in (folder / "field/inputs.ndjson").read_bytes().splitlines()]
    require([(b["applyTick"], c["applied"]) for b in batches for c in b["choices"] if c["teamId"] == "B"]
            == [(11, "bonus"), (21, "score")], "Field policy timing")
    replay = call("field replay", ["field", "replay", "field", "--verify"])
    require(replay["verified"] and all(replay[k] == field[k] for k in ("result", "teams", "phases", "modelCalls")),
            "Field replay diverged")

    requests = [("A", 0, [1, 2, 0, 1]), ("B", 0, [0, 1, 1, 2]), ("A", 10, [2]), ("B", 10, [1]),
                ("A", 20, [0]), ("B", 20, [2])]
    run = call("operation-v3", [*op, *both, "--place-b", "ollama", "--phase-a", "ollama",
                                "--out", "operation.pfop"], requests)
    check_usage(run["usage"], [(team, tick, "ok") for team, tick, _ in requests])
    result = run["result"]
    require(run["calls"] == 6 and result["ruleset"] == "operation-v3" and result["units"] == 1872,
            "Unexpected operation roster or request count")
    require([team["team"] for team in result["economy"]] == [0, 1]
            and all(0 < team["spent"] <= team["budget"] for team in result["economy"]),
            "Missing operation costs")
    require([p["choice"] for p in result["plans"]] == ["1,2,0,1", "0,1,1,2", "support", "normal", "keep", "support"],
            "Operation replies were not applied")
    require([(d["tick"], d["team"], d["support"]) for d in result["directives"]]
            == [(11, 0, True), (11, 1, False), (21, 1, True)], "Policy timing")
    replay = call("operation replay", ["operation", "replay", "operation.pfop", "--verify"])
    require(replay["verified"] and replay["result"] == result, "Operation replay diverged")
    early = call("operation seek", ["operation", "replay", "operation.pfop", "--tick", "9"])
    require(early["result"]["plans"] == result["plans"][:2], "Seek exposed a future decision")
    old = call("operation-v2", [*op, *both, "--ruleset", "operation-v2"],
               [requests[0], requests[3], requests[5]])
    require(old["result"]["ruleset"] == "operation-v2" and old["calls"] == 3,
            "Explicit v2 planning unavailable")

    phase = [*op, *local, "--phase-a", "ollama", "--phase-seconds", "1,2"]
    broken = call("disconnect and invalid reply", phase, [("A", 10, "disconnect"), ("A", 20, [999])])
    check_usage(broken["usage"], [("A", 10, "disconnected"), ("A", 20, "invalid")])
    require([p["choice"] for p in broken["result"]["plans"]] == ["keep", "keep"]
            and not broken["result"]["directives"], "Failed decisions altered the policy")
    capped = call("shared budget", [*phase, "--place-a", "ollama", "--max-calls", "1"], requests[:1])
    check_usage(capped["usage"], [("A", 0, "ok"), ("A", 10, "limit"), ("A", 20, "limit")])
    require(capped["calls"] == 1 and not capped["result"]["directives"], "Call cap exceeded")
    call("invalid second placement", [*op, *local, "--model-b", MODELS["B"], "--place-a", "ollama",
                                      "--place-b", "ollama", "--out", "rejected.pfop"],
         [requests[0], ("B", 0, [999])], error="BAD_SHAPE")
    require(not list(folder.glob("rejected*")), "A partial operation was written")
    call("v1 rejects planners", [*op, *local, "--place-a", "ollama", "--ruleset", "operation-v1"], error="RULESET")

    for path in (folder / "field").rglob("*"):
        if path.is_file():
            private_check(path.read_bytes())
    with zipfile.ZipFile(folder / "operation.pfop") as archive:
        for name in archive.namelist():
            private_check(archive.read(name))
    return dict(report, passed=True, requests=server.calls, operationDigest=result["digest"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, default=ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll")
    parser.add_argument("--out", type=Path, help="new directory for verified sample recordings and report.json")
    args = parser.parse_args()
    if not args.cli.is_file() or args.out and args.out.exists():
        parser.error("Provide a built CLI and a new output directory")
    cli = (["dotnet"] if args.cli.suffix.lower() == ".dll" else []) + [str(args.cli.resolve())]
    with tempfile.TemporaryDirectory() as temp, HTTPServer(("127.0.0.1", 0), Chat) as server:
        thread = Thread(target=server.serve_forever, args=(.02,))
        thread.start()
        try:
            report = exercise(cli, Path(temp), server)
        finally:
            server.shutdown()
            thread.join()
        data = json.dumps(report, indent=2) + "\n"
        if args.out:
            args.out.mkdir(parents=True)
            shutil.copytree(Path(temp) / "field", args.out / "field")
            shutil.copyfile(Path(temp) / "operation.pfop", args.out / "operation.pfop")
            (args.out / "report.json").write_text(data, encoding="utf-8")
        print(data, end="")


if __name__ == "__main__":
    main()
