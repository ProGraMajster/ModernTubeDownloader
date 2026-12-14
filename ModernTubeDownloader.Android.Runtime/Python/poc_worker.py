"""Embedded worker protocol shared by the Android applications."""
from contextlib import contextmanager, redirect_stdout
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import json
import math
import os
from pathlib import Path
import re
import resource
import subprocess
import sys
import threading
import time
from urllib.parse import urlsplit


ROOT, NATIVE, WORK = map(Path, sys.argv[1:])
PROTOCOL = sys.stdout
LIMIT = 2 * 1024 * 1024
SAFE_FAILURES = {
    "https-source-required", "missing-media-stream", "probe-output-limit", "protocol-frame-limit",
    "single-output-required", "single-video-required", "tool-version-unavailable", "unicode-roundtrip",
    "ejs-challenge-output", "ejs-provider-unavailable", "https-response", "unsupported-operation",
}
FFMPEG = NATIVE / "libffmpeg.so"
FFPROBE = NATIVE / "libffprobe.so"
QJS = NATIVE / "libmtdqjs.so"
FORMAT_FIELDS = ("format_id", "format", "ext", "width", "height", "resolution", "fps", "vcodec", "acodec",
                 "tbr", "vbr", "abr", "asr", "audio_channels", "dynamic_range", "protocol", "filesize",
                 "filesize_approx", "quality", "format_note", "has_drm")


def emit(event, **details):
    line = json.dumps({"event": event, **details}, ensure_ascii=False, allow_nan=False, separators=(",", ":"))
    if len(line.encode("utf-8")) > LIMIT:
        raise ValueError("protocol-frame-limit")
    PROTOCOL.write(line + "\n")
    PROTOCOL.flush()


def memory():
    fields = {"rusagePeakRssKiB": resource.getrusage(resource.RUSAGE_SELF).ru_maxrss}
    try:
        for line in Path("/proc/self/status").read_text().splitlines():
            if line.startswith("VmHWM:"):
                fields["vmHwmKiB"] = int(line.split()[1])
            if line.startswith("VmRSS:"):
                fields["vmRssKiB"] = int(line.split()[1])
    except OSError:
        pass
    try:
        for line in Path("/proc/self/smaps_rollup").read_text().splitlines():
            if line.startswith("Pss:"):
                fields["pssKiB"] = int(line.split()[1])
                break
    except OSError:
        pass
    return fields


class Log:
    def __init__(self):
        self.quickjs_requested = False
        self.packaged_scripts = set()

    def debug(self, message):
        # yt-dlp forwards provider info and verbose trace through YoutubeDL's debug logger.
        if message == "[youtube] [jsc:quickjs] Solving JS challenges using quickjs":
            self.quickjs_requested = True
            emit("diagnostic", code="ejs-challenge-requested")
        elif script := re.fullmatch(
            r"\[debug\] \[youtube\] \[jsc:quickjs\] Using challenge solver (core|lib) script v[0-9.]+"
            r" \(source: python package, variant: minified\)", message
        ):
            name = script[1]
            self.packaged_scripts.add(name)
            emit("diagnostic", code=f"ejs-{name}-from-package")
        elif self.quickjs_requested and self.packaged_scripts == {"core", "lib"}:
            result = re.fullmatch(r"\[debug\] \[youtube\] \[jsc\] TRACE: Solved all ([1-9][0-9]{0,5}) requested JS Challenges", message)
            if result:
                emit("diagnostic", code="ejs-live-solved", solvedChallenges=int(result[1]))

    def trace(self, message):
        pass

    def info(self, message):
        self.debug(message)

    def warning(self, message):
        emit("diagnostic", code="upstream-warning")

    def error(self, message):
        emit("diagnostic", code="upstream-error")


class Fixture(SimpleHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def do_GET(self):
        if self.path == "/delayed.html":
            time.sleep(48)
            self.path = "/fixture.html"
        if self.path == "/slow.mp4":
            self.send_response(200)
            self.send_header("Content-Type", "video/mp4")
            self.send_header("Content-Length", str(128 * 1024 * 1024))
            self.end_headers()
            try:
                for _ in range(2048):
                    self.wfile.write(bytes(65536))
                    time.sleep(0.06)
            except (BrokenPipeError, ConnectionResetError):
                pass
            return
        super().do_GET()

    def copyfile(self, source, outputfile):
        if not self.server.pace_media or not self.path.endswith((".m4s", ".ts")):
            return super().copyfile(source, outputfile)
        try:
            while chunk := source.read(256):
                outputfile.write(chunk)
                outputfile.flush()
                time.sleep(0.20)
        except (BrokenPipeError, ConnectionResetError):
            pass


@contextmanager
def fixture(pace_media=False):
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(Fixture, directory=ROOT / "fixture")) as server:
        server.pace_media = pace_media
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            yield f"http://127.0.0.1:{server.server_port}"
        finally:
            server.shutdown()
            thread.join()


