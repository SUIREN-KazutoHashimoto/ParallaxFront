"""Exercise placement with a temporary local HTTP test double. No inference service required."""

import argparse
from contextlib import contextmanager
from copy import deepcopy
from hashlib import sha256
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import signal
import subprocess
import sys
from tempfile import TemporaryDirectory
from threading import Event, Lock, Thread
import time


ROOT = Path(__file__).resolve().parents[1]
RELEASE = ROOT / "src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli.dll"
LIMIT = 1024 * 1024
MODEL = "fixture-only:placement-probe"
LOOPBACK = "127.0.0.1"
PRIVATE = (MODEL.encode(), b'"messages"', b'"allowedSlots"', b'"assignments"',
           b'fixture-response-only', b'/api/chat', b'"prefixItems"')


class Failure(Exception):
    """Only static, non-sensitive messages are reported."""


def require(ok, message):
    if not ok:
        raise Failure(message)


def encoded(value):
    return json.dumps(value, separators=(",", ":")).encode("ascii")


def read(path):
    return json.loads(path.read_bytes())


def plan(scenario, teams):
    """Independently enumerate candidates and choose different slots when possible."""
    result = deepcopy(scenario)
    occupied = [u["position"] for u in scenario["roster"] if u["fixed"] or u["team"] not in teams]
    layers = {t["id"]: t["layer"] for t in scenario["unitCatalog"]}
    slots = {s["id"]: s for s in scenario["slots"] if s["position"] not in occupied}
    requests, answers = [], []
    for team in sorted(teams):
        options, assignments, used = [], [], set()
        for u in sorted(result["roster"], key=lambda row: row["id"]):
            if u["team"] != team or u["fixed"]:
                continue
            ids = sorted(k for k, s in slots.items() if s["team"] == team and s["layer"] == layers[u["type"]])
            options.append({"unitId": u["id"], "allowedSlots": ids})
            choice = next(k for k in reversed(ids) if k not in used)
            used.add(choice)
            assignments.append({"unitId": u["id"], "slotId": choice})
            u["position"] = slots[choice]["position"]
        if options:
            requests.append({"teamId": team, "units": options})
            answers.append({"assignments": assignments})
    return requests, answers, result


