"""Verify a local SIG vector against the EJS bytes bundled with reviewed Windows tools."""

import hashlib
import json
import os
from pathlib import Path
import struct
import sys
import zlib


WINDOWS_DIGESTS = {
    "2026.12.06": "ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5",
    "2026.12.12": "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6",
}


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def windows_script_digests(data):
    """Read the EJS resource hashes from the verified PyInstaller CArchive."""
    cookie = struct.Struct("!8sIIII64s")
    cookie_offset = data.rindex(b"MEI\x0c\x0b\x0a\x0b\x0e")
    _, archive_length, toc_offset, toc_length, _, _ = cookie.unpack_from(data, cookie_offset)
    start = cookie_offset + cookie.size - archive_length
    cursor = start + toc_offset
    end = cursor + toc_length
    header = struct.Struct("!IIIIBc")
    while cursor < end:
        length, offset, packed, unpacked, compressed, _ = header.unpack_from(data, cursor)
        if length < header.size or cursor + length > end:
            raise ValueError("Invalid archive entry length")
        name = data[cursor + header.size:cursor + length].split(b"\0", 1)[0].decode().replace("\\", "/")
        if name.startswith("yt_dlp_ejs/") and name.endswith(".js"):
            payload = data[start + offset:start + offset + packed]
            content = zlib.decompress(payload) if compressed else payload
            if len(content) != unpacked:
                raise ValueError(f"Incorrect resource length for {name}")
            yield sha256(content)
        cursor += length


def main(release, binary, deno):
    version = release.name
    executable = binary.read_bytes()
    zipimport = release / "yt-dlp.zip"
    manifest = set((release / "SHA2-256SUMS").read_text(encoding="utf-8").splitlines())
    windows_digest = WINDOWS_DIGESTS[version]
    if sha256(executable) != windows_digest or f"{windows_digest}  yt-dlp.exe" not in manifest:
        raise ValueError("The Windows tool does not match the reviewed release")
    if f"{sha256(zipimport.read_bytes())}  yt-dlp" not in manifest:
        raise ValueError("The zipimport does not match the release manifest")
    sys.path.insert(0, str(zipimport))
    os.environ["DENO_DIR"] = str(release / "deno-cache")

    from yt_dlp import YoutubeDL
    from yt_dlp.extractor.youtube import YoutubeIE
    from yt_dlp.extractor.youtube.jsc._builtin.deno import DenoJCP
    from yt_dlp.extractor.youtube.jsc.provider import JsChallengeRequest, JsChallengeType, SigChallengeInput
    from yt_dlp.version import __version__
    import yt_dlp_ejs

    class Log:
        def debug(self, line):
            print(line)

        info = warning = error = debug

    if __version__ != version:
        raise ValueError("Unexpected zipimport version")
    settings = {"quiet": True, "verbose": True, "logger": Log(), "cachedir": False, "remote_components": set(),
                "js_runtimes": {"deno": {"path": str(deno)}}}
    with YoutubeDL(settings) as downloader:
        provider = DenoJCP(YoutubeIE(downloader), Log(), {})
        if not provider.is_available():
            raise RuntimeError("The Deno EJS provider is unavailable")
        request = JsChallengeRequest(JsChallengeType.SIG, SigChallengeInput("fixture", ["gęślą"]))
        player = "_result.sig = text => Array.from(text).reverse().join('') + '-mtd';"
        source = provider._construct_stdin(player, True, [request])
        answers = json.loads(provider._run_js_runtime(source))["responses"][0]["data"]
        if answers.get("gęślą") != "ąlśęg-mtd":
            raise ValueError("Unexpected signature vector result")
        selected = {"core": sha256(provider._core_script.code.encode()),
                    "library": sha256(provider._lib_script.code.encode())}
        if not set(selected.values()) <= set(windows_script_digests(executable)):
            raise ValueError("The selected solver scripts differ from the Windows bundle")
        print(json.dumps({"ytDlp": version, "ejs": yt_dlp_ejs.version, "solver": "deno", "case": "preprocessed local SIG",
                          "equalWindowsBundleScripts": selected, "response": answers}))


if __name__ == "__main__":
    if len(sys.argv) != 4:
        raise SystemExit("Usage: Test-YtDlpBundledEjs.py RELEASE_FIXTURE_DIRECTORY WINDOWS_YTDLP_EXE DENO_EXE")
    main(*(Path(argument).resolve(strict=True) for argument in sys.argv[1:]))