def probe(path):
    command = [str(FFPROBE), "-v", "error", "-show_streams", "-show_format", "-of", "json", str(path)]
    result = subprocess.run(command, capture_output=True, check=True, timeout=15)
    if len(result.stdout) > LIMIT:
        raise ValueError("probe-output-limit")
    data = json.loads(result.stdout)
    return {"container": data.get("format", {}).get("format_name"),
            "duration": data.get("format", {}).get("duration"),
            "streams": [{"type": row.get("codec_type"), "codec": row.get("codec_name")}
                        for row in data.get("streams", [])]}


def project(info):
    kept = {key: info[key] for key in ("id", "title", "duration", "uploader", "channel", "thumbnail", "extractor", "extractor_key",
                                      "is_live", "was_live", "live_status", "availability") if key in info}
    thumbnail = kept.get("thumbnail")
    if not isinstance(thumbnail, str) or len(thumbnail) > 4096 or not thumbnail.startswith("https://"):
        kept.pop("thumbnail", None)
    kept["formats"] = [{key: entry[key] for key in FORMAT_FIELDS if key in entry}
                       for entry in info.get("formats", [])[:500]]
    for kind in ("subtitles", "automatic_captions"):
        kept[kind] = {language: [{"ext": track.get("ext")} for track in tracks[:20]]
                      for language, tracks in list(info.get(kind, {}).items())[:150]}
    return kept


def tick():
    last = -1.0

    def update(status):
        nonlocal last
        now = time.monotonic()
        state = status.get("status")
        if state != "downloading" or now - last >= 0.25:
            last = now
            emit("progress", state=state, downloaded=finite(status.get("downloaded_bytes")), speed=finite(status.get("speed")),
                 total=finite(status.get("total_bytes") or status.get("total_bytes_estimate")), eta=finite(status.get("eta")))

    return update


def processing():
    last = None

    def update(status):
        nonlocal last
        if status["status"] != "started":
            return
        stage = {"Merger": "merging", "ExtractAudio": "converting", "VideoRemuxer": "converting",
                 "SubtitlesConvertor": "converting", "EmbedSubtitle": "converting"}.get(
                     status.get("postprocessor"), "processing")
        if last != stage:
            emit("phase", name=stage)
            last = stage

    return update


def finite(value):
    return value if isinstance(value, (int, float)) and math.isfinite(value) else None


def arguments(options, address, delayed=False):
    return [
        "--ignore-config", "--no-plugin-dirs", "--no-cache-dir", "--no-playlist",
        "--no-js-runtimes", "--js-runtimes", f"quickjs:{QJS}", "--ffmpeg-location", str(FFMPEG),
        "--socket-timeout", "65" if delayed else "18", "--retries", "0", "--fragment-retries", "0",
        "--quiet", "--no-color", "-o", str(WORK / "media.%(ext)s"),
        *options, "--", address,
    ]


def run_media(request, address):
    import yt_dlp

    parsed = yt_dlp.parse_options(arguments(request.get("options", []), address, request.get("fixture") == "delayed"))
    parsed.ydl_opts.update(logger=Log(), progress_hooks=[tick()], postprocessor_hooks=[processing()],
                           remote_components=set(), ignoreerrors=False)
    host = urlsplit(address).hostname or ""
    if host in {"youtu.be", "youtube.com", "youtube-nocookie.com"} or host.endswith((".youtube.com", ".youtube-nocookie.com")):
        parsed.ydl_opts.update(verbose=True, extractor_args={"youtube": {"jsc_trace": ["true"]}})
    with yt_dlp.YoutubeDL(parsed.ydl_opts) as downloader:
        info = downloader.extract_info(address, download=request["operation"] == "download")
    if not info or info.get("_type") in {"playlist", "multi_video"}:
        raise ValueError("single-video-required")
    if request["operation"] == "analyze":
        emit("metadata", data=project(info))
        return
    emit("phase", name="verifying")
    files = [path for path in WORK.glob("media.*") if path.suffix in {".mp4", ".mkv", ".m4a", ".webm", ".opus", ".mp3"}]
    if len(files) != 1 or files[0].stat().st_size == 0:
        raise ValueError("single-output-required")
    subtitles = sorted(path.name for path in WORK.glob("media.*.srt"))
    checked = probe(files[0])
    if not any(row["type"] in {"audio", "video"} for row in checked["streams"]):
        raise ValueError("missing-media-stream")
    emit("artifact", name=files[0].name, bytes=files[0].stat().st_size, probe=checked, subtitles=subtitles)


def checked_version(program, option):
    result = subprocess.run([str(program), option], capture_output=True, check=False, timeout=10)
    output = (result.stdout + result.stderr).decode("utf-8", errors="replace")
    if program == QJS:
        match = re.search(r"QuickJS(?:-ng|-NG)?\s+version\s+(\d+\.\d+\.\d+)", output, re.I)
        if not match:
            match = re.search(r"QuickJS(?:-ng|-NG)?\s+(\d+\.\d+\.\d+)", output, re.I)
    else:
        match = re.search(r"(?:ffmpeg|ffprobe) version (\S+)", output)
    if not match:
        raise ValueError("tool-version-unavailable")
    return match.group(1)


