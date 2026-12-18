"""Windows 3N. Serve generated media only, in a new disposable evidence directory."""
import argparse
import concurrent.futures
import hashlib
import http.server
import json
import mimetypes
import os
from pathlib import Path
import subprocess
import threading
import time

parser = argparse.ArgumentParser()
parser.add_argument("root", type=Path)
parser.add_argument("--serve", action="store_true")
parser.add_argument("--audio-only", action="store_true", help="Run the extra AAC priority and combined-source fallback cases")
parser.add_argument("--packaging", action="store_true", help="Compare the ten Windows 3N.1 packaging cases")
args = parser.parse_args()
root = args.root.resolve()
root.mkdir()
ffmpeg = os.environ["MTD_STAGE3A_FFMPEG"]
probe = os.environ["MTD_STAGE3A_FFPROBE"]
cases = {
    "mp3": "-f ba[acodec^=mp3]/ba/b -x --audio-format mp3",
    "aac": "-f ba[acodec^=aac]/ba[acodec^=mp4a.40.]/ba/b -x --audio-format aac",
    "mp4": "--merge-output-format mp4 --remux-video mp4 -S vcodec:h264,lang,quality,res,fps,hdr:12,acodec:aac",
    "mkv": "--merge-output-format mkv --remux-video mkv",
    "sleep": "--sleep-subtitles 5 --sleep-requests 0.75 --sleep-interval 10 --max-sleep-interval 20",
}


def run(command, **kwargs):
    return subprocess.run(command, check=True, timeout=60, capture_output=True, text=True,
                          encoding="utf-8", errors="replace", **kwargs).stdout


def generate(name, *options):
    run([ffmpeg, "-v", "error", "-f", "lavfi", "-i", *options, str(root / name)])


generate("avc.mp4", "testsrc2=size=160x90:rate=20:duration=1", "-c:v", "libx264")
generate("vp9.webm", "testsrc2=size=320x180:rate=20:duration=1", "-c:v", "libvpx-vp9")
for filename, codec in (("mpeg.mp3", "libmp3lame"), ("aac.m4a", "aac"), ("opus.webm", "libopus")):
    generate(filename, "sine=frequency=400:duration=1:sample_rate=48000", "-c:a", codec)
run([ffmpeg, "-v", "error", "-i", str(root / "avc.mp4"), "-i", str(root / "aac.m4a"),
     "-c", "copy", str(root / "clip.mp4")])
tracks = {
    "avc": ("video/mp4", "avc1.64000b", "avc.mp4", 180000, 'width="160" height="90"'),
    "vp9": ("video/webm", "vp9", "vp9.webm", 400000, 'width="320" height="180"'),
    "aac": ("audio/mp4", "mp4a.40.2", "aac.m4a", 90000, ""),
    "mpeg": ("audio/mpeg", "mp3", "mpeg.mp3", 64000, ""),
    "opus": ("audio/webm", "opus", "opus.webm", 128000, ""),
}
for page, keys in [("mix", tracks), ("fallback", ("vp9", "opus")), ("split", ("avc", "aac"))]:
    body = '<MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT1S"><Period duration="PT1S">'
    for key in keys:
        mime, codec, file, rate, size = tracks[key]
        body += (f'<AdaptationSet mimeType="{mime}"><Representation id="{key}" bandwidth="{rate}" '
                 f'codecs="{codec}" {size}><BaseURL>{file}</BaseURL></Representation></AdaptationSet>')
    (root / f"{page}.mpd").write_text(body + "</Period></MPD>")
# Offer the same AAC track twice with different codec labels and priority.
manifest = (root / "mix.mpd").read_text()
(root / "priority.mpd").write_text(manifest.replace("</Period>",
    '<AdaptationSet mimeType="audio/mp4"><Representation id="preferred" bandwidth="55000" codecs="aac">'
    '<BaseURL>aac.m4a</BaseURL></Representation></AdaptationSet></Period>'))
(root / "en.vtt").write_text("WEBVTT\n\n00:00:00.000 --> 00:00:00.900\nFixture\n")
# The generic direct extractor does not report dimensions or codecs for a bare URL.
(root / "combined.html").write_text('<html><title>Clip</title><video><source src="clip.mp4" '
                                    'width="160" height="90" type="video/mp4"></video></html>')
