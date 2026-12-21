"""Synthetic response and file controls for a capability-free Windows lab."""
import base64
import hashlib
import json
import os
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time

A = ('<!doctype html><html><head><title>DPG Media Privacy Gate</title></head>\r\n<body><!--'
     + 'A' * 987 + '--></body></html>\r\n').encode()
B = ('<!doctype html><html><head><meta charset="utf-8"><title>Próba 3V 日本</title>'
     '</head>\r\n<body><!--' + 'B' * 533 + '-->\r\n<video controls width="160" height="96">'
     '<source src="/media.mp4" type="video/mp4"></video></body></html>\r\n').encode()
tag = 'QUERY_3V_PRIVATE'
pages = {'A': A, 'B': B}


class Replies(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def reply(self):
        srv = self.server
        with srv.lock:
            phase = (srv.root / 'phase').read_text(encoding='utf-8-sig').strip()
            mode = phase.split('-')[0]
            count = srv.seen.get(phase, 0)
            srv.seen[phase] = count + 1
            key = 'A' if mode == 'repeat' and not count else 'B'
            if (self.command != 'GET' or self.path != '/probe.html?test=' + tag or
                self.headers.get('Host') != f'127.0.0.1:{srv.server_port}' or
                any(k in self.headers for k in ('Cookie', 'Authorization', 'Proxy-Authorization'))):
                key = 'unexpected'
            with (srv.root / 'events').open('a') as output:
                print(phase, key, file=output)
        if mode == 'wait':
            time.sleep(8)
        if key == 'unexpected' or mode == 'error':
            self.send_error(403, 'ERROR_3V_PRIVATE')
            return
        body = pages[key]
        self.send_response(200)
        self.send_header('Content-Type', 'text/html; charset=utf-8')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        try:
            self.wfile.write(body)
        except OSError:
            pass  # The cancellation control closes the socket during the wait.

    do_GET = do_HEAD = do_POST = do_CONNECT = reply


def controls(root, exe, url):
    expected = {'06': 'ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5',
                '12': '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'}
    assert hashlib.sha256(Path(exe).read_bytes()).hexdigest() in expected.values()
    dump, write = '--dump-pages', '--write-pages'
    for i, (options, records, writes, report) in enumerate((
        ([], '', '', 0), ([dump], 'B', '', 0), ([dump, '--print', 'id'], '', '', 0),
        ([dump, '--print', 'id', '--no-quiet'], 'B', '', 0), ([write, '--quiet'], '', 'B', 0),
        ([dump, write], 'B', 'B', 1), ([write], '', 'B', 2), ([dump, write], 'AB', 'B', 2))):
        phase = ('repeat' if i >= 6 else 'single') + '-' + str(i)
        (root / 'phase').write_text(phase)
        with tempfile.TemporaryDirectory(dir=root.resolve()) as folder:
            result = subprocess.run([exe, '--ignore-config', '--no-plugin-dirs', '--no-remote-components',
                '--no-js-runtimes', '--no-cookies', '--no-cookies-from-browser', '--no-playlist',
                '--no-cache-dir', '--ffmpeg-location', folder, '--socket-timeout', '5', '--retries', '0',
                '--extractor-retries', '0', '--encoding', 'utf-8', '--color', 'never', '--no-check-formats',
                '--simulate', '--no-overwrites', *options, '--', url], cwd=folder, capture_output=True,
                input=b'', timeout=45, env={**os.environ, 'NO_PROXY': '127.0.0.1'})
            served = [row.split()[1] for row in (root / 'events').read_text().splitlines() if row.startswith(phase+' ')]
            assert ''.join(served) == ('AB' if i >= 6 else 'B') and result.returncode == 0
            lines = result.stdout.splitlines()
            frames = [(line.split(b'http')[0], base64.b64decode(lines[n+1], validate=True))
                      for n, line in enumerate(lines) if b'Dumping request to ' in line]
            assert [data for _, data in frames] == [pages[k] for k in records]
            assert result.stdout.count(b'Saving request to ') == report
            files = list(Path(folder).iterdir())
            assert all(p.suffix == '.dump' and tag in p.name and not p.is_symlink() for p in files)
            assert [p.read_bytes() for p in files] == [pages[k] for k in writes]
            print(json.dumps(dict(case=i, served=served, records=records, writes=writes, reports=report,
                query=tag.encode() in result.stdout+result.stderr, frame=[m.decode() for m,_ in frames])), flush=True)


def check_source(tree):
    files = {f: (tree / 'yt_dlp' / f).read_text(encoding='utf-8')
             for f in ('extractor/common.py', 'extractor/generic.py', 'YoutubeDL.py', '__init__.py', 'utils/_utils.py')}
    src = files['extractor/common.py']
    pos = [src.index(s) for s in ('webpage_bytes = prefix + webpage_bytes', "'Dumping request to ' + urlh.url",
        'base64.b64encode(webpage_bytes)', 'self._downloader.to_screen(dump)', "open(filename, 'wb')",
        'outf.write(webpage_bytes)', 'content = self.__decode_webpage(webpage_bytes')]
    assert pos == sorted(pos)
    assert 'opts.quiet = any_getting or opts.print_json or bool(opts.forceprint)' in files['__init__.py']
    assert "self.params.get('quiet') if quiet is None" in files['YoutubeDL.py']
    assert 'join_nonempty(video_id, data, url' in files['utils/_utils.py']
    assert 'full_response.read(512)' in files['extractor/generic.py'] and 'DPG Media Privacy Gate' in files['extractor/generic.py']
    print(tree.name, 'source checks passed')


def main():
    mode, location, *args = sys.argv[1:]
    root = Path(location)
    if mode == 'source':
        check_source(root)
        return
    from WindowsOfflineLab import verify
    verify()
    assert mode in ('serve', 'cli')
    root.mkdir()
    for key, data in pages.items():
        (root / key).write_bytes(data)
        print(key, len(data), hashlib.sha256(data).hexdigest(), flush=True)
    with ThreadingHTTPServer(('127.0.0.1', 0), Replies) as srv:
        srv.root, srv.lock, srv.seen = root, threading.Lock(), {}
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        url = f'http://127.0.0.1:{srv.server_port}/probe.html?test={tag}'
        (root / 'events').touch()
        (root / 'ready').write_text(str(srv.server_port))
        if mode == 'cli':
            controls(root, str(Path(args[0]).resolve(strict=True)), url)
        else:
            for _ in range(3600):
                if (root / 'stop').exists():
                    break
                time.sleep(.5)
        srv.shutdown()


if __name__ == '__main__':
    if not __debug__ or not sys.flags.isolated or not sys.dont_write_bytecode:
        raise SystemExit('Use -I -B with assertions enabled')
    main()
