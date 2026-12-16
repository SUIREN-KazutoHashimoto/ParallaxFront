"""Check phase scheduling, private team views, fallback and exact replay against a loopback-only HTTP mock."""

import argparse
from contextlib import contextmanager
from copy import deepcopy
from hashlib import sha256
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from threading import Event, Lock, Thread
import time


ROOT = Path(__file__).resolve().parents[1]
RELEASE = ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"
HOST, MODEL = "127.0.0.1", "fixture-only:phase-probe"
OPTIONS = {"keep", "score", "bonus"}


class Failure(Exception):
    """Only static diagnostics should be copied into the report."""


def require(ok, message):
    if not ok:
        raise Failure(message)


def encode(value):
    return json.dumps(value, separators=(",", ":")).encode("ascii")


def rows(path):
    return [json.loads(line) for line in path.read_bytes().splitlines()]


def team(state, side):
    return next(t for t in state["teams"] if t["id"] == side)


class Chat(ThreadingHTTPServer):
    daemon_threads = False

    def __init__(self, trace, actions):
        self.trace, self.actions = trace, actions
        self.lock, self.release = Lock(), Event()
        self.errors, self.seen = [], set()
        self.requests = self.placements = self.frozen = 0
        self.delayed = None
        super().__init__((HOST, 0), Handler)

    def handle_error(self, request, client_address):
        self.errors.append("Unexpected mock HTTP failure")


class Handler(BaseHTTPRequestHandler):
    timeout = 5

    def log_message(self, *args):
        pass

    def do_GET(self):
        self.server.errors.append("Unexpected discovery request")
        self.send_error(405)

    def respond(self, data):
        mock = self.server
        require(self.path == "/api/chat" and self.headers.get("Host") == f"{HOST}:{mock.server_port}",
                "Request left the loopback chat endpoint")
        require(not any(k in self.headers for k in ("Proxy-Authorization", "Authorization", "Cookie")),
                "Credentials were forwarded")
        envelope = json.loads(data)
        require(set(envelope) == {"model", "stream", "messages", "format", "options"}
                and envelope["model"] == MODEL and envelope["stream"] is False
                and envelope["options"] == {"temperature": 0}, "Unexpected model envelope")
        messages = envelope["messages"]
        require([m["role"] for m in messages] == ["system", "user"]
                and all(set(m) == {"role", "content"} for m in messages), "Unexpected messages")
        view = json.loads(messages[1]["content"])
        if "units" in view:
            mock.placements += 1
            require(view == {"teamId": "A", "units": [{"unitId": "PrivateAmber", "allowedSlots": ["PrivateSlot"]}]},
                    "Unexpected placement input")
            return "place", {"assignments": [{"unitId": "PrivateAmber", "slotId": "PrivateSlot"}]}

        require(set(view) == {"teamId", "tick", "score", "policy", "publicTasks", "allowedChoices"},
                "Phase request contains non-public state")
        require(not any(word in data for word in (b"Private", b"FutureSecret", b"ObserverOnly", b"requestId",
                                                 b"Ordinary", b"Extra", b"PublicAir", b"DelayedAir",
                                                 b"draftRevision", b"position", b"assignments")),
                "Observer data, future tasks or placement data leaked to the phase model")
        schema = envelope["format"]
        require(schema["additionalProperties"] is False and schema["required"] == ["choice"]
                and set(schema["properties"]) == {"choice"}
                and set(schema["properties"]["choice"]["enum"]) == OPTIONS, "Invalid phase response schema")
        tick, side = view["tick"], view["teamId"]
        key = (tick, side)
        with mock.lock:
            require(key in mock.actions and key not in mock.seen, "Unexpected or repeated phase query")
            mock.seen.add(key)
        snapshot = mock.trace.read_bytes()
        last = json.loads(snapshot.splitlines()[-1])["state"]
        own = team(last, side)
        require(last["tick"] == tick and own["score"] == view["score"] and own["policy"] == view["policy"],
                "Team input was not frozen after the scheduled tick")
        # Team B learns the second air task one tick later. No IDs or future notices are public.
        public = ["collect"] if key == (20, "B") else ["collect", "bonus"]
        require(view["publicTasks"] == public and sorted(view["allowedChoices"]) == sorted(OPTIONS),
                "Public task set or legal options do not match the snapshot")
        # Both sides see the same committed state, even after an earlier answer has arrived.
        action = mock.actions[key]
        if action == "hold":
            time.sleep(.22)
            require(snapshot == mock.trace.read_bytes(), "Simulation clock advanced during inference")
            mock.frozen += 1
            action = "bonus"
        if action in ("disconnected", "timeout"):
            mock.delayed = time.monotonic()
        if action == "invalid":
            return action, {"choice": "score", "extra": "fixture-response-only"}
        return action, {"choice": action if action in OPTIONS else "score"}

    def do_POST(self):
        mock = self.server
        with mock.lock:
            mock.requests += 1
        try:
            size = int(self.headers["Content-Length"])
            require(0 < size < 1024 * 1024, "Unexpected payload size")
            action, answer = self.respond(self.rfile.read(size))
            body = encode({"message": {"role": "assistant", "content": encode(answer).decode()},
                           "done": True, "metadata": "fixture-response-only"})
        except Exception as exc:
            mock.errors.append(str(exc) if isinstance(exc, Failure) else "Invalid HTTP request")
            self.send_error(400)
            return
        try:
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            if action == "disconnected":
                self.wfile.write(body[:12])
                return
            if action == "timeout":
                mock.release.wait(5)
            self.wfile.write(body)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            if action != "timeout":
                mock.errors.append("Unexpected connection loss")


