"""Windows 3R. Disposable loopback comparison of native overwrite and resume choices."""
import hashlib
import http.server
import json
import os
from pathlib import Path
import subprocess
import sys
import threading
import urllib.parse

exe, source, root = (Path(arg).resolve() for arg in sys.argv[1:])
digest = lambda data: hashlib.sha256(data).hexdigest()
assert digest(exe.read_bytes()) in {'ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5',
                                    '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'}
root.mkdir()
old = (source / 'p021.mp4').read_bytes()
subprocess.run([os.environ['MTD_STAGE3A_FFMPEG'], '-v', 'error', '-nostdin', '-n', '-i', source / 'p021.mp4',
                '-t', '6', '-c', 'copy', root / 'updated.mp4'], check=True, timeout=15)
new = (root / 'updated.mp4').read_bytes()
cut = len(new) // 3


class Origin(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        path = urllib.parse.urlsplit(self.path).path
        if path not in ('/watch', '/clip.mp4'):
            return self.send_error(404)
        video = path == '/clip.mp4'
        data = new if video else (f'<html><head><title>Updated</title></head><body>'
                                  f'<video src="{base}/clip.mp4"></video></body></html>').encode()
        offset = self.headers.get('Range')
        start = int(offset[6:].split('-')[0]) if offset else 0
        self.send_response(206 if offset else 200)
        if offset:
            self.send_header('Content-Range', f'bytes {start}-{len(data)-1}/{len(data)}')
        self.send_header('Content-Type', 'video/mp4' if video else 'text/html')
        self.send_header('Content-Length', str(len(data)-start))
        self.end_headers()
        payload = data[start:cut if video and case == 'interrupted' else None]
        events.append([path, start, len(payload)])
        self.wfile.write(payload)


reset = '--no-force-overwrites'
force = '--force-overwrites'
cases = dict(default=[], reset=[reset], short=['-w'], protected=['--no-overwrites'], lastReset=['-w', reset],
             lastProtect=[reset, '-w'], force=[force], alias=['--yes-overwrites'], forceContinue=[force, '--continue'],
             missing=[reset], resume=[reset], wrongPrefix=[reset], restart=[reset, '--no-continue'],
             forcedPart=[force, '--continue'], interrupted=[reset], archive=[reset, '--download-archive', 'archive.txt'],
             post=[reset, '--post-overwrites'], noPost=[reset, '--no-post-overwrites'])
results = {}
with http.server.ThreadingHTTPServer(('127.0.0.1', 0), Origin) as server:
    base = 'http://127.0.0.1:' + str(server.server_port)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    for case, flags in cases.items():
        folder = root / case
        folder.mkdir()
        target, side, part = (folder / ('clip.' + ext) for ext in ('mp4', 'info.json', 'mp4.part'))
        if case in ('resume', 'wrongPrefix', 'restart', 'forcedPart'):
            part.write_bytes((old if case == 'wrongPrefix' else new)[:cut])
        elif case != 'interrupted':
            target.write_bytes(old)
        if case != 'missing':
            side.write_text('{"id":"watch","title":"Old"}', encoding='utf-8')
        if case == 'archive':
            (folder / 'archive.txt').write_text('generic watch\n', encoding='utf-8')
        def receipts():
            return {f.name: [f.stat().st_size, digest(f.read_bytes())] for f in (target, side, part) if f.exists()}
        before, events = receipts(), []
        proc = subprocess.run([exe, '--ignore-config', '--no-plugin-dirs', '--no-cache-dir', '--no-js-runtimes',
                               '--no-remote-components', '--no-playlist', '--retries', '0', '--extractor-retries', '0',
                               '--socket-timeout', '3', '--proxy', base, '--write-info-json', '-o', 'clip.%(ext)s',
                               *flags, '--', base + '/watch'], cwd=folder, capture_output=True, timeout=30)
        after = receipts()
        movie = 'partial' if not target.exists() else 'old' if target.read_bytes() == old else (
            'new' if target.read_bytes() == new else 'mixed')
        changed = before.get(side.name) != after.get(side.name)
        results[case] = dict(flags=flags, exit=proc.returncode, before=before, after=after, requests=events,
                             movie=movie, jsonChanged=changed)
        print(case, proc.returncode, movie, changed, events, flush=True)
        if proc.returncode:
            print(proc.stderr.decode('utf-8', 'replace')[-250:])
    server.shutdown()
(root / 'native.json').write_text(json.dumps(results, indent=2))
for name, row in results.items():
    assert row['exit'] == int(name == 'interrupted'), name
    assert row['jsonChanged'] == (name not in ('short', 'protected', 'lastProtect', 'archive')), name
    expected = 'new' if name in ('force', 'alias', 'forceContinue', 'resume', 'restart', 'forcedPart') else (
        'mixed' if name == 'wrongPrefix' else 'partial' if name == 'interrupted' else 'old')
    assert row['movie'] == expected, name
