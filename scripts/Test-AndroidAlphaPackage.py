"""Inspect Android Alpha ABI, native libraries and embedded code."""

import argparse
import json
from pathlib import Path
import runpy
import struct
import zipfile


_elf = runpy.run_path(str(Path(__file__).with_name("Test-AndroidRuntimePocPackage.py")))


def inspect(apk, abi, with_runtime=False):
    with apk.open("rb") as stream, zipfile.ZipFile(stream) as package:
        native = [entry for entry in package.infolist()
                  if entry.filename.startswith("lib/") and entry.filename.endswith(".so")]
        architectures = sorted({entry.filename.split("/")[1] for entry in native})
        if architectures != [abi]:
            raise ValueError(f"Expected a single {abi} ABI, found {architectures}")
        required = {"libassembly-store.so", "libcoreclr.so", "libHarfBuzzSharp.so", "libSkiaSharp.so"}
        if required - {Path(entry.filename).name for entry in native}:
            raise ValueError("Missing .NET runtime, managed assembly store, or rendering library")

        assemblies = ["ModernTubeDownloader.Android", "ModernTubeDownloader.Core", "ModernFormsNext",
                      "ModernFormsNext.WindowKit.Backend.Android"]
        if with_runtime:
            assemblies.append("ModernTubeDownloader.Android.Runtime")
        store = package.read(f"lib/{abi}/libassembly-store.so")
        for assembly in assemblies:
            if assembly.encode("ascii") not in store:
                raise ValueError(f"Embedded assembly identity missing: {assembly}")
        if b"ModernTubeDownloader.Android.Runtime.Poc" in store:
            raise ValueError("Alpha contains the PoC application assembly")
        if not with_runtime and "assets/runtime.json" in package.namelist():
            raise ValueError("Alpha A package unexpectedly contains the Runtime PoC payload")
        libraries = []
        for entry in native:
            stream.seek(entry.header_offset + 26)
            name_length, extra_length = struct.unpack("<HH", stream.read(4))
            offset = entry.header_offset + 30 + name_length + extra_length
            data = package.read(entry)
            libraries.append({
                "name": Path(entry.filename).name,
                "bytes": len(data),
                "sha256": _elf["sha"](data),
                "stored": entry.compress_type == zipfile.ZIP_STORED,
                "storedOffset16KiB": offset % _elf["PAGE"] == 0 if entry.compress_type == zipfile.ZIP_STORED else None,
                **_elf["segments"](data, _elf["MACHINES"][abi]),
            })
    result = {
        "apk": apk.name,
        "abi": abi,
        "bytes": apk.stat().st_size,
        "sha256": _elf["sha"](apk.read_bytes()),
        "embeddedAssemblies": assemblies,
        "elfAlignment16KiB": all(library["aligned16KiB"] for library in libraries),
        "storedZipAlignment16KiB": all(library["storedOffset16KiB"] is not False for library in libraries),
        "nativeLibraries": libraries,
    }
    if with_runtime:
        runtime = _elf["inspect_runtime"](apk, abi)
        result["runtimeManifest"] = runtime["runtimeManifest"]
        result["payloadLibraries"] = [entry for entry in runtime["entries"] if "!/" in entry["file"]]
        result["elfAlignment16KiB"] = runtime["elfAlignment16KiB"]
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--abi", choices=_elf["MACHINES"], required=True)
    parser.add_argument("--receipt", type=Path, required=True)
    parser.add_argument("--with-runtime", action="store_true", help="Require the standalone Alpha runtime payload")
    args = parser.parse_args()
    result = inspect(args.apk, args.abi, args.with_runtime)
    args.receipt.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({key: value for key, value in result.items()
                      if key not in {"nativeLibraries", "runtimeManifest", "payloadLibraries"}}))
    return 0 if result["elfAlignment16KiB"] and result["storedZipAlignment16KiB"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