@contextmanager
def server(trace, actions):
    with Chat(trace, actions) as chat:
        thread = Thread(target=chat.serve_forever, args=(.02,))
        thread.start()
        try:
            yield chat
        finally:
            chat.release.set()
            chat.shutdown()
            thread.join()


def scenario(blank, mode):
    s = deepcopy(blank)
    s.update(scenarioId="ObserverOnly", timeLimitSeconds=4, phaseTimesSeconds=[1, 2, 3, 4],
             scoreRule={"collectPoints": 1, "bonusPoints": 5, "limit": 99, "simultaneous": "share"})
    for side in s["teams"]:
        side["phase"] = "localLlm"
        side["name"] = "ObserverOnly" + side["id"]
    s["roster"] = [{"id": name, "team": side, "type": "rover", "position": {"x": x, "y": 1, "z": 2},
                    "fixed": False, "delayTicks": int(side == "B"), "readyTick": 0}
                   for name, side, x in (("PrivateAmber", "A", 3), ("PrivateBlue", "B", 7))]
    s["slots"] = [{"id": "PrivateSlot", "team": "A", "layer": "ground", "position": {"x": 3, "y": 1, "z": 2}}]
    s["tasks"] = [{"id": key, "kind": kind, "x": 5, "z": 2, "layer": layer, "opensAt": at}
                  for key, kind, layer, at in (("Ordinary", "collect", "ground", 0), ("Extra", "bonus", "ground", 0),
                                               ("PublicAir", "collect", "air", 10), ("DelayedAir", "bonus", "air", 20),
                                               ("FutureSecret", "bonus", "air", 39))]
    if mode == "disabled":
        s["phaseTimesSeconds"] = []
        s["teams"][0]["phase"] = "manual"
    elif mode == "time-end":
        s["phaseTimesSeconds"] = [4]
        s["teams"][0]["phase"] = "manual"
    elif mode == "keep":
        for side in s["teams"]:
            side["phase"] = "keep"
    elif mode == "score-end":
        s["scoreRule"]["limit"] = 1
        for unit, x in zip(s["roster"], (4, 6)):
            unit["position"]["x"] = x
            unit["readyTick"] = 10
    elif mode == "manual":
        s["teams"][1]["phase"] = "manual"
        s["teams"][0]["placement"] = "localLlm"
    elif mode in ("invalid", "disconnected", "timeout"):
        s["teams"][1]["phase"] = "keep"
        s["phaseTimesSeconds"] = [1, 2, 4]
    return s