(root / "timing.html").write_text('<html><title>Timing</title><video><source src="split.mpd" type="application/dash+xml">'
                                  '<source src="clip.mp4" type="video/mp4"><track kind="subtitles" srclang="en" src="en.vtt"></video></html>')
files = {p.name: p.read_bytes() for p in root.iterdir()}
events = []
lock = threading.Lock()


class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        name = self.path.rsplit("/", 1)[-1]
        if args.serve and name in ("redirect.mp4", "missing.mp4"):
            status = 302 if name == "redirect.mp4" else 404
            with lock, (root / "status.jsonl").open("a") as log:
                print(json.dumps([self.path, status]), file=log)
            self.send_response(status)
            if status == 302:
                self.send_header("Location", "clip.mp4")
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        if name not in files:
            return self.send_error(404)
        with lock:
            event = [self.path, round(time.monotonic(), 4)]
            changed = name == "switch.mp4" and any(path == self.path for path, _ in events)
            events.append(event)
            with (root / "server.jsonl").open("a") as log:
                print(json.dumps(event), file=log)
        if name == "slow.mp4":
            time.sleep(2)
        body = files["combined.html" if changed else name]
        self.send_response(200)
        mime = {"mpd": "application/dash+xml", "m4a": "audio/mp4"}.get(name.split(".")[-1])
        if changed:
            mime = "text/html"
        self.send_header("Content-Type", mime or mimetypes.guess_type(name)[0] or "application/octet-stream")
        self.send_header("Content-Length", str(len(body)))
        try:
            self.end_headers()
        except ConnectionError:
            if name == "slow.mp4":
                return
            raise
        if self.command == "GET":
            try:
                self.wfile.write(body)
            except ConnectionError:
                if name == "slow.mp4":
                    return
                raise
            if name == "timing.html":
                self.wfile.flush()
                with lock, (root / "sent.jsonl").open("a") as log:
                    print(json.dumps([self.path, time.monotonic()]), file=log)
        with lock, (root / "bytes.jsonl").open("a") as log:
            print(json.dumps([self.path, self.command, len(body) if self.command == "GET" else 0]), file=log)

    do_HEAD = do_GET


def inspect(path):
    data = json.loads(run([probe, "-v", "error", "-show_entries",
                           "stream=codec_name,codec_type:format=format_name,duration", "-of", "json", str(path)]))
    data["hash"] = hashlib.sha256(path.read_bytes()).hexdigest()
    data["payloads"] = run([ffmpeg, "-v", "error", "-i", str(path), "-map", "0", "-c", "copy",
                            "-f", "streamhash", "-hash", "sha256", "-"]).splitlines()
    return data


