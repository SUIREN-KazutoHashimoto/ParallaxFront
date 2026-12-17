"""Export a self-contained Parallax Front game and CLI for each supported desktop."""

import argparse
import hashlib
import os
from pathlib import Path
import re
import shlex
import shutil
import stat
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


ROOT = Path(__file__).resolve().parents[1]
GODOT = os.environ.get("GODOT_BIN", "godot")
CLIENT = "client/Parallax.Godot"
TARGETS = {
    "win-x64": ("Windows Desktop", "ParallaxFront.exe"),
    "linux-x64": ("Linux", "ParallaxFront.x86_64"),
}


def run(log, *args):
    # Neither the exporter nor dotnet needs access to a player's OpenAI credentials.
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("OPENAI_")}
    with log.open("x", encoding="utf-8") as output:
        print(shlex.join(map(str, args)), file=output, flush=True)
        result = subprocess.run(args, cwd=ROOT, env=env, stdout=output, stderr=subprocess.STDOUT)
    if result.returncode:
        raise RuntimeError(f"{args[0]} exited with code {result.returncode}. See {log}")


def documents():
    handoff = ROOT / "handoff"
    dist = ROOT / "distribution"
    files = {
        Path("README_JA.md"): dist / "README_JA.md",
        Path("LLM_JA.md"): dist / "LLM_JA.md",
        Path("LICENSE"): ROOT / "LICENSE",
        Path("sdk/03_MOD_SDK_v1.md"): handoff / "03_MOD_SDK_v1.md",
    }
    for path in (dist / "LICENSES").rglob("*"):
        if path.is_file():
            files[path.relative_to(dist)] = path
    for section in ("contracts", "mods", "profiles"):
        for path in (handoff / section).rglob("*.json"):
            files[Path("sdk") / path.relative_to(handoff)] = path
    for origin in ("content", "sdk"):
        base = ROOT / origin
        for source in base.rglob("*"):
            if source.is_file() and source.suffix in (".json", ".md"):
                files[Path("sdk") / source.relative_to(base)] = source
    for path in files.values():
        if not path.is_file() or path.is_symlink() or not path.stat().st_size:
            raise ValueError(f"Missing or invalid distribution file: {path.name}")
    return files


def check_credentials(data):
    # Only search candidate buffers. Managed string literals are commonly stored in UTF-16LE.
    if ((b"sk-" in data and re.search(rb"(?<![A-Za-z0-9_])sk-[-A-Za-z0-9_]{24}", data))
            or (b"s\0k\0-\0" in data and re.search(rb"(?<![A-Za-z0-9_]\0)s\0k\0-\0(?:[-A-Za-z0-9_]\0){24}", data))):
        raise ValueError("Possible embedded OpenAI credential in export")


def archive(folder, destination):
    # Normalize timestamps, order and modes independently of the build machine's umask.
    with ZipFile(destination, "x") as package:
        for path in sorted(folder.rglob("*")):
            check_credentials(path.name.encode("utf-8"))
            if path.is_symlink():
                raise ValueError(f"Unexpected symbolic link: {path.name}")
            if path.is_dir():
                continue
            if (path.suffix.lower() in {".pdb", ".cs", ".ndjson", ".key", ".pem", ".pfx"}
                    or path.name.lower().startswith(".env")):
                raise ValueError(f"Unexpected development file: {path.name}")
            info = ZipInfo(path.relative_to(folder.parent).as_posix())
            info.create_system = 3
            executable = path.name in {"ParallaxFront.x86_64", "Parallax.Cli", "createdump"}
            info.external_attr = (stat.S_IFREG | (0o755 if executable else 0o644)) << 16
            info.compress_type = ZIP_DEFLATED
            with path.open("rb") as src, package.open(info, "w") as dest:
                carry = b""
                while block := src.read(1024 * 1024):
                    # Keep enough bytes to include literals split across two chunks.
                    scan = carry + block
                    check_credentials(scan)
                    carry = scan[-54:]
                    dest.write(block)
    digest = hashlib.sha256()
    with destination.open("rb") as src:
        for block in iter(lambda: src.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def package(out, stage):
    docs = documents()
    out.mkdir(parents=True, exist_ok=False)
    logs = out / "logs"
    logs.mkdir()
    run(logs / "dotnet.log", "dotnet", "--version")
    run(logs / "godot.log", GODOT, "--version")
    if ".mono." not in (logs / "godot.log").read_text(encoding="utf-8"):
        raise RuntimeError("Godot .NET is required. Set GODOT_BIN to the .NET editor executable.")
    sums = []
    for rid, (preset, executable) in TARGETS.items():
        print(f"Exporting {stage} {rid}", flush=True)
        with TemporaryDirectory(dir=out) as scratch:
            app = Path(scratch) / "ParallaxFront"
            app.mkdir()
            run(logs / f"{rid}-game.log", GODOT, "--headless", "--path", CLIENT,
                "--export-release", preset, app / executable)
            if not (app / executable).is_file() or not (app / "ParallaxFront.pck").is_file():
                raise RuntimeError(f"Missing export. See {rid}-game.log")
            run(logs / f"{rid}-cli.log", "dotnet", "publish", "src/Parallax.Cli/Parallax.Cli.csproj",
                "-c", "Release", "-r", rid, "--self-contained", "true", "-p:DebugType=None",
                "--output", app / "cli")
            for name, source in docs.items():
                (app / name).parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(source, app / name)
            name = f"ParallaxFront-{stage}-{rid}.zip"
            digest = archive(app, Path(scratch) / name)
            (Path(scratch) / name).rename(out / name)
            sums.append(f"{digest}  {name}\n")
    (out / "SHA256SUMS").write_text("".join(sums), encoding="ascii", newline="\n")
    print(out / "SHA256SUMS")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True, help="New output directory")
    parser.add_argument("--stage", default="P8", help="Distribution milestone, e.g. P8 or P8-r2")
    args = parser.parse_args()
    if not re.fullmatch(r"P[0-9]+(?:-r[1-9][0-9]*)?", args.stage):
        parser.error("Expected a stage such as P0 or P4-r2.")
    try:
        package(args.out.absolute(), args.stage)
    except (ValueError, OSError, RuntimeError) as error:
        print(error, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