class LocalChat(ThreadingHTTPServer):
    # server_close waits for workers. The release event also opens on test failure.
    daemon_threads = False

    def __init__(self, requests, answers, mode, scenario):
        self.requests, self.answers, self.mode = requests, answers, mode
        self.identifiers = {row["id"] for key in ("roster", "slots", "tasks")
                            for row in (scenario or {}).get(key, [])}
        self.lock, self.holding, self.release = Lock(), Event(), Event()
        self.count = self.active = self.peak = 0
        self.errors, self.redactions = [], list(PRIVATE)
        super().__init__((LOOPBACK, 0), Handler)

    def handle_error(self, request, client_address):
        self.errors.append("Unexpected mock HTTP handler failure")


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    timeout = 5

    def log_message(self, *args):
        pass  # Never print HTTP bodies, headers or targets.

    def do_GET(self):
        self.server.errors.append("Unexpected GET, discovery or redirect")
        self.send_error(405)

    def check_request(self, expected):
        require(self.path == "/api/chat" and self.headers.get("Host") == f"{LOOPBACK}:{self.server.server_port}",
                "Unexpected HTTP endpoint")
        require(not any(k in self.headers for k in ("Authorization", "Proxy-Authorization", "Cookie")),
                "Credentials or cookies were sent")
        size = int(self.headers["Content-Length"])
        require(0 < size <= 4 * LIMIT and self.headers.get_content_type() == "application/json", "Bad HTTP format")
        raw = self.rfile.read(size)
        envelope = json.loads(raw)
        require(envelope["model"] == MODEL and envelope["stream"] is False, "Bad local model or streaming flag")
        require(set(envelope) == {"model", "stream", "messages", "format", "options"}
                and envelope["options"] == {"temperature": 0}, "Unexpected extra request fields")
        messages = envelope["messages"]
        require([m["role"] for m in messages] == ["system", "user"]
                and all(set(m) == {"role", "content"} for m in messages), "Unexpected messages")
        require(json.loads(messages[1]["content"]) == expected, "Wrong team, unit or eligible slots in request")
        schema = envelope["format"]
        rows = schema["properties"]["assignments"]
        require(schema["additionalProperties"] is False and schema["required"] == ["assignments"]
                and rows["minItems"] == rows["maxItems"] == len(expected["units"])
                and len(rows["prefixItems"]) == len(expected["units"]), "Malformed assignment schema")
        for spec, unit in zip(rows["prefixItems"], expected["units"]):
            props = spec["properties"]
            require(spec["additionalProperties"] is False and props["unitId"]["enum"] == [unit["unitId"]]
                    and props["slotId"]["enum"] == unit["allowedSlots"], "Schema includes unoffered choices")
        allowed = {unit["unitId"] for unit in expected["units"]}
        allowed.update(slot for unit in expected["units"] for slot in unit["allowedSlots"])
        blocked = [b"draftRevision", b"requestId", b"position"]
        blocked += [token.encode() for token in self.server.identifiers - allowed]
        require(not any(token in raw for token in blocked), "Private, fixed or opposing identifiers in request")
        self.server.redactions.extend([raw, *(m["content"].encode() for m in messages)])

    def do_POST(self):
        mock = self.server
        self.close_connection = True
        with mock.lock:
            i = mock.count
            mock.count += 1
            mock.active += 1
            mock.peak = max(mock.peak, mock.active)
        try:
            require(i < len(mock.requests), "Unplanned request, redirect or retry")
            self.check_request(mock.requests[i])
            if i == 0 and len(mock.requests) == 2:
                time.sleep(.12)  # A parallel implementation would now also send the second request.
            answer = mock.answers[i]
            if mock.mode == "invalid-second" and i == 1:
                answer["assignments"][0]["slotId"] = "ReservedAnchor"
            content = encoded(answer).decode()
            if mock.mode == "duplicate-key":
                content = '{"assignments":[],' + content[1:]
            body = encoded({"message": {"role": "assistant", "content": content}, "done": True,
                            "metadata": "fixture-response-only"})
            if mock.mode in ("boundary", "oversize", "chunked"):
                body = body.ljust(LIMIT + int(mock.mode != "boundary"), b" ")
        except Exception as exc:
            mock.errors.append(str(exc) if isinstance(exc, Failure) else "Invalid HTTP request structure")
            self.send_error(400)
            return
        finally:
            with mock.lock:
                mock.active -= 1
        try:
            redirect = mock.mode == "redirect"
            self.send_response(307 if redirect else 200)
            if redirect:
                self.send_header("Location", f"http://{LOOPBACK}:{mock.server_port}/unexpected")
            self.send_header("Content-Type", "application/json")
            self.send_header("Set-Cookie", "fixture=unexpected")
            self.send_header("Connection", "close")
            if mock.mode == "chunked":
                self.send_header("Transfer-Encoding", "chunked")
            else:
                self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            if mock.mode == "chunked":
                for start in range(0, len(body), 16384):
                    chunk = body[start:start + 16384]
                    self.wfile.write(f"{len(chunk):x}\r\n".encode() + chunk + b"\r\n")
                self.wfile.write(b"0\r\n\r\n")
            elif mock.mode == "cut":
                self.wfile.write(body[:12])  # Deliberately stop before the declared Content-Length.
            elif mock.mode in ("late", "interrupt"):
                self.wfile.write(body[:12])
                mock.holding.set()
                mock.release.wait(8)
                self.wfile.write(body[12:])
            else:
                self.wfile.write(body)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            if mock.mode not in ("oversize", "chunked", "late", "interrupt", "redirect"):
                mock.errors.append("Unexpected closed connection")


@contextmanager
def local_chat(requests, answers, mode, scenario):
    with LocalChat(requests, answers, mode, scenario) as server:
        thread = Thread(target=server.serve_forever, args=(.02,))
        thread.start()
        try:
            yield server
        finally:
            server.release.set()
            server.shutdown()
            thread.join()


