"""Validate the assembled osx-arm64 tree on either Ubuntu or macOS."""
import json
from pathlib import Path
import struct
import subprocess
import sys


def verify(root):
    manifests = sorted(root.glob("*/plugin.json"))
    if not manifests:
        raise ValueError(f"No plugins in {root}")
    for manifest in manifests:
        dll = manifest.parent / (manifest.parent.name + ".dll")
        with dll.open("rb") as stream:
            if stream.read(2) != b"MZ":
                raise ValueError(f"Invalid PE file: {dll}")
            stream.seek(0x3C)
            stream.seek(struct.unpack("<I", stream.read(4))[0])
            if stream.read(6) != b"PE\0\0\x64\xaa":  # IMAGE_FILE_MACHINE_ARM64
                raise ValueError(f"Expected an ARM64 assembly: {dll}")

    libraries = sorted(root.rglob("*.dylib"))
    for library in libraries:
        info = subprocess.check_output(["file", "-b", str(library)], text=True)
        if "Mach-O" not in info or "arm64" not in info:
            raise ValueError(f"Expected a macOS ARM64 library: {library}: {info.strip()}")
    for path in root.rglob("*"):
        if path.name.endswith(".so") or ".so." in path.name:
            raise ValueError(f"Linux library in macOS package: {path}")
    pdf = root / "ForkPlus.Plugins.Pdf" / "pdfium.dylib"
    if not pdf.is_file():
        raise ValueError(f"Missing {pdf}")
    for component in ("ffmpeg", "miniaudio"):
        manifest = Path("third_party") / component / "manifest.json"
        names = json.loads(manifest.read_text(encoding="utf-8"))["runtimeLibraries"]
        for plugin in ("Audio", "Video"):
            folder = root / ("ForkPlus.Plugins." + plugin)
            for name in names:
                if not any(folder.glob(f"lib{name}.*dylib")):
                    raise ValueError(f"Missing {name} in {folder}")
    print(f"Verified {len(manifests)} ARM64 plugins and {len(libraries)} Mach-O libraries")


if __name__ == "__main__":
    verify(Path(sys.argv[1]))
