"""3T loopback CLI evidence and isolated upstream resolution checks (separate interpreters)."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from types import ModuleType, SimpleNamespace
from unittest.mock import Mock

RELEASES = {
    '2026.12.06': ('8e2116f51251506f0f041f089695a375b528ed4b',
                   'ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5'),
    '2026.12.12': ('86991dfea6bcfd83eb25c29579026f60460aed13',
                   '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'),
}
CHROME = 'chrome-152:windows-10'
FIREFOX = 'firefox-155:windows-10'
MAC = 'chrome-152:macos-26'
DOTTED = 'safari-26.0.1:macos-26'
MISSING = 'mtdunknown-999:windows-10'
BASE = ['--ignore-config', '--no-plugin-dirs', '--no-remote-components', '--no-js-runtimes',
        '--no-cookies', '--no-cookies-from-browser', '--no-cache-dir', '--no-playlist',
        '--proxy', '', '--socket-timeout', '5', '--retries', '0', '--extractor-retries', '0',
        '--encoding', 'utf-8', '--color', 'never']


def origin(events=None):
    class Origin(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_GET(self):
            agent = self.headers.get('User-Agent', '')
            family = next((name for name in ('Firefox', 'Chrome', 'Safari') if name + '/' in agent), 'other')
            private = any(key in self.headers for key in ('Cookie', 'Authorization', 'Proxy-Authorization'))
            path = self.path if self.path in ('/probe.html', '/media.mp4') else 'other'
            event = (self.command, path, family, 'Sec-CH-UA' in self.headers, 'Accept-Language' in self.headers)
            if events is None:
                print(json.dumps(dict(request=event, credentials=private)), flush=True)
            else:
                events.append(event)
                assert not private
            page = b'<!doctype html><html><head><title>MTD local fixture</title></head><body><video controls width="160" height="96"><source src="/media.mp4" type="video/mp4"></video></body></html>'
            self.send_response(200 if self.path == '/probe.html' else 404)
            self.send_header('Content-Type', 'text/html')
            self.send_header('Content-Length', str(len(page)))
            self.end_headers()
            self.wfile.write(page)

        do_HEAD = do_POST = do_GET

    return ThreadingHTTPServer(('127.0.0.1', 0), Origin)


def native(executable, version, directory):
    def digest():
        return hashlib.sha256(executable.read_bytes()).hexdigest()

    assert digest() == RELEASES[version][1]
    events = []

    def run(*options, expected=0):
        proc = subprocess.run([executable, *BASE, '--ffmpeg-location', directory, *options],
                              input=b'', cwd=directory, capture_output=True, timeout=45,
                              env={k: v for k, v in os.environ.items() if not k.lower().endswith('_proxy')})
        assert proc.returncode == expected and max(len(proc.stdout), len(proc.stderr)) <= 524288
        if expected:
            assert b'not available' in proc.stderr
        return proc.stdout.decode('utf-8-sig').strip().splitlines()

    assert run('--version') == [version]
    lines = run('--list-impersonate-targets')
    assert lines[0] == '[info] Available impersonate targets' and lines[1].split() == ['Client', 'OS', 'Source']
    rows = []
    for line in lines[3:]:
        client, system, provider = line.split()
        assert provider == 'curl_cffi'
        rows.append(f'{client}:{system}'.lower())
    assert len(set(rows)) == len(rows) and {CHROME, FIREFOX, MAC, DOTTED} <= set(rows)
    signature = hashlib.sha256('\n'.join(rows).encode()).hexdigest()
    print(json.dumps(dict(version=version, provider='curl_cffi', available=len(rows), normalized=signature)))
    with origin(events) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        url = f'http://127.0.0.1:{server.server_port}/probe.html'
        try:
            for profile in (None, CHROME, FIREFOX, None, MAC, DOTTED, MISSING):
                events.clear()
                invalid = profile == MISSING
                args = ['--impersonate', profile] if profile else []
                result = run(*args, '--simulate', '--print', 'id', '--print', 'format_id', '--', url, expected=int(invalid))
                print(json.dumps(dict(requested=profile, selection=result, requests=events, exit=int(invalid))))
                if invalid:
                    assert not events
                else:
                    assert result == ['probe-1', '0'] and len(events) == 1 and events[0][:2] == ('GET', '/probe.html')
                    family = {FIREFOX: 'Firefox', DOTTED: 'Safari'}.get(profile, 'Chrome')
                    assert events[0][2:] == (family, profile in (CHROME, MAC), True)
        finally:
            server.shutdown()
    assert digest() == RELEASES[version][1] and not list(Path(directory).iterdir())


def resolution(tree, version, directory):
    """Use the pinned parser, extractor and director. Record Session.request instead of loading libcurl."""
    assert tree.name == 'yt-dlp-' + RELEASES[version][0]
    assert 'curl-cffi==0.17.0 ' in (tree / 'bundle/requirements/curl-cffi.txt').read_text()

    def offline(event, args):
        if event in ('socket.connect', 'socket.getaddrinfo', 'subprocess.Popen', 'os.system'):
            raise RuntimeError('Unexpected external call')

    sys.addaudithook(offline)
    sys.path.insert(0, str(tree))
    calls = []

    class Session:
        def __init__(self, **kwargs):
            self.curl = Mock()

        def request(self, **kwargs):
            calls.append(kwargs['impersonate'])
            return SimpleNamespace(status_code=200, url=kwargs['url'], reason='OK', headers={},
                                   iter_content=lambda: iter([b'fixture']), close=lambda: None)

        def close(self):
            pass

    # Process-local stand-in only. No package installation, network access or changes to the tree.
    curl = sys.modules['curl_cffi'] = ModuleType('curl_cffi')
    curl.__version__ = '0.17.0'
    curl.requests = sys.modules['curl_cffi.requests'] = ModuleType('curl_cffi.requests')
    curl.requests.Session = Session
    curl.const = sys.modules['curl_cffi.const'] = ModuleType('curl_cffi.const')
    curl.const.CurlOpt = curl.const.CurlECode = Mock()
    import yt_dlp
    from yt_dlp.extractor.common import InfoExtractor
    assert yt_dlp.version.__version__ == version and Path(yt_dlp.__file__).resolve().is_relative_to(tree)
    for client, override, target, key in [
        (CHROME, None, CHROME, 'chrome152'), (FIREFOX, None, FIREFOX, 'firefox155'),
        (MAC, None, MAC, 'chrome152_macos'), (DOTTED, None, DOTTED, 'safari2601'),
        ('chrome', None, CHROME, 'chrome152'), ('', None, CHROME, 'chrome152'),
        (CHROME, FIREFOX, FIREFOX, 'firefox155'), (FIREFOX, CHROME, CHROME, 'chrome152')
    ]:
        calls.clear()
        opts = yt_dlp.parse_options([*BASE, '--quiet', '--ffmpeg-location', directory, '--impersonate', client])
        with yt_dlp.YoutubeDL(opts.ydl_opts, auto_init=False) as ydl:
            displayed = ydl._get_available_impersonate_targets()
            ie = InfoExtractor(ydl)
            with ie._request_webpage('http://127.0.0.1/probe.html', 'fixture', impersonate=override) as response:
                resolved = str(response.extensions['impersonate'])
            assert calls == [key] and resolved == target
            print(json.dumps(dict(version=version, first=str(displayed[0][0]), requested=client,
                                  extractor=override, resolved=resolved, handler='curl_cffi', argument=calls[0])))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_subparsers(dest='mode', required=True)
    modes.add_parser('serve', help='Display the local Expert example and serve its fixture until Ctrl+C')
    for mode in ('cli', 'source'):
        sub = modes.add_parser(mode)
        sub.add_argument('version', choices=RELEASES)
        sub.add_argument('path', type=Path)
    args = parser.parse_args()
    if not (__debug__ and sys.flags.isolated and sys.dont_write_bytecode):
        parser.error('Use -I -B with assertions enabled')
    if args.mode == 'serve':
        with origin() as server:
            print('After confirming the row in Expert, use:', flush=True)
            print(f'--impersonate {CHROME} --no-exec --no-mark-watched --simulate --print id --print format_id '
                  f'-- http://127.0.0.1:{server.server_port}/probe.html', flush=True)
            try:
                server.serve_forever()
            except KeyboardInterrupt:
                pass
    else:
        with tempfile.TemporaryDirectory() as work:
            (native if args.mode == 'cli' else resolution)(args.path.resolve(), args.version, work)