def check_ejs():
    from yt_dlp import YoutubeDL
    from yt_dlp.extractor.youtube import YoutubeIE
    from yt_dlp.extractor.youtube.jsc._builtin.quickjs import QuickJSJCP
    from yt_dlp.extractor.youtube.jsc.provider import JsChallengeRequest, JsChallengeType, SigChallengeInput

    # Original deterministic preprocessed player. The production provider still verifies
    # its bundled script hashes and invokes the packaged QuickJS process.
    player = "_result.sig = text => Array.from(text).reverse().join('') + '-mtd';"
    settings = {"quiet": True, "logger": Log(), "cachedir": False, "remote_components": set(),
                "js_runtimes": {"quickjs": {"path": str(QJS)}}}
    with YoutubeDL(settings) as downloader:
        provider = QuickJSJCP(YoutubeIE(downloader), Log(), {})
        if not provider.is_available():
            raise ValueError("ejs-provider-unavailable")
        request = JsChallengeRequest(JsChallengeType.SIG, SigChallengeInput("fixture", ["gęślą"]))
        source = provider._construct_stdin(player, True, [request])
        result = json.loads(provider._run_js_runtime(source))
        if result["responses"][0]["data"]["gęślą"] != "ąlśęg-mtd":
            raise ValueError("ejs-challenge-output")
        emit("diagnostic", code="ejs-challenge-verified")


def readiness():
    imported = time.monotonic()
    import certifi
    import sqlite3
    import ssl
    import yt_dlp_ejs
    from yt_dlp.version import __version__

    imports_ms = round((time.monotonic() - imported) * 1000)
    ssl.create_default_context(cafile=certifi.where())
    with sqlite3.connect(":memory:") as connection:
        if connection.execute("select ?", ("gęślą",)).fetchone() != ("gęślą",):
            raise ValueError("unicode-roundtrip")
    emit("versions", python=sys.version.split()[0], ytDlp=__version__, ejs=yt_dlp_ejs.version,
         ffmpeg=checked_version(FFMPEG, "-version"), ffprobe=checked_version(FFPROBE, "-version"),
         quickJs=checked_version(QJS, "--help"), ssl=ssl.OPENSSL_VERSION, sqlite=sqlite3.sqlite_version,
         pageSize=os.sysconf("SC_PAGE_SIZE"), importsMs=imports_ms)
    check_ejs()


def https_check():
    import certifi
    import ssl
    from urllib.request import urlopen

    context = ssl.create_default_context(cafile=certifi.where())
    with urlopen("https://www.python.org/robots.txt", context=context, timeout=12) as result:
        if result.status != 200 or not result.read(1024):
            raise OSError("https-response")
    emit("diagnostic", code="tls-peer-verified")


def failure_code(error):
    message = str(error)
    if message in SAFE_FAILURES:
        return message
    if status := re.search(r"\bHTTP Error ([1-5][0-9]{2})\b", message):
        return f"http-{status[1]}"
    if "CERTIFICATE_VERIFY_FAILED" in message:
        return "tls-verification"
    if "timed out" in message.lower():
        return "network-timeout"
    return type(error).__name__


def lifecycle_fixture(mode):
    if mode == "wait":
        time.sleep(20)
        return
    if mode != "ffmpeg":
        raise ValueError("unsupported-operation")
    source = ROOT / "fixture" / "combined0.ts"
    command = [str(FFMPEG), "-nostdin", "-v", "error", "-re", "-stream_loop", "-1", "-i", str(source),
               "-t", "48", "-vn", "-f", "null", "-"]
    with subprocess.Popen(command, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as child:
        emit("fixture-ffmpeg", pid=child.pid, pgid=os.getpgid(child.pid))
        try:
            status = child.wait(timeout=70)
        except subprocess.TimeoutExpired:
            child.kill()
            child.wait()
            raise
        if status != 0:
            raise subprocess.CalledProcessError(status, command)


def main():
    started = time.monotonic()
    request = json.loads(sys.stdin.readline(131072))
    try:
        with Path(os.devnull).open("w") as silence, redirect_stdout(silence):
            operation = request["operation"]
            if operation == "readiness":
                readiness()
            elif operation == "https":
                https_check()
            elif operation == "lifecycle":
                lifecycle_fixture(request.get("fixture"))
            elif operation in {"analyze", "download"}:
                mode = request.get("fixture")
                fixture_routes = {"media": "/fixture.html", "media-slow": "/fixture.html",
                                  "slow": "/slow.mp4", "combined": "/combined-master.m3u8",
                                  "delayed": "/delayed.html"}
                if mode in fixture_routes:
                    with fixture(pace_media=(mode == "media-slow" and operation == "download")) as base:
                        run_media(request, base + fixture_routes[mode])
                else:
                    address = request["url"]
                    parsed = urlsplit(address)
                    if parsed.scheme != "https" or not parsed.hostname or parsed.username or parsed.password:
                        raise ValueError("https-source-required")
                    run_media(request, address)
            else:
                raise ValueError("unsupported-operation")
        emit("completed", durationMs=round((time.monotonic() - started) * 1000), **memory())
    except Exception as error:
        emit("failed", code=failure_code(error))
