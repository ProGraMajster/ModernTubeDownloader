"""Prepare the pinned native and Python payload for the isolated Android runtime PoC."""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path, PurePosixPath
import subprocess
import tarfile
import zipfile


ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "ModernTubeDownloader.Android.Runtime.Poc"
PYTHON = "3.14.11"
YTDLP = "2026.12.06"
PARSER_COMMIT = "8e2116f51251506f0f041f089695a375b528ed4b"
PARSER_SHA256 = "a50a078d5ce8d59e9814783559a83442de15d8cc43dfb8da2cd6648ba1839672"
FFMPEG = "n8.1.2-21-gce3c09c101"
FFMPEG_RELEASE = "https://github.com/tqk2811/FFmpegBuild/releases/download/Release-Android-2026-08-06"
QUICKJS_COMMIT = "d7215b0ad3fc2c562e8317fd9bca058fd4863804"
TOOLS = {
    "yt_dlp.whl": ("https://files.pythonhosted.org/packages/0c/76/fe095c284a3f5e2e58d13e3df86a9b0469685e1807472d23a3e8891b7ded/yt_dlp-2026.12.6-py3-none-any.whl",
                   "68889fa4cd4a5fc89487cd0c53bb7e33ec1ec8213df249604a6a6bb7adde1992", "yt-dlp", YTDLP, "Unlicense"),
    "yt_dlp_ejs.whl": ("https://files.pythonhosted.org/packages/96/5b/283da7401a1450e3da44781dc95c6877ffb66769094e4cccf2a3f5443a66/yt_dlp_ejs-0.9.0-py3-none-any.whl",
                       "26645e3c6ef8cf9fe1ecd99fbbc56c4e2571ee00d0e405bf042b8ceeed55659b", "yt-dlp-ejs", "0.9.0", "Unlicense"),
    "certifi.whl": ("https://files.pythonhosted.org/packages/6d/39/5eec3296860b94ac20bb8ed807725b88f6adfab3f343df592afd975f5f86/certifi-2026.11.20-py3-none-any.whl",
                    "7422df25243767b9877031a2248cb14d09ddac9beee846f4cef3d5c9191d488f", "certifi", "2026.11.20", "MPL-2.0"),
    "quickjs-source.tgz": (f"https://codeload.github.com/quickjs-ng/quickjs/tar.gz/{QUICKJS_COMMIT}",
                           "a49defe70cbcae9226d9fac025af116e87ebae2440dcff1ca3c80b79e1cdef0b", "QuickJS-ng", "0.18.0", "MIT"),
}
ARCH = {
    "arm64-v8a": ("aarch64", "arm64", "7d4ee7897a964d7045a4f0938d19491583a5e747165d69ad25dfa038189e8ab4",
                  "edcf020543464340d9f7ad860333385948577fd51d18693df513f18b74c9ae6b"),
    "x86_64": ("x86_64", "x86_64", "01b813a6500a0408a5294883dec293ccd8aff1c8a906e4701aa097176c4b0cd0",
               "918bb6317ccc20ab8d4dfe5d082e636bda0a75afda5c132cf69fde2f34a5e2ff"),
}


def digest(path):
    with path.open("rb") as stream:
        sha = hashlib.sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            sha.update(block)
    return sha.hexdigest()


def checked_input(root, name, facts):
    target = root / name
    if not target.is_file():
        temporary = target.with_suffix(target.suffix + ".download")
        subprocess.run(["curl", "-fLsS", "--retry", "2", "-o", str(temporary), facts[0]], check=True)
        if digest(temporary) != facts[1]:
            raise ValueError(f"{name} download hash mismatch")
        temporary.replace(target)
    if digest(target) != facts[1]:
        raise ValueError(f"{name} hash mismatch")
    return target


def write_file(root, name, content):
    relative = PurePosixPath(name)
    if relative.is_absolute() or ".." in relative.parts or "\\" in name:
        raise ValueError(f"Unexpected archive path: {name}")
    path = root.joinpath(*relative.parts)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(content)


