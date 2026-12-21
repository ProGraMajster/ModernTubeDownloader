"""Offline 3S controls. Run with isolated Python 3.12 -I -B, a pinned source root and 3P pages."""
import json
import sys
import tempfile
import threading
import urllib.request
from collections import Counter
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from unittest.mock import patch

source, pages = map(Path, sys.argv[1:])
versions = {
    'yt-dlp-8e2116f51251506f0f041f089695a375b528ed4b': '2026.12.06',
    'yt-dlp-86991dfea6bcfd83eb25c29579026f60460aed13': '2026.12.12',
}
version = versions[source.name]
if not (__debug__ and sys.flags.isolated and sys.dont_write_bytecode):
    raise RuntimeError('Run with -I -B and assertions enabled')


def isolate(event, args):
    if event in ('subprocess.Popen', 'os.system', 'os.spawn'):
        raise RuntimeError('Unexpected process')
    if event in ('socket.connect', 'socket.getaddrinfo'):
        host = args[1][0] if event == 'socket.connect' else args[0]
        if host != '127.0.0.1':
            raise RuntimeError('Non-loopback destination')


sys.addaudithook(isolate)
sys.path.insert(0, str(source.resolve()))
import yt_dlp
from yt_dlp.extractor.youtube import YoutubeIE
from yt_dlp.postprocessor import exec as exec_module

assert yt_dlp.version.__version__ == version
assert Path(yt_dlp.__file__).resolve().is_relative_to(source.resolve())
player = json.loads(next(pages.glob('mtd3o000001_b5*player*.dump')).read_bytes())
counts = Counter()


class Receiver(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        path = self.path.partition('?')[0]
        counts[path] += 1
        self.send_response(200)
        self.end_headers()
        self.wfile.write(json.dumps(player).encode() if path == '/metadata' else b'ok')


def parse(args):
    return yt_dlp.parse_options([
        '--ignore-config', '--no-plugin-dirs', '--no-remote-components', '--no-js-runtimes',
        '--no-cache-dir', '--no-cookies', '--no-cookies-from-browser', '--proxy', '',
        '--ffmpeg-location', folder, '--quiet', '--no-warnings', *args])


def watch(args, session, enabled):
    counts.clear()
    parsed = parse(args)
    assert parsed.ydl_opts['mark_watched'] is enabled
    with opener.open(origin + '/metadata', timeout=3) as response:
        payload = json.load(response)
    with yt_dlp.YoutubeDL(parsed.ydl_opts, auto_init=False) as ydl:
        ie = YoutubeIE(ydl)
        # Exercise the actual session gate without credentials or a cookie jar.
        with patch.object(YoutubeIE, '_cookies_passed', property(lambda _: session)):
            ie.mark_watched(payload['videoDetails']['videoId'], [payload])
    wanted = int(enabled and session)
    assert counts == Counter({'/metadata': 1, '/playback': wanted, '/watchtime': wanted}), counts
    print(json.dumps(dict(version=version, args=args, session=session, metadata=counts['/metadata'],
                          playback=counts['/playback'], watchtime=counts['/watchtime'])))


def operations(args, expected):
    parsed = parse(args)
    processors = [pp for pp in parsed.ydl_opts['postprocessors'] if pp['key'] == 'Exec']
    assert [(pp['when'], pp['exec_cmd']) for pp in processors] == list(expected.items()), processors
    intents = []

    def record(marker, *, shell):
        assert shell and marker in ('FIRST', 'SECOND', 'THIRD', 'LEGACY')
        intents.append((phase, marker))
        return '', '', 0

    with patch.object(exec_module, 'Popen') as recorder:
        recorder.run.side_effect = record
        with yt_dlp.YoutubeDL(parsed.ydl_opts, auto_init=False) as ydl:
            for phase in ('pre_process', 'before_dl', 'post_process', 'after_move'):
                ydl.run_all_pps(phase, {'id': 'mtd3o000001', 'title': 'Controlled discussion'})
    assert intents == [(phase, cmd) for phase, commands in expected.items() for cmd in commands], intents
    print(json.dumps(dict(version=version, args=args, processors=processors, intents=intents)))


with tempfile.TemporaryDirectory() as folder, ThreadingHTTPServer(('127.0.0.1', 0), Receiver) as server:
    origin = f'http://127.0.0.1:{server.server_port}'
    player['playbackTracking'] = {
        'videostatsPlaybackUrl': {'baseUrl': origin + '/playback?len=2'},
        'videostatsWatchtimeUrl': {'baseUrl': origin + '/watchtime?len=2'}}
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    threading.Thread(target=server.serve_forever, daemon=True).start()
    try:
        yes, no = '--mark-watched', '--no-mark-watched'
        for flags, session, enabled in [
            ([], True, False), ([no], True, False), ([no, no], True, False),
            ([yes], False, True), ([yes], True, True), ([yes, no], True, False), ([no, yes], True, True)
        ]:
            watch(flags, session, enabled)
        reset = ['--no-exec']
        hooks = ['--exec', 'before_dl:FIRST', '--exec', 'before_dl:SECOND', '--exec', 'THIRD']
        phases = {'before_dl': ['FIRST', 'SECOND'], 'after_move': ['THIRD']}
        legacy = ['--exec-before-download', 'LEGACY']
        for flags, expected in [
            ([], {}), (reset, {}), (reset * 2, {}), (hooks, phases), (hooks + reset, {}),
            (reset + hooks, phases), (hooks + reset + ['--exec', 'post_process:FIRST'], {'post_process': ['FIRST']}),
            (legacy + reset, {'before_dl': ['LEGACY']}), (reset + legacy, {'before_dl': ['LEGACY']})
        ]:
            operations(flags, expected)
    finally:
        server.shutdown()