def verify_batches(mode, scenario_data, actions, inputs, states):
    expected = [s * 10 for s in scenario_data["phaseTimesSeconds"] if s * 10 < states[-1]["tick"]]
    require(len(inputs) == len(expected), "Missing, repeated or terminal phase")
    for n, (tick, batch) in enumerate(zip(expected, inputs), 1):
        require(batch["phaseId"] == f"p{n}" and batch["atTick"] == tick and batch["applyTick"] == tick + 1,
                "Schedule and effective tick differ")
        require(sorted(c["teamId"] for c in batch["choices"]) == ["A", "B"], "Missing or duplicate team answer")
        for record in batch["choices"]:
            side = record["teamId"]
            action = actions.get((tick, side))
            source = "localLlm" if action else "keep"
            if action == "hold":
                action = "bonus"
            reason = "keep" if not action else "ok" if action in OPTIONS else action
            choice = action if action in OPTIONS else "keep"
            previous = team(states[tick], side)["policy"]
            applied = previous if choice == "keep" else choice
            require(record == dict(teamId=side, source=source, choice=choice, applied=applied, reason=reason),
                    "Recorded phase source, choice, reason or applied policy differs")
            require(team(states[tick + 1], side)["policy"] == applied, "Choice did not take effect on the next tick")
    for tick, state in enumerate(states):
        require(state["tick"] == tick, "Tick lost or repeated around a phase")
        if tick and tick - 1 not in expected:
            require(all(team(states[tick - 1], side)["policy"] == team(state, side)["policy"] for side in "AB"),
                    "Policy changed outside phase boundaries")
    if mode == "score-end":
        require(states[-1]["tick"] == 10 and states[-1]["result"]["reason"] == "score",
                "Scheduled phase took precedence over score limit")
        return
    require(states[-1]["tick"] == 40 and states[-1]["result"]["reason"] == "time",
            "Timeout or inference time changed the number of ticks")
    changed = mode in ("swap", "combined", "invalid", "disconnected", "timeout")
    require([team(states[11], side)["score"] for side in "AB"] == ([5, 1] if changed else [1, 1]),
            "Wrong regular/bonus score or double counting")
    if changed:
        require(team(states[10], "A")["policy"] == "score" and team(states[11], "A")["policy"] == "bonus",
                "First response was applied before the phase finished")
    if mode in ("swap", "combined"):
        require([[team(states[t], side)["policy"] for side in "AB"] for t in (20, 21, 31)]
                == [["bonus", "score"], ["score", "bonus"], ["score", "bonus"]],
                "Changes were not simultaneous or keep reset an existing policy")
    elif changed:
        require(team(states[21], "A")["policy"] == "bonus", "Fallback lost the previous policy")