def invoke(cli, root, report, label, args, scenario=None, teams=(), mode="ok", error=None):
    requests, answers, expected = plan(scenario, teams) if scenario else ([], [], None)
    item = {"case": label, "passed": False}
    report["checks"].append(item)
    start = time.monotonic()
    with local_chat(requests, answers, mode, scenario) as server:
        port = str(server.server_port)
        data = str(root / "data")
        env = dict(os.environ, HOME=data, XDG_DATA_HOME=data, APPDATA=data, LOCALAPPDATA=data,
                   DOTNET_CLI_HOME=data, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1",
                   OLLAMA_HOST=f"{LOOPBACK}:{port}", OLLAMA_NO_CLOUD="1")
        command = [*cli, "field", *args]
        if args[0] in ("place", "run"):
            command += ["--port", port, "--timeout", "1" if mode == "late" else "10"]
            if teams:
                command += ["--model", MODEL]
        with subprocess.Popen(command, cwd=root, env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                              start_new_session=os.name == "posix") as child:
            try:
                if mode == "interrupt":
                    require(server.holding.wait(6), "No pending request to interrupt")
                    if os.name == "posix":
                        child.send_signal(signal.SIGINT)
                    else:
                        child.terminate()
                stdout, stderr = child.communicate(timeout=15)
            finally:
                if child.poll() is None:
                    child.kill()
                    child.communicate()
    item.update(exitCode=child.returncode, requests=server.count, peakOutstanding=server.peak,
                elapsedMs=round((time.monotonic() - start) * 1000))
    if server.errors:
        raise Failure(server.errors[0])
    require(server.count == len(requests) and server.peak <= 1, "Calls were missing, repeated or concurrent")
    require(not any(token in stdout + stderr for token in server.redactions), "Private material in CLI output")
    output = {}
    if mode == "interrupt":
        require(child.returncode != 0 and not stdout, "Interrupted command succeeded")
    else:
        expected_exit = 4 if error in ("DISCONNECTED", "HTTP", "TIMEOUT") else 2 if error else 0
        require(child.returncode == expected_exit, "Unexpected CLI exit code")
        output = json.loads(stderr if error else stdout)
        if error:
            require(output["code"] == error and not stdout, "Unexpected rejection reason")
            item["reason"] = error
        elif args[0] in ("place", "run"):
            field = "calls" if args[0] == "place" else "placementCalls"
            require(output[field] == len(requests), "CLI and HTTP placement counts differ")
    if mode == "late":
        require(server.holding.is_set() and 850 <= item["elapsedMs"] < 7500, "Deadline was not enforced")
    for file in root.rglob("*"):
        if file.is_file():
            blob = file.read_bytes()
            require(not any(token in blob for token in server.redactions), "Private chat material persisted")
    item["passed"] = True
    return output, expected


