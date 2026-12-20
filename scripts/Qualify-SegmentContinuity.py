"""Windows 3R.2 synthetic loopback origin, CLI characterization and stream checks."""
import array
import concurrent.futures
import hashlib
import http.server
import json
import math
import os
from pathlib import Path
import re
import subprocess
import sys
import threading
import time
from urllib.parse import urlsplit
import uuid

root = Path(sys.argv[2]).resolve()
ffmpeg = os.environ["MTD_STAGE3A_FFMPEG"]
ffprobe = os.environ["MTD_STAGE3A_FFPROBE"]


def sha(data):
    return hashlib.sha256(data).hexdigest()


def encode(folder, args, data=None):
    subprocess.run([ffmpeg, "-nostdin", "-v", "error", *args], cwd=folder, input=data, check=True, timeout=30)


def generate():
    root.mkdir()
    frame = lambda x: bytes([x]) * 15360 + bytes([128]) * 7680
    for name in ("A", "B", "scene"):
        folder = root / name
        folder.mkdir()
        def mark(t):
            return name == "B" or name == "scene" and t >= 2
        video = b"".join(frame(216 if mark(i / 25) else 40) for i in range(100))
        audio = array.array("h", (round(15000 * math.sin(2 * math.pi * (880 if mark(i / 48000) else 440)
                                                    * i / 48000)) for i in range(192000)))
        (folder / "tone.pcm").write_bytes(audio.tobytes())
        encode(folder, ["-f", "rawvideo", "-s", "160x96", "-pix_fmt", "yuv420p", "-r", "25", "-i", "pipe:0",
                        "-f", "s16le", "-ar", "48000", "-ac", "1", "-i", "tone.pcm", "-c:v", "libx264",
                        "-qp", "0", "-g", "25", "-keyint_min", "25", "-sc_threshold", "0", "-bf", "0",
                        "-threads", "1", "-c:a", "aac", "-b:a", "64k", "pair.mp4"], video)
        common = ["-i", "pair.mp4", "-c", "copy"]
        hls = [*common, "-f", "hls", "-hls_time", "1", "-hls_playlist_type", "vod"]
        encode(folder, [*hls, "-hls_segment_filename", "s%d.ts", "ts.m3u8"])
        encode(folder, [*hls, "-hls_segment_type", "fmp4", "-hls_fmp4_init_filename", "init.mp4",
                        "-hls_segment_filename", "f%d.m4s", "map.m3u8"])
        encode(folder, [*common, "-f", "dash", "-seg_duration", "1", "-use_timeline", "1", "-use_template", "1",
                        "-init_seg_name", "start$RepresentationID$.mp4", "-media_seg_name",
                        "r$RepresentationID$-$Number$.m4s", "index.mpd"])
        for ext, flag in [("mp4", "-an"), ("m4a", "-vn")]:
            encode(folder, [*common, flag, "track." + ext])
        assert len(list(folder.glob("s*.ts"))) == len(list(folder.glob("f*.m4s"))) == 4
    # MPEG-TS null packets keep every range exactly equal in length across all encodes.
    folders = [root / n for n in ("A", "B", "scene")]
    lengths = [max((folder / f"s{i}.ts").stat().st_size for folder in folders) for i in range(4)]
    for folder in folders:
        body = bytearray()
        rows = ["#EXTM3U", "#EXT-X-VERSION:4", "#EXT-X-TARGETDURATION:1", "#EXT-X-PLAYLIST-TYPE:VOD",
                "#EXT-X-MEDIA-SEQUENCE:0"]
        for i, size in enumerate(lengths):
            path = folder / f"s{i}.ts"
            data = path.read_bytes()
            assert size % 188 == len(data) % 188 == 0
            data += (b"\x47\x1f\xff\x10" + b"\xff" * 184) * ((size - len(data)) // 188)
            path.write_bytes(data)
            offset = f"@{len(body)}" if i % 2 == 0 else ""
            rows.extend(["#EXTINF:1.0,", f"#EXT-X-BYTERANGE:{size}{offset}", "single.ts"])
            body += data
        (folder / "single.ts").write_bytes(body)
        (folder / "ranges.m3u8").write_text("\n".join(rows + ["#EXT-X-ENDLIST", ""]), encoding="ascii")
        text = (folder / "ts.m3u8").read_text()
        split = text.index("#EXTINF", text.index("s1.ts"))
        (folder / "disc.m3u8").write_text(text[:split] + "#EXT-X-DISCONTINUITY\n" + text[split:])
        for variant in ["ranges", "ts", "map", "disc"]:
            (folder / (variant + "-master.m3u8")).write_text('#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=200000,'
                'RESOLUTION=160x96,CODECS="avc1.f4000b,mp4a.40.2"\n' + variant + ".m3u8\n")
        mpd = (folder / "index.mpd").read_text()
        period = re.search('<Period .*?</Period>', mpd, re.S)[0]
        part = re.sub(r'<SegmentTimeline>.*?</SegmentTimeline>',
                      '<SegmentTimeline><S t="0" d="12800" r="1"/></SegmentTimeline>', period, flags=re.S)
        part = part.split('<AdaptationSet id="1"')[0].rstrip() + "\n</Period>"
        second = part.replace('<Period id="0" start="PT0.0S"', '<Period id="1" start="PT2.0S"').replace(
            'startNumber="1"', 'presentationTimeOffset="25600" startNumber="3"').replace('t="0" d=', 't="25600" d=')
        (folder / "periods.mpd").write_text(mpd.replace(period, part + second))
        (folder / "single.mpd").write_text(mpd.replace(period, period.split('<AdaptationSet id="1"')[0].split(
            '<SegmentTemplate')[0] + '<BaseURL>track.mp4</BaseURL><SegmentList duration="1">' +
            ''.join(f'<SegmentURL mediaRange="{i * 100}-{i * 100 + 99}"/>' for i in range(4)) +
            '</SegmentList></Representation></AdaptationSet></Period>'))
    index = {x.name: {p.name: [p.stat().st_size, sha(p.read_bytes())] for p in x.iterdir()} for x in folders}
    (root / "hashes.json").write_text(json.dumps(index, indent=2))
    print("ranges", lengths, sum(lengths))
    for file in sorted(index["A"]):
        print(file, *[index[name][file][0] for name in index], "equal", len({index[n][file][1] for n in index}) == 1)


lock = threading.Condition()
orders = {}
seen = {}


def part(name, start, lengths):
    if name == "single.ts":
        return next((i + 1 for i in range(4) if sum(lengths[:i]) == start), 0)
    if m := re.fullmatch(r"[sf](\d)\.(ts|m4s)", name):
        return int(m[1]) + 1
    if m := re.fullmatch(r"r\d-(\d)\.m4s", name):
        return int(m[1])
    return 0


def record(folder, **event):
    with lock:
        with (folder / "events.jsonl").open("a") as out:
            print(json.dumps(event), file=out)


class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        path = urlsplit(self.path).path
        if not re.fullmatch(r"/[0-9a-f]{32}/[a-zA-Z0-9.-]+", path):
            return self.send_error(404)
        key, name = path.split("/")[1:]
        folder = root / key
        if not folder.is_dir() or ".." in name:
            return self.send_error(404)
        code, phase = (folder / "phase").read_text().split()
        with lock:
            index = seen.get(key, 0) + 1
            seen[key] = index
        label = "B" if phase.startswith("retry") else "scene" if code in ("scene", "disc", "periods") else "A"
        lengths = [assets["A"][f"s{i}.ts"][0] for i in range(4)]
        request = self.headers.get("Range", "")
        cond = self.headers.get("If-Range", "")
        start, end = 0, None
        if request:
            matched = re.fullmatch(r"bytes=(\d+)-(\d*)", request)
            start, end = int(matched[1]), int(matched[2]) if matched[2] else None
        n = part(name, start, lengths)
        if phase.startswith("run"):
            if code in ("switch", "reverse", "mix", "weak", "missing") and n > 2:
                label = "B"
            if code == "audio" and name.startswith("r1-") and n > 2:
                label = "B"
            if code == "init" and name in ("init.mp4", "start1.mp4"):
                label = "B"
            if code == "replace" or code == "during" and (folder / "flipped").exists():
                label = "B"
        if name not in assets["A"]:
            return self.send_error(404)
        data = (root / label / name).read_bytes()
        manifest = name.endswith((".m3u8", ".mpd"))
        if code == "during" and n == 2:
            (folder / "flipped").touch()
        if name == "index.mpd" and code == "duplicate":
            data = re.sub(b'<SegmentTemplate.*?</SegmentTemplate>', b'<SegmentList timescale="1" duration="1">'
                     b'<Initialization sourceURL="start0.mp4"/>' +
                     b''.join(f'<SegmentURL media="r0-{i}.m4s"/>'.encode() for i in [1,2,2,4]) + b'</SegmentList>',
                          data, count=1, flags=re.S)
        if code in ("replace", "during") and label == "B" and manifest:
            data = data.replace(b'#EXTM3U', b'#EXTM3U\n#edition-b').replace(b'bandwidth="5282"', b'bandwidth="5300"')
        digest = sha(data)
        tag = '"' + digest[:16] + '"'
        if code == "missing":
            tag = ""
        elif code == "weak":
            tag = 'W/' + tag
        size = len(data)
        end = min(size - 1, end) if end is not None else size - 1
        status = 200
        total = size
        if request and (not cond or cond == tag) and not (n == 3 and code == "full"):
            status = 206
            if n == 3:
                if code == "start":
                    start += 1
                if code == "end":
                    end -= 1
                if code == "total":
                    total += 188
                if code == "416":
                    status = 416
            if start >= size:
                status = 416
        else:
            start, end = 0, size - 1
        if n and code == "absent" + str(n) and phase.startswith("run"):
            status = 404
        payload = data[start:end + 1] if status < 400 else b""
        declared = len(payload)
        if n and phase.startswith("run") and (code == "short" + str(n) or code == "short" and n == 3):
            payload = payload[:declared // 2]
        actual = f"bytes {start}-{end}/{total}" if status == 206 else f"bytes */{total}" if status == 416 else ""
        event = dict(seq=index, phase=phase, file=name, segment=n, source=label, requested=request,
                     conditional=bool(cond), status=status, returned=actual, tag=tag, declared=declared,
                     bytes=len(payload), sha256=sha(payload), ffmpeg=self.headers.get("User-Agent","").startswith("Lavf"))
        if n == 3 and code in ("cancel", "kill") and phase.startswith("run"):
            (folder / "paused").touch()
            record(folder, **dict(event, bytes=0, status=0))
            self.connection.settimeout(45)
            try:
                self.connection.recv(1)
            except OSError:
                pass
            return
        reverse = n and code == "reverse" and phase.startswith("run")
        with lock:
            if reverse:
                order = orders.setdefault(key, [set(), 4])
                order[0].add(n)
                lock.notify_all()
                if not lock.wait_for(lambda: len(order[0]) == 4 and order[1] == n, timeout=16):
                    return self.send_error(503)
            self.send_response(status)
            self.send_header("Content-Type", {".m3u8": "application/vnd.apple.mpegurl", ".ts": "video/mp2t",
                             ".mpd": "application/dash+xml"}.get(Path(name).suffix, "video/mp4"))
            self.send_header("Content-Length", str(declared))
            if actual:
                self.send_header("Content-Range", actual)
            if tag:
                self.send_header("ETag", tag)
            self.end_headers()
            try:
                self.wfile.write(payload)
            except OSError:
                event["aborted"] = True
            record(folder, **event)
            if reverse:
                order[1] -= 1
                lock.notify_all()


def serve():
    with http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        server.timeout = 0.3
        (root / "address").write_text(f"http://127.0.0.1:{server.server_port}")
        until = time.monotonic() + 5400
        while not (root / "stop").exists() and time.monotonic() < until:
            server.handle_request()


def inspect(file):
    def output(args):
        return subprocess.check_output([ffmpeg, "-nostdin", "-v", "error", "-xerror", "-i", file, *args, "-"],
                                       stderr=subprocess.PIPE, timeout=18)
    probe = json.loads(subprocess.check_output([ffprobe, "-v", "error", "-show_entries",
                       "stream=codec_type,codec_name,start_time,duration:packet=stream_index,pts_time,duration_time,flags,data_hash",
                       "-show_packets", "-show_streams", "-show_data_hash", "sha256", "-of", "json", file],
                       stderr=subprocess.PIPE, timeout=18))
    raw = output(["-map","0:v:0","-pix_fmt","yuv420p","-fps_mode","passthrough","-f","rawvideo"])
    frames = [raw[i] for i in range(0,len(raw),23040)]
    pts = [float(p["pts_time"]) for p in probe["packets"] if p["stream_index"] == 0 and "pts_time" in p]
    timing = len(pts) == len(frames) and all(abs(v-pts[0]-i*.04)<.001 for i,v in enumerate(pts))
    result = dict(frames=len(frames), video=sha(raw), luma=frames, timing=timing, pts=pts,
                  streams=[s["codec_name"] for s in probe["streams"]], digest=sha(file.read_bytes()))
    if "aac" in result["streams"]:
        pcm = output(["-map","0:a:0","-ac","1","-ar","48000","-f","s16le"])
        samples = array.array("h", pcm)
        def marker(t):
            values = samples[round(48000*t):round(48000*(t+.1))]
            return round(10*sum(x<=0<y for x,y in zip(values, values[1:])))
        result.update(audio=sha(pcm), samples=len(samples), tones=[marker(i+t) for i in range(4) for t in (.1,.8)],
                      audioPts=[float(p["pts_time"]) for p in probe["packets"] if p["stream_index"]==1 and "pts_time" in p])
    return result


def events(folder):
    return [json.loads(line) for line in (folder / "events.jsonl").read_text().splitlines()]


def trial(job):
    ver, variant, code, workers, mode = job
    key = uuid.uuid4().hex
    folder = root / key
    folder.mkdir()
    manifest = variant + "-master.m3u8" if variant in ("ts", "ranges", "map", "disc") else variant + ".mpd"
    if mode.startswith("inherit") or mode == "plain-json":
        manifest = "ts.m3u8"
    url = (root / "address").read_text() + "/" + key + "/" + manifest
    exe = os.environ["MTD_STAGE3D_" + ("OLD" if ver=="06" else "NEW")]
    args = [exe, "--ignore-config", "--no-plugin-dirs", "--no-cache-dir", "--no-remote-components", "--no-js-runtimes",
            "--ffmpeg-location", str(Path(ffmpeg).parent), "--no-playlist", "--no-overwrites", "--proxy", "",
            "--no-continue", "--retries", "0", "--fragment-retries", "0", "--http-chunk-size", "0", "--socket-timeout", "22",
            "--skip-unavailable-fragments" if mode == "skip" else "--abort-on-unavailable-fragments",
            "-N", str(workers), "-o", "clip.%(ext)s", "-f", "bv+ba/b/bv"]
    data = None
    if mode in ("plain-json","inherit","inherit-saved","generator"):
        fmt = dict(url=url, format_id="fixture", protocol="m3u8_native", ext="mp4", vcodec="h264", acodec="aac")
        if "inherit" in mode:
            fmt["downloader_options"] = dict(http_chunk_size=4096)
        if mode == "inherit-saved":
            fmt["hls_media_playlist_data"] = (root / "A/ts.m3u8").read_text()
        if mode == "generator":
            fmt.update(protocol="http_dash_segments", fragments="<generator object>")
        data = json.dumps(dict(id="case", title="case", formats=[fmt], webpage_url=url, extractor_key="Generic")).encode()
        args += ["--use-extractors", "-all,end", "--load-info-json", "-"]
    else:
        if mode == "ffmpeg":
            args += ["--downloader", "ffmpeg"]
        args += ["--", url]
    (folder / "phase").write_text(code + " run1")
    with subprocess.Popen(args, cwd=folder, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE) as proc:
        stdout, err = proc.communicate(data,timeout=60)
    final = next((p for p in folder.glob("clip.*") if p.suffix in (".mp4",".mkv",".webm",".ts")), None)
    record = dict(key=key, job=job, pid=proc.pid, exit=proc.returncode, bytesIn=len(data or b""),
                  stderr=err.decode(errors="replace").replace(url,"<origin>")[-400:], events=events(folder) if (folder/"events.jsonl").exists() else [])
    if final:
        try:
            record["media"] = inspect(final)
        except subprocess.CalledProcessError:
            record["decodeFailed"] = True
    (folder / "cli.json").write_text(json.dumps(record))
    print(*job, proc.returncode,len(record["events"]),record.get("media",{}).get("frames"),key,flush=True)


def cli():
    cases = [("ranges", c, 1, "regular") for c in ("switch","stable","scene","weak","missing","start","end","total","short","full","416")]
    cases += [("ranges","reverse",4,"regular"),("ranges","stable",4,"regular"),
              ("ranges","switch",1,"ffmpeg"), ("disc","disc",1,"regular"),
              ("periods","periods",1,"regular"), ("single","stable",1,"regular"),
              ("index","stable",1,"generator"),("index","duplicate",1,"regular"),("index","audio",1,"regular"),
              ("map","init",1,"regular"), ("ts","during",1,"regular"), ("index","replace",1,"regular")]
    cases += [("ts","stable",1,m) for m in ("plain-json","inherit","inherit-saved")]
    cases += [(kind,c,1,"regular") for kind in ("ts","map","index") for c in ("stable","mix","scene")]
    cases += [(kind,problem+str(i),1,m) for kind in ("ts","index") for problem in ("absent","short")
              for i in (1,2,4) for m in ("regular","skip")]
    with concurrent.futures.ThreadPoolExecutor(5) as pool:
        list(pool.map(trial, [(v,*job) for job in cases for v in ("06","12")]))


if __name__ == "__main__":
    if sys.argv[1] == "create":
        generate()
    elif sys.argv[1] == "serve":
        assets = json.loads((root / "hashes.json").read_text())
        serve()
    elif sys.argv[1] == "cli":
        cli()