def accept(cli, root, report):
    data = str(root / "user")
    env = dict(os.environ, HOME=data, XDG_DATA_HOME=data, APPDATA=data, LOCALAPPDATA=data, DOTNET_CLI_HOME=data,
               DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", OLLAMA_NO_CLOUD="1")

    def run(*args, expected=0):
        proc = subprocess.run([*cli, "field", *args], cwd=root, env=env, capture_output=True, timeout=25)
        require(proc.returncode == expected, "Unexpected CLI exit status")
        return json.loads(proc.stderr if expected else proc.stdout)

    run("empty", "--width", "12", "--depth", "12", "--out", "empty.json")
    blank = json.loads((root / "empty.json").read_bytes())
    for mode in ("manual", "missing-model", "disabled", "time-end", "score-end", "keep", "swap", "combined",
                 "invalid", "disconnected", "timeout"):
        item = {"case": mode, "passed": False}
        report["checks"].append(item)
        scenario_data = scenario(blank, mode)
        path, trace, folder = root / "source.json", root / f"{mode}.ndjson", root / mode
        path.write_bytes(encode(scenario_data))
        actions = {}
        if mode in ("swap", "combined"):
            actions = {(10, "A"): "hold", (10, "B"): "score", (20, "A"): "score",
                       (20, "B"): "bonus", (30, "A"): "keep", (30, "B"): "keep"}
        elif mode in ("invalid", "disconnected", "timeout"):
            actions = {(10, "A"): "bonus", (20, "A"): mode}
        with server(trace, actions) as mock:
            env["OLLAMA_HOST"] = f"{HOST}:{mock.server_port}"
            args = ["--scenario", path.name, "--trace", trace.name, "--out", mode, "--port", str(mock.server_port),
                    "--timeout", "1" if mode in ("timeout", "disconnected") else "8"]
            if mode not in ("missing-model", "disabled", "time-end", "keep"):
                args.extend(["--model", MODEL])
            if mode == "combined":
                args.extend(["--auto", "A"])
            if mode in ("missing-model", "manual"):
                error = run("run", *args, expected=2)
                require(error["code"] == ("MANUAL_PHASE" if mode == "manual" else "LOCAL_SETTINGS"),
                        "Unattended phase was rejected for the wrong reason")
                require(mock.requests == 0 and not trace.exists() and not folder.exists()
                        and not list(root.glob(mode + ".partial-*")), "Rejected phase left side effects")
                item.update(passed=True, requests=0, rejected=error["code"])
                continue
            game = run("run", *args)
            require(not mock.errors, mock.errors[0] if mock.errors else "")
            if mode in ("timeout", "disconnected"):
                require(mock.delayed is not None and time.monotonic() - mock.delayed > .8,
                        "Fallback did not respect its one-second deadline")
            mock.release.set()
            expected_placement = int(mode == "combined")
            require(mock.seen == set(actions) and game["phaseCalls"] == len(actions)
                    and game["placementCalls"] == mock.placements == expected_placement
                    and mock.requests == expected_placement + len(actions), "Wrong request count")
            if mode in ("swap", "combined"):
                require(mock.frozen == 1, "Expected a suspended phase")
            model_id = json.loads((folder / "initial.json").read_bytes()).get("modelId")
            if mock.requests:
                require(model_id == sha256(MODEL.encode()).hexdigest(), "Missing model identifier")
            if mode in ("keep", "disabled", "time-end"):
                require(model_id is None, "Configuration was stored despite no model being needed")
            batches = rows(folder / "inputs.ndjson")
            states = [r["state"] for r in rows(trace)]
            verify_batches(mode, scenario_data, actions, batches, states)
            require(game["phases"] == len(batches) and game["result"] == states[-1]["result"],
                    "Run summary disagrees with committed inputs or trace")
            before = mock.requests
            again = root / f"{mode}-replay.ndjson"
            replay = run("replay", mode, "--verify", "--trace", again.name)
            require(replay["verified"] and replay["phases"] == len(batches) and replay["states"] == len(states)
                    and game["result"] == replay["result"] and game["teams"] == replay["teams"]
                    and game["matchId"] == replay["matchId"] and trace.read_bytes() == again.read_bytes(),
                    "Replayed ticks or outcome differ")
            require(before == mock.requests and not mock.errors, "Replay queried a model")
            for filename in folder.rglob("*"):
                if filename.is_file():
                    raw = filename.read_bytes()
                    require(not any(word in raw for word in (MODEL.encode(), b"fixture-response-only", b"/api/chat",
                                                             b'"messages"', b'"allowedChoices"', b'"publicTasks"')),
                            "Model configuration, reply or prompt persisted in the recording")
            item.update(passed=True, states=len(states), phases=len(batches), phaseCalls=game["phaseCalls"],
                        placementCalls=game["placementCalls"], replayCalls=mock.requests - before, frozen=mock.frozen,
                        scores=[t["score"] for t in game["teams"]], traceSha256=sha256(trace.read_bytes()).hexdigest())
    require((root / "swap.ndjson").read_bytes() == (root / "combined.ndjson").read_bytes(),
            "Initial placement and phase calls interfered with each other")

    # Recompute the file digest to test the replay's phase validator rather than its outer integrity check.
    item = {"case": "wrong-apply-tick", "passed": False}
    report["checks"].append(item)
    path, header = root / "swap/inputs.ndjson", root / "swap/match.json"
    batches = rows(path)
    batches[0]["applyTick"] += 1
    path.write_bytes(b"".join(encode(batch) + b"\n" for batch in batches))
    metadata = json.loads(header.read_bytes())
    metadata["files"]["inputs.ndjson"] = sha256(path.read_bytes()).hexdigest()
    header.write_bytes(encode(metadata))
    error = run("replay", "swap", "--verify", expected=3)
    require(error["code"] == "REPLAY_MISMATCH", "Replay trusted the modified phase")
    item.update(passed=True, rejected=error["code"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", type=Path, help="Published executable instead of the Release DLL")
    parser.add_argument("--out", type=Path, required=True, help="New evidence directory")
    args = parser.parse_args()
    cli = [str(args.cli.resolve())] if args.cli else ["dotnet", str(RELEASE)]
    out = args.out.resolve()
    try:
        out.mkdir(parents=True, exist_ok=False)
    except OSError:
        parser.error("Choose a new writable directory.")
    report = {"passed": False, "native": bool(args.cli), "transport": "loopback HTTP mock", "checks": []}
    try:
        with TemporaryDirectory(dir=out) as scratch:
            accept(cli, Path(scratch), report)
        report["passed"] = True
    except Failure as exc:
        report["error"] = str(exc)
    except Exception as exc:
        report["error"] = type(exc).__name__
    data = json.dumps(report, indent=2, ensure_ascii=False) + "\n"
    (out / "report.json").write_text(data, encoding="utf-8")
    print(data, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
