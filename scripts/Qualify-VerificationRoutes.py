"""Synthetic non-forwarding route fixtures for the Windows 3U queue qualification."""
import contextlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import sys
import threading
import time
from urllib.parse import urlsplit

PAGE = 'http://www.le.com/ptv/vplay/99003175.html'
API = 'http://player-pc.le.com/mms/out/video/playJson'
ASSET = 'http://127.0.0.1:1'
NEUTRAL = ASSET + '/neutral.mp4'
NODES = ASSET + '/nodes'
MANIFEST = ASSET + '/list.m3u8'
META = {'msgs': {'playstatus': {'status': 1}, 'playurl': {
    'title': 'Controlled video', 'pic': ASSET + '/cover.jpg', 'domain': [ASSET],
    'dispatch': {'720p': ['/nodes', 'clip.mp4']}}}}
INDEX = ('#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:1\n#EXT-X-MEDIA-SEQUENCE:0\n'
         f'#EXTINF:1,\n{ASSET}/0.ts\n#EXTINF:1,\n{ASSET}/1.ts\n#EXT-X-ENDLIST\n')
RESPONSES = {
    PAGE: ('page', 'text/html', b'<!doctype html><title>Controlled video</title>'),
    API: ('api', 'application/json', json.dumps(META).encode()),
    NODES: ('node', 'application/json', json.dumps({'nodelist': [{'location': MANIFEST}]}).encode()),
    MANIFEST: ('manifest', 'application/vnd.apple.mpegurl', INDEX.encode()),
}


def create(root):
    root.mkdir(exist_ok=False)
    def ff(*args):
        subprocess.run([os.environ['MTD_STAGE3A_FFMPEG'], '-v', 'error', '-nostdin', *args], cwd=root, check=True)
    ff('-f', 'lavfi', '-i', 'testsrc2=size=128x96:rate=20:duration=2',
       '-f', 'lavfi', '-i', 'sine=frequency=523:sample_rate=48000:duration=2',
       '-c:v', 'libx264', '-threads', '1', '-pix_fmt', 'yuv420p', '-g', '20', '-sc_threshold', '0',
       '-c:a', 'aac', '-f', 'segment', '-segment_time', '1', '-segment_format', 'mpegts', '%d.ts')
    ff('-i', 'concat:0.ts|1.ts', '-c', 'copy', '-bsf:a', 'aac_adtstoasc', 'reference.mp4')


