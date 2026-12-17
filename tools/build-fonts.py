"""Optional maintenance tool. Requires fonttools and the Noto Sans CJK 2.004 TTCs."""
import argparse
from pathlib import Path
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
client = root / "client/Parallax.Godot"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--dir", default="/usr/share/fonts/opentype/noto", type=Path)
args = parser.parse_args()
with tempfile.TemporaryDirectory() as directory:
    # JIS X 0208 and the UI's additional punctuation, independent of system font selection.
    glyphs = set()
    for n in range(0x20, 0x10000):
        try:
            chr(n).encode("iso2022_jp")
            glyphs.add(chr(n))
        except UnicodeEncodeError:
            pass
    # Operation has user-facing names and validation messages in its shared catalog.
    for folder in (client, root / "src/Parallax.Core/Operations"):
        for source in folder.glob("*.cs"):
            glyphs.update(source.read_text(encoding="utf-8"))
    text = Path(directory) / "glyphs.txt"
    text.write_text("".join(sorted(glyphs)), encoding="utf-8")
    for weight in ("Regular", "Bold"):
        source = args.dir / f"NotoSansCJK-{weight}.ttc"
        dest = client / "fonts" / f"NotoSansJP-Subset-{weight}.otf"
        subprocess.run(["pyftsubset", str(source), "--font-number=0",
                        "--name-IDs=0,1,2,3,4,5,6,13,14",
                        f"--text-file={text}", f"--output-file={dest}"], check=True)