def write_json(path, content):
    path.write_text(json.dumps(content, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")


def stage_python(archive, include, native, payload):
    with tarfile.open(archive, "r:gz") as source:
        for member in source:
            if not member.isfile():
                continue
            name = member.name.removeprefix("./")
            data = source.extractfile(member)
            if name.startswith("prefix/include/python3.14/"):
                write_file(include, name.removeprefix("prefix/include/python3.14/"), data.read())
            elif name.startswith("prefix/lib/python3.14/") and "__pycache__" not in name:
                write_file(payload, name.removeprefix("prefix/"), data.read())
            elif name in {
                "prefix/lib/libpython3.14.so", "prefix/lib/libcrypto_python.so",
                "prefix/lib/libssl_python.so", "prefix/lib/libsqlite3_python.so",
            }:
                write_file(native, PurePosixPath(name).name, data.read())


def stage_ffmpeg(archive, native, payload):
    with tarfile.open(archive, "r:xz") as source:
        for member in source:
            if not member.isfile():
                continue
            name = member.name.removeprefix("./")
            if name in {"bin/ffmpeg", "bin/ffprobe"}:
                write_file(native, f"lib{PurePosixPath(name).name}.so", source.extractfile(member).read())
            elif name.startswith("lib/") and name.endswith(".so"):
                write_file(native, PurePosixPath(name).name, source.extractfile(member).read())
            elif name == "LICENSE.txt":
                write_file(payload, "notices/FFmpeg-LICENSE.txt", source.extractfile(member).read())


def stage_catalog(parser_path, assets):
    spec = importlib.util.spec_from_file_location("inventory", ROOT / "scripts/Update-YtDlpOptionCatalog.py")
    library = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(library)
    if digest(parser_path) != PARSER_SHA256:
        raise ValueError("The Android yt-dlp wheel and reviewed parser differ")
    groups, _ = library.parse_parser(parser_path.read_text(encoding="utf-8"))
    requested = {
        "--format", "--extract-audio", "--audio-format", "--merge-output-format", "--remux-video",
        "--write-subs", "--sub-langs", "--sub-format", "--convert-subs", "--embed-subs",
    }
    subset = [{"options": group["aliases"], "arity": group["arity"]}
              for group in groups if group["canonical"] in requested and not group["hidden"]]
    if len(subset) != len(requested):
        raise ValueError("The pinned Android option registrations changed")
    write_json(assets / "android-options.json", {
        "schemaVersion": 1, "upstreamCommit": PARSER_COMMIT, "sourceSha256": PARSER_SHA256, "groups": subset,
    })


def stage_fixture(ffmpeg, payload):
    folder = payload / "fixture"
    folder.mkdir(exist_ok=True)
    subprocess.run([
        str(ffmpeg), "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=c=blue:s=96x64:r=10:d=2",
        "-f", "lavfi", "-i", "sine=frequency=440:duration=2", "-map", "0:v", "-map", "1:a", "-c:v",
        "libx264", "-threads", "1", "-c:a", "aac", "-f", "dash", "-seg_duration", "1",
        "-adaptation_sets", "id=0,streams=v id=1,streams=a", "sample.mpd",
    ], check=True, cwd=folder)
    subprocess.run([
        str(ffmpeg), "-hide_banner", "-loglevel", "error", "-y", "-i", "sample.mpd",
        "-map", "0:v", "-map", "0:a", "-c", "copy", "-hls_time", "2", "-hls_list_size", "0", "combined.m3u8",
    ], check=True, cwd=folder)
    write_file(folder, "combined-master.m3u8", (
        '#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=200000,RESOLUTION=96x64,CODECS="avc1.64000A,mp4a.40.2"\n'
        'combined.m3u8\n').encode())
    write_file(folder, "captions.vtt", "WEBVTT\n\n00:00:00.000 --> 00:00:01.100\nZażółć gęślą jaźń.\n".encode())
    write_file(folder, "fixture.html", (
        '<meta charset="utf-8"><title>Próba – gęślą</title><video src="sample.mpd">'
        '<track kind="subtitles" src="captions.vtt" srclang="en"></video>').encode())


def pack_zip(payload, target):
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        for file in sorted(payload.rglob("*")):
            if file.is_file():
                info = zipfile.ZipInfo(file.relative_to(payload).as_posix(), (2020, 1, 1, 0, 0, 0))
                archive.writestr(info, file.read_bytes(), compress_type=zipfile.ZIP_DEFLATED)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--abi", choices=ARCH, default="arm64-v8a")
    parser.add_argument("--input", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--ndk", type=Path, required=True, help="Extracted Android NDK r30")
    parser.add_argument("--fixture-ffmpeg", type=Path, required=True, help="Host FFmpeg used only to generate local test clips")
    args = parser.parse_args()
    arch, ffmpeg_arch, python_hash, ffmpeg_hash = ARCH[args.abi]
    name = f"python-{arch}.tgz"
    media = f"ffmpeg-{ffmpeg_arch}.tar.xz"
    facts = dict(TOOLS)
    facts[name] = (f"https://www.python.org/ftp/python/{PYTHON}/python-{PYTHON}-{arch}-linux-android.tar.gz",
                   python_hash, "CPython Android", PYTHON, "Python-2.0.1")
    facts[media] = (f"{FFMPEG_RELEASE}/ffmpeg-{FFMPEG}-android-{args.abi}-lgpl2-shared-full.tar.xz",
                    ffmpeg_hash, "FFmpeg/FFprobe", FFMPEG, "LGPL-2.1-or-later")
    args.input.mkdir(parents=True, exist_ok=True)
    files = {key: checked_input(args.input, key, value) for key, value in facts.items()}
    out = args.output.resolve() / args.abi
    assets = out / "assets"
    native = out / "lib" / args.abi
    work = out / "work"
    include = work / "include"
    payload = work / "payload"
    if out.exists():
        raise ValueError(f"Choose a fresh output directory for {args.abi}")
    assets.mkdir(parents=True)
    native.mkdir(parents=True)
    stage_python(files[name], include, native, payload)
    stage_ffmpeg(files[media], native, payload)
    for wheel in ("yt_dlp.whl", "yt_dlp_ejs.whl", "certifi.whl"):
        with zipfile.ZipFile(files[wheel]) as source:
            for entry in source.infolist():
                if not entry.is_dir():
                    write_file(payload / "packages", entry.filename, source.read(entry))
    stage_catalog(payload / "packages/yt_dlp/options.py", assets)
    write_file(payload, "poc_worker.py", (PROJECT / "Python/poc_worker.py").read_bytes())
    stage_fixture(args.fixture_ffmpeg.resolve(), payload)

    with tarfile.open(files["quickjs-source.tgz"], "r:gz") as source:
        for entry in source:
            if entry.isfile():
                write_file(work / "qjs", entry.name.split("/", 1)[1], source.extractfile(entry).read())
    write_file(payload, "notices/QuickJS-ng-LICENSE.txt", (work / "qjs/LICENSE").read_bytes())
    toolchains = sorted((args.ndk / "toolchains/llvm/prebuilt").glob("*/bin"))
    if len(toolchains) != 1 or "30.0.16248370" not in (args.ndk / "source.properties").read_text():
        raise ValueError("Use the pinned Android NDK r30 (30.0.16248370)")
    clang = next(iter(toolchains[0].glob("clang.exe")), toolchains[0] / "clang")
    compiler = [str(clang), f"--target={arch}-linux-android29", "-O2", "-fPIE", "-pie", "-Wl,-z,max-page-size=16384",
                "-ffile-prefix-map=" + str(ROOT) + "=.", "-ffile-prefix-map=" + str(work) + "=."]
    subprocess.run(compiler + ["-I", str(include), str(PROJECT / "Native/worker.c"), "-L", str(native),
                               "-lpython3.14", "-o", str(native / "libmtdworker.so")], check=True)
    quickjs_sources = ["dtoa.c", "libregexp.c", "libunicode.c", "quickjs.c", "quickjs-libc.c",
                       "qjs.c", "gen/repl.c", "gen/standalone.c"]
    subprocess.run(compiler + ["-D_GNU_SOURCE", "-DQJS_BUILD_LIBC",
                               *(str(work / "qjs" / file) for file in quickjs_sources),
                               "-lm", "-ldl", "-o", str(native / "libmtdqjs.so")], check=True)
    archive = assets / "runtime.zip"
    pack_zip(payload, archive)
    components = [{"file": key, "uri": uri, "sha256": sha, "name": label, "version": version, "license": license_id}
                  for key, (uri, sha, label, version, license_id) in facts.items()]
    write_json(assets / "runtime.json", {
        "abi": args.abi, "minSdk": 29, "python": PYTHON, "ytDlp": YTDLP, "ejs": "0.9.0",
        "quickJs": "0.18.0", "ffmpeg": FFMPEG, "runtimeSha256": digest(archive),
        "catalogSha256": digest(assets / "android-options.json"),
        "native": {file.name: digest(file) for file in sorted(native.iterdir())}, "components": components,
    })
    def sbom_component(name, version, license_id, component_type="library", url=None, sha256=None):
        component = {"type": component_type, "name": name, "version": version}
        if license_id:
            component["licenses"] = [{"license": {"id": license_id}}]
        if url:
            component["externalReferences"] = [{"type": "distribution", "url": url}]
        if sha256:
            component["hashes"] = [{"alg": "SHA-256", "content": sha256}]
        return component

    derived = [
        sbom_component("Microsoft .NET CoreCLR", "11.0.0", "MIT"),
        sbom_component("Microsoft .NET for Android", "37.2.29", "MIT"),
        sbom_component("OpenSSL (CPython)", "3.5.10", "Apache-2.0", sha256=digest(native / "libcrypto_python.so")),
        sbom_component("SQLite (CPython)", "3.53.4", None, sha256=digest(native / "libsqlite3_python.so")),
        sbom_component("FFmpeg archive libc++_shared", "NDK r27d", "Apache-2.0", sha256=digest(native / "libc++_shared.so")),
        sbom_component("MTD native worker", "1.5.0-stage2c", "MIT", "application", sha256=digest(native / "libmtdworker.so")),
        sbom_component("MTD QuickJS-ng CLI build", "0.18.0", "MIT", "application", sha256=digest(native / "libmtdqjs.so")),
    ]
    ffmpeg_static = ("vorbis", "opus", "mp3lame", "aom", "dav1d", "vpx", "webp", "theora", "soxr", "zimg",
                     "twolame", "openjpeg", "openh264", "xml2", "svtav1", "fribidi", "freetype", "harfbuzz", "ass")
    for name in ffmpeg_static:
        component = {"type": "library", "name": name}
        component["properties"] = [{"name": "mtd:provenance", "value": "FFmpeg configure flag; archive does not give exact source version"}]
        derived.append(component)
    write_json(assets / "sbom.cdx.json", {
        "bomFormat": "CycloneDX", "specVersion": "1.6", "version": 1,
        "metadata": {"component": {"type": "application", "name": "ModernTubeDownloader Android Runtime PoC",
                                   "version": "1.5.0-stage2c"}},
        "components": [sbom_component(entry["name"], entry["version"], entry["license"],
                                    url=entry["uri"], sha256=entry["sha256"])
                       for entry in components] + derived,
    })
    print(assets / "runtime.json")


if __name__ == "__main__":
    main()