def serve(root):
    from WindowsOfflineLab import verify
    verify()
    files = RESPONSES.copy()
    files[ASSET + '/redirected'] = ('redirected', *RESPONSES[API][1:])
    for name in ('0.ts', '1.ts'):
        files[ASSET + '/' + name] = ('segment', 'video/mp2t', (root / name).read_bytes())
    files[NEUTRAL] = ('media', 'video/mp4', (root / 'reference.mp4').read_bytes())
    lock = threading.Lock()

    class Endpoint(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def respond(self):
            path = self.path.partition('?')[0]
            role = self.server.role
            mode = (root / 'phase').read_text(encoding='utf-8-sig').strip()
            step, mime, body = files.get(path, ('unexpected', 'text/plain', b''))
            status = 200
            if (self.command != 'GET' or step == 'unexpected' or
                    self.headers.get('Host') != urlsplit(path).netloc):
                status = 400
            elif mode == 'redirect' and step == 'api':
                status = 302
            elif role == 'G' and (step not in ('api', 'redirected') or mode == 'refuse') or mode == 'main-fail' and role == 'M':
                status = 403
            elif role == 'G' and mode in ('timeout', 'cancel'):
                status = 0
            if status != 200:
                body = b'fixture rejection' if status >= 400 else b''
            event = dict(route=role, step=step, status=status, size=len(body),
                         xff=len(self.headers.get_all('X-Forwarded-For', [])),
                         cookie='Cookie' in self.headers, secret=any(k in self.headers for k in (
                             'Ytdl-Request-Proxy', 'Authorization', 'Proxy-Authorization')))
            with lock, (root / 'events.jsonl').open('a') as log:
                print(json.dumps(event), file=log)
            if status == 0:
                time.sleep(8)
                return
            with contextlib.suppress(OSError):
                self.send_response(status)
                if status == 302:
                    self.send_header('Location', ASSET + '/redirected')
                if mode == 'cookies' and step == 'page':
                    self.send_header('Set-Cookie', 'synthetic=yes; Domain=.le.com; Path=/')
                self.send_header('Content-Type', mime)
                self.send_header('Content-Length', str(len(body)))
                self.send_header('Connection', 'close')
                self.end_headers()
                self.wfile.write(body)

        do_GET = do_POST = do_HEAD = do_CONNECT = respond

    with contextlib.ExitStack() as stack:
        addresses = {}
        for role in ('M', 'G', 'D'):
            server = stack.enter_context(ThreadingHTTPServer(('127.0.0.1', 0), Endpoint))
            server.role = role
            threading.Thread(target=server.serve_forever, daemon=True).start()
            stack.callback(server.shutdown)
            addresses[role] = 'http://127.0.0.1:' + str(server.server_port)
        (root / 'phase').write_text('baseline')
        (root / 'events.jsonl').touch()
        (root / 'ready.json').write_text(json.dumps(addresses))
        for _ in range(3600):
            if (root / 'stop').exists():
                break
            time.sleep(0.5)


def cli(root, exe):
    from WindowsOfflineLab import verify
    verify()
    endpoints = json.loads((root / 'ready.json').read_text())
    events = root / 'events.jsonl'
    for mode in ('omitted', 'default', 'never', 'second', 'both', 'refuse', 'clear', 'cookies', 'neutral', 'media', 'redirect'):
        disabled = mode in ('never', 'both', 'refuse', 'cookies', 'neutral', 'media', 'redirect')
        separate = mode not in ('omitted', 'default', 'never', 'clear')
        flags = ['--geo-verification-proxy', endpoints['G']] if separate else []
        if disabled or mode == 'default':
            flags += ['--xff', 'never' if disabled else 'default']
        before = len(events.read_text().splitlines())
        (root / 'phase').write_text(mode)
        media = mode == 'media'
        command = [exe, '--ignore-config', '--no-plugin-dirs', '--no-remote-components', '--no-js-runtimes',
                   '--no-cookies', '--no-cookies-from-browser', '--no-playlist', '--no-cache-dir',
                   '--proxy', endpoints['M'],
                   '--socket-timeout', '5', '--retries', '0', '--extractor-retries', '0',
                   '--fragment-retries', '0', '--abort-on-unavailable-fragments', '--no-check-formats',
                   '--ffmpeg-location', str(Path(exe).resolve().parent), *flags]
        if media:
            command += ['-f', 'hls-720p', '-o', str(root / 'clip.%(ext)s')]
        else:
            command += ['--simulate', '--print', 'id', '--print', 'format_id']
        result = subprocess.run([*command, '--', NEUTRAL if mode == 'neutral' else PAGE],
                                input=b'', capture_output=True, timeout=45)
        observed = [json.loads(row) for row in events.read_text().splitlines()[before:]]
        print(json.dumps(dict(mode=mode, exit=result.returncode, events=observed)), flush=True)
        assert observed and all(not e['secret'] and e['xff'] == int(not disabled) for e in observed)
        if mode == 'refuse':
            assert result.returncode and [(e['route'], e['status']) for e in observed] == [('M', 200), ('G', 403)]
            continue
        if result.returncode:
            raise RuntimeError('Native fixture failed')
        if mode == 'redirect':
            assert observed[1]['route'] == 'G' and observed[2]['step'] == 'redirected'
            continue
        assert [e['step'] for e in observed if e['route'] == 'G'] == (['api'] if separate and mode != 'neutral' else [])
        if mode == 'cookies':
            assert observed[1]['cookie']
        if mode not in ('neutral', 'media'):
            assert result.stdout.splitlines() == [b'99003175', b'hls-720p']
            assert [e['step'] for e in observed] == ['page', 'api', 'node', 'manifest']
        if media:
            assert (root / 'clip.mp4').stat().st_size and sum(e['step']=='segment' for e in observed) == 2


if __name__ == '__main__':
    mode, location, *args = sys.argv[1:]
    if not __debug__ or not sys.flags.isolated or not sys.dont_write_bytecode:
        raise SystemExit('Run with -I -B and assertions enabled')
    {'create': create, 'serve': serve, 'cli': cli}[mode](Path(location), *args)
