"""Verify APK runtime digests, native ABI, ELF load alignment and ZIP offsets."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import struct
import zipfile


PAGE = 16384
MACHINES = {"arm64-v8a": 183, "x86_64": 62}


def sha(data):
    return hashlib.sha256(data).hexdigest()


def segments(data, machine):
    if data[:6] != b"\x7fELF\x02\x01" or struct.unpack_from("<H", data, 18)[0] != machine:
        raise ValueError("Malformed or unexpected ELF64 machine")
    offset = struct.unpack_from("<Q", data, 32)[0]
    stride, count = struct.unpack_from("<HH", data, 54)
    if stride < 56 or offset + stride * count > len(data):
        raise ValueError("Invalid program header bounds")
    loads = []
    for index in range(count):
        typ, _, file_offset, address, _, _, _, alignment = struct.unpack_from("<IIQQQQQQ", data, offset + index * stride)
        if typ == 1:
            loads.append((alignment, (address - file_offset) % PAGE == 0))
    if not loads:
        raise ValueError("ELF has no load segments")
    return {"minimumAlignment": min(align for align, _ in loads),
            "aligned16KiB": all(align >= PAGE and congruent for align, congruent in loads)}


def inspect_runtime(apk, abi):
    machine = MACHINES[abi]
    with apk.open("rb") as file, zipfile.ZipFile(file) as package:
        manifest = json.loads(package.read("assets/runtime.json"))
        if manifest["abi"] != abi:
            raise ValueError("Unexpected packaged ABI")
        payload = package.read("assets/runtime.zip")
        catalog = package.read("assets/android-options.json")
        if sha(payload) != manifest["runtimeSha256"] or sha(catalog) != manifest["catalogSha256"]:
            raise ValueError("APK asset hash mismatch")
        entries = []
        packaged = [entry for entry in package.infolist() if entry.filename.startswith("lib/") and entry.filename.endswith(".so")]
        if not packaged or any(entry.filename.split("/")[1] != abi for entry in packaged):
            raise ValueError("APK contains an unexpected native ABI")
        for entry in packaged:
            data = package.read(entry)
            path = entry.filename
            name = Path(path).name
            digest = manifest["native"].get(name)
            if digest is not None and sha(data) != digest:
                raise ValueError(f"{path} hash differs from runtime manifest")
            file.seek(entry.header_offset + 26)
            name_size, extra_size = struct.unpack("<HH", file.read(4))
            stored = entry.compress_type == zipfile.ZIP_STORED
            data_offset = entry.header_offset + 30 + name_size + extra_size
            entries.append({"file": path, "bytes": len(data), "sha256": sha(data),
                            "stored": stored, "storedOffset16KiB": data_offset % PAGE == 0 if stored else None,
                            **segments(data, machine)})
        if set(manifest["native"]) - {Path(entry.filename).name for entry in packaged}:
            raise ValueError("A required runtime component is missing")
        with zipfile.ZipFile(io.BytesIO(payload)) as runtime:
            for entry in runtime.infolist():
                if entry.filename.endswith(".so"):
                    data = runtime.read(entry)
                    entries.append({"file": f"assets/runtime.zip!/{entry.filename}", "bytes": len(data),
                                    "sha256": sha(data), **segments(data, machine)})
    return {
        "apk": apk.name,
        "bytes": apk.stat().st_size,
        "sha256": sha(apk.read_bytes()),
        "abi": abi,
        "runtimeManifest": manifest,
        "elfAlignment16KiB": all(entry["aligned16KiB"] for entry in entries),
        "storedZipAlignment16KiB": all(entry.get("storedOffset16KiB") is not False for entry in entries),
        "entries": entries,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--abi", choices=MACHINES, required=True)
    parser.add_argument("--receipt", type=Path, required=True)
    args = parser.parse_args()
    result = inspect_runtime(args.apk, args.abi)
    args.receipt.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({key: value for key, value in result.items() if key not in {"entries", "runtimeManifest"}}))
    return 0 if result["elfAlignment16KiB"] and result["storedZipAlignment16KiB"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