def accept(cli, root, report):
    def call(*args, **kwargs):
        return invoke(cli, root, report, *args, **kwargs)

    call("generate", ["generate", "--preset", "integrated", "--count", "5", "--out", "original.json"])
    source = read(root / "original.json")
    fixed = next(u for u in source["roster"] if u["team"] == "A" and u["type"] == "rover")
    fixed.update(id="FixedAnchor", fixed=True)
    next(s for s in source["slots"] if s["position"] == fixed["position"])["id"] = "ReservedAnchor"
    source["tasks"][0]["id"] = "ObserverOnly"
    source["teams"][0]["name"] = "ObserverOnly"
    original = encoded(source)
    path = root / "source.json"
    path.write_bytes(original)
    manual, _ = call("manual", ["run", "--scenario", "source.json", "--out", "manual"])
    require(manual["placementCalls"] == 0, "Manual run contacted the server")

    both = ["--scenario", "source.json", "--auto", "A,B"]
    for mode, error in (("invalid-second", "SLOT_DENIED"), ("duplicate-key", "BAD_SHAPE"),
                        ("cut", "DISCONNECTED"), ("redirect", "HTTP"), ("oversize", "SIZE"),
                        ("chunked", "SIZE"), ("late", "TIMEOUT"), ("interrupt", None)):
        teams = ("A", "B") if mode == "invalid-second" else ("A",)
        args = ["run", "--scenario", "source.json", "--auto", ",".join(teams),
                "--out", "rejected", "--trace", "rejected.ndjson"]
        call(mode, args, source, teams, mode, error)
        require(not list(root.glob("rejected*")) and path.read_bytes() == original, "A failed run changed data")
    call("atomic-place", ["place", *both, "--out", "rejected.json"], source, ("A", "B"),
         "invalid-second", "SLOT_DENIED")
    require(not list(root.glob("rejected*")) and path.read_bytes() == original, "Partial placement persisted")

    automatic = deepcopy(source)
    for team in automatic["teams"]:
        team["placement"] = "localLlm"
    (root / "automatic.json").write_bytes(encoded(automatic))
    recovered, _ = call("manual-recovery", ["run", "--scenario", "automatic.json", "--auto", "none",
                                            "--out", "manual-recovery"])
    require(recovered["result"] == manual["result"]
            and read(root / "manual-recovery/initial.json") == read(root / "manual/initial.json"),
            "Manual recovery lost previous edits")
    locked = deepcopy(source)
    for unit in locked["roster"]:
        if unit["team"] == "A":
            unit["fixed"] = True
    (root / "locked.json").write_bytes(encoded(locked))
    call("fully-fixed", ["place", "--scenario", "locked.json", "--auto", "A", "--out", "unchanged.json"],
         locked, ("A",))
    require(read(root / "unchanged.json") == locked, "Fully locked team was changed")

    result, partial = call("one-mib", ["place", "--scenario", "source.json", "--auto", "B", "--out", "one.json"],
                           source, ("B",), "boundary")
    require(result["prepared"] and read(root / "one.json") == partial, "Manual team was changed")
    result, expected = call("prepare", ["place", *both, "--out", "prepared.json"], source, ("A", "B"))
    require(result["prepared"] and read(root / "prepared.json") == expected and expected != source,
            "Prepared grid differs from the eligible assignments")
    require(path.read_bytes() == original, "Source was changed during placement")
    offline, _ = call("play-prepared", ["run", "--scenario", "prepared.json", "--out", "offline",
                                        "--trace", "offline.ndjson"])
    auto, _ = call("auto-run", ["run", *both, "--out", "auto", "--trace", "auto.ndjson"], source, ("A", "B"))
    require(read(root / "auto/initial.json")["scenario"]["roster"] == expected["roster"], "Wrong initial roster")
    require(offline["result"] == auto["result"], "Prepared run differs from direct run")
    replay, _ = call("verify", ["replay", "auto", "--verify", "--trace", "replay.ndjson"])
    require(replay["verified"] and auto["result"] == replay["result"]
            and auto["matchId"] == replay["matchId"], "Replay did not reproduce the accepted match")
    trace = (root / "auto.ndjson").read_bytes()
    require(trace == (root / "offline.ndjson").read_bytes() == (root / "replay.ndjson").read_bytes(),
            "Prepared, automatic and replay traces differ")
    require(len(trace.splitlines()) == replay["states"], "Trace length mismatch")
    report.update(states=replay["states"], traceSha256=sha256(trace).hexdigest(),
                  acceptedTeams=["A", "B"], afterAcceptanceCalls=sum(row["requests"] for row in report["checks"]
                                                                    if row["case"] in ("play-prepared", "verify")))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True, help="New evidence directory")
    parser.add_argument("--cli", type=Path, help="Native CLI executable instead of the Release DLL")
    args = parser.parse_args()
    cli = [str(args.cli.resolve())] if args.cli else ["dotnet", str(RELEASE)]
    out = args.out.resolve()
    try:
        out.mkdir(parents=True, exist_ok=False)
    except OSError:
        parser.error("Choose an unused, writable output directory.")
    report = {"passed": False, "transport": "loopback HTTP mock", "native": bool(args.cli), "checks": []}
    try:
        with TemporaryDirectory(dir=out) as scratch:
            accept(cli, Path(scratch), report)
        report["passed"] = True
    except Failure as exc:
        report["error"] = str(exc)
    except Exception as exc:
        # Exceptions can contain command lines, response fragments and machine-specific paths.
        report["error"] = type(exc).__name__
    finally:
        data = json.dumps(report, ensure_ascii=False, indent=2) + "\n"
        (out / "report.json").write_text(data, encoding="utf-8")
        print(data, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