def qualify(tool):
    exe = os.environ["MTD_STAGE3D_" + tool]
    expected, digest = {
        "OLD": ("2026.12.06", "ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5"),
        "NEW": ("2026.12.12", "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6"),
    }[tool]
    if hashlib.sha256(Path(exe).read_bytes()).hexdigest() != digest:
        raise ValueError("Unexpected executable")
    version = run([exe, "--ignore-config", "--version"]).strip()
    if version != expected:
        raise ValueError(version)
    matrix = {}
    folder = root / version
    folder.mkdir()
    env = dict(os.environ, USERPROFILE=str(folder), HOME=str(folder), APPDATA=str(folder),
               LOCALAPPDATA=str(folder), XDG_CACHE_HOME=str(folder))
    variants = [(key, key, "timing.html" if key == "sleep" else "mix.mpd") for key in cases]
    variants += [(key + "-fallback", key, "fallback.mpd") for key in ("mp3", "aac", "mp4")]
    variants += [("remux", "mkv", "clip.mp4"), ("split", "mkv", "split.mpd"),
                 ("forward", "mp4 mkv", "mix.mpd"), ("reverse", "mkv mp4", "mix.mpd"),
                 ("audio1", "aac mp3", "mix.mpd"), ("audio2", "mp3 aac", "mix.mpd"),
                 ("repeat", "mp4 mp4", "mix.mpd"), ("paced", "mp4 sleep", "timing.html"),
                 ("before", "res mp4", "mix.mpd"), ("after", "mp4 res", "mix.mpd"),
                 ("override1", "mp4 remux", "mix.mpd"), ("override2", "remux mp4", "mix.mpd")]
    extra = [("priority", "aac", "priority.mpd"), ("combined-mp3", "mp3", "clip.mp4"),
             ("combined-aac", "aac", "clip.mp4")]
    variants = extra if args.audio_only else variants + extra
    if args.packaging:
        variants = [("combined", "aac", "clip.mp4"), ("manual", "manual-aac", "clip.mp4"),
                    ("container", "manual-m4a", "clip.mp4"), ("track", "aac", "split.mpd"),
                    ("convert", "aac", "fallback.mpd"), ("fallback", "mp4", "fallback.mpd"),
                    ("mp4", "mp4", "mix.mpd"), ("mkv", "mkv", "mix.mpd"),
                    ("forward", "mp4 mkv", "mix.mpd"), ("reverse", "mkv mp4", "mix.mpd")]
    for case, preset, page in variants:
        for syntax in (("native",) if args.packaging else ("short", "long", "explicit")):
            key = case + "-" + syntax
            dest = folder / key
            dest.mkdir()
            prefix = f"/{version}/{key}/"
            options = []
            for part in preset.split():
                if part.startswith("manual-"):
                    options.extend(["-f", "b", "-x", "--audio-format", part.split("-")[1]])
                elif part in ("res", "remux"):
                    options.extend(["-S", "res"] if part == "res" else ["--remux-video", "mkv"])
                else:
                    options.extend(cases[part].split() if syntax == "explicit" else
                                   ["-t" if syntax in ("short", "native") else "--preset-alias", part])
            if case == "sleep":
                options.extend(["--write-subs", "-f", "b"])
            if case == "paced":
                options.append("--simulate")
            argv = [exe, "--ignore-config", "--no-cache-dir", "--no-plugin-dirs", "--no-js-runtimes",
                    "--no-remote-components", "--ffmpeg-location", str(Path(ffmpeg).parent), "-v", "--encoding", "utf-8",
                    "--no-simulate", "--print", "format_id", "-o", "result.%(ext)s", *options, "--", origin + prefix + page]
            proc = subprocess.run(argv, capture_output=True, timeout=70, encoding="utf-8", errors="replace", cwd=dest, env=env)
            requests = [(url[len(prefix):], stamp) for url, stamp in events if url.startswith(prefix)]
            record = dict(code=proc.returncode, selected=proc.stdout.strip(), requests=requests,
                          trace=[line for line in proc.stderr.splitlines() if any(s in line for s in
                                 ("ERROR", "Sleeping", "Sort order", "Sort order given", "Formats sorted", "Remux", "ExtractAudio",
                                  "ffmpeg command line"))],
                          output={f.name: inspect(f) for f in dest.glob("result.*") if f.suffix != ".vtt" and not proc.returncode})
            matrix[key] = record
            (folder / "matrix.json").write_text(json.dumps(matrix, indent=2))
            if proc.returncode:
                raise RuntimeError((key, proc.stderr[-1000:]))
        def shape(entry):
            return (entry["selected"], [name for name, _ in entry["requests"]],
                    [(name, item["streams"], item["format"]) for name, item in entry["output"].items()])
        for syntax in (() if args.packaging else ("short", "long")):
            if shape(matrix[case + "-" + syntax]) != shape(record):
                raise ValueError(f"{version} {case} {syntax} differs from explicit expansion")
        print(version, case, record["selected"], requests, flush=True)


server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
origin = f"http://127.0.0.1:{server.server_port}"
threading.Thread(target=server.serve_forever, daemon=True).start()
(root / "originals.json").write_text(json.dumps({name: inspect(root / name) for name in files
                                                if name.endswith((".mp4", ".mp3", ".webm", ".m4a"))}, indent=2))
if args.serve:
    files.update({"slow.mp4": files["clip.mp4"], "broken.mp4": files["clip.mp4"][:2048],
                  "error.mp4": b"<html><title>Error</title></html>", "sound.mp4": files["aac.m4a"],
                  "switch.mp4": files["clip.mp4"]})
(root / "origin.txt").write_text(origin)
if args.serve:
    deadline = time.monotonic() + 1800
    while time.monotonic() < deadline and not (root / "stop").exists():
        time.sleep(0.5)
else:
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        list(pool.map(qualify, ("OLD", "NEW")))
server.shutdown()
