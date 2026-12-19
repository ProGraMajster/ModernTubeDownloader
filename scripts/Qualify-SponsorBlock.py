"""Isolated Windows SponsorBlock comparison, replay fixture and decoded media oracle."""
import array
import hashlib
import http.client
import contextlib
import http.server
import json
import os
from pathlib import Path
import runpy
import subprocess
import sys
import threading
import urllib.parse

FF = os.environ['MTD_STAGE3A_FFMPEG']
PROBE = os.environ['MTD_STAGE3A_FFPROBE']
VID = 'mtd3o000001'
URL = 'https://www.youtube.com/watch?v=' + VID


def call(args):
    return subprocess.check_output(args, timeout=30)


def generate(root):
    root.mkdir()
    runpy.run_path(str(Path(__file__).with_name('Qualify-YtDlpSkipList.py')))['create'](root / 'pages')
    for f in (root / 'pages').glob('*.dump'):
        f.write_text(f.read_text(encoding='utf-8').replace('"lengthSeconds": "2"', '"lengthSeconds": "24"'), encoding='utf-8')
    call([FF, '-v', 'error', '-nostdin', '-n', '-f', 'lavfi', '-i',
          'nullsrc=s=160x96:r=25:d=24,geq=lum=24+8*floor(T):cb=128:cr=128',
          '-f', 'lavfi', '-i', 'aevalsrc=0.4*sin(2*PI*(320+80*floor(t))*t):s=48000:d=24',
          '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-g', '25', '-force_key_frames', '4,8,14,18',
          '-c:a', 'aac', '-b:a', '128k', str(root / 'p021.mp4')])
    frames = json.loads(call([PROBE, '-v', 'error', '-select_streams', 'v', '-skip_frame', 'nokey', '-show_frames',
                              '-show_entries', 'frame=pts_time', '-of', 'json', str(root / 'p021.mp4')]))
    assert {4, 8, 14, 18} <= {float(x['pts_time']) for x in frames['frames']}


def description(file):
    d = json.loads(call([PROBE, '-v', 'error', '-show_format', '-show_chapters', '-show_streams', '-of', 'json', str(file)]))
    return dict(duration=float(d['format']['duration']),
                streams=[(x['codec_name'], float(x.get('start_time', 0)), float(x.get('duration', 0)))
                         for x in d['streams'] if x['codec_type'] in ('video', 'audio')],
                chapters=[(float(c['start_time']), float(c['end_time']), c['tags']['title']) for c in d['chapters']])


def check(file, case, source, native_observation=False):
    d = description(file)
    remove = case.startswith('Remove')
    start = 4 if case.endswith('A') else 14
    length = 20 if remove else 24
    assert abs(d['duration'] - length) <= .08 and [s[0] for s in d['streams']] == ['h264', 'aac'], d
    assert abs(d['streams'][0][1] - d['streams'][1][1]) <= .04
    assert abs(d['streams'][0][2] - d['streams'][1][2]) <= .065
    if case.startswith('Mark'):
        assert (start, start + 4, 'Test sponsor') in d['chapters'], d
        for stream in ('v:0', 'a:0'):
            def digest(path):
                return call([FF, '-v', 'error', '-i', str(path), '-map', '0:' + stream, '-c', 'copy', '-f', 'hash', '-'])
            assert digest(source) == digest(file)
    else:
        assert not d['chapters'], d
    image = call([FF, '-v', 'error', '-i', str(file), '-vf', 'extractplanes=y,scale=1:1', '-pix_fmt', 'gray',
                  '-f', 'rawvideo', '-'])
    sound = array.array('h', call([FF, '-v', 'error', '-i', str(file), '-ac', '1', '-ar', '48000', '-f', 's16le', '-']))
    d['frame_count'] = len(image)
    d['frame_count_ok'] = abs(len(image) - 25 * length) <= 1
    if not d['frame_count_ok'] and native_observation:
        print(case, 'FAIL frame-count tolerance', len(image), 'expected', 25 * length, '+/-1')
    else:
        assert d['frame_count_ok'], d
    samples = []
    d['failed_pairs'] = []
    for second in range(length):
        expected = second + (4 if remove and second >= start else 0)
        for offset in (.12, .5, .88):
            at = second + offset
            y = image[round(at * 25)]
            k = round(at * 48000)
            hz = 10 * sum(x <= 0 < z for x, z in zip(sound[k-2400:k+2400], sound[k-2399:k+2401]))
            if abs(y - (24 + 8 * expected)) > 3 or abs(hz - (320 + 80 * expected)) > 20:
                d['failed_pairs'].append([at, expected, y, hz])
            samples.append([at, expected, y, hz])
    if not native_observation:
        assert not d['failed_pairs'], (case, d['failed_pairs'])
    return dict(**d, samples=samples)


class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_CONNECT(self):
        self.server.events.append(['blocked', self.path])
        self.send_error(403)

    def do_GET(self):
        url = urllib.parse.urlsplit(self.path)
        server = self.server
        if url.netloc and url.netloc != urllib.parse.urlsplit(server.url).netloc:
            if url.netloc != server.peer:
                self.send_error(403)
                return
            with contextlib.closing(http.client.HTTPConnection(server.peer, timeout=3)) as client:
                client.request(self.command, url.path + '?' + url.query, headers=dict(self.headers))
                reply = client.getresponse()
                data = reply.read()
                self.send_response(reply.status)
                self.send_header('Content-Length', str(len(data)))
                self.end_headers()
                self.wfile.write(data)
            return
        if url.path == '/p021.mp4':
            server.events.append(['media'])
            data = server.movie
            kind = 'video/mp4'
        elif url.path.startswith('/api/skipSegments/'):
            headers = dict(self.headers)
            server.events.append([server.name, self.path, headers])
            case = server.case
            if case == '404':
                self.send_error(404)
                return
            if case == 'transport':
                self.close_connection = True
                return
            span = [4, 8] if server.name == 'A' else [14, 18]
            span = {'early': [.7, 2], 'late': [22, 23.2]}.get(case, span)
            def row(video, interval):
                return dict(videoID=video, segments=[dict(category='sponsor', actionType='skip',
                            segment=interval, videoDuration=45 if case == 'duration' else 24)])
            rows = [row(VID.upper(), [9, 10]), row(VID, span)]
            data = json.dumps([] if case == 'empty' else rows[:1] if case == 'wrong' else rows).encode()
            kind = 'application/json'
        else:
            server.events.append(['unexpected', self.path])
            self.send_error(403)
            return
        self.send_response(200)
        self.send_header('Content-Type', kind)
        self.send_header('Content-Length', str(len(data)))
        self.end_headers()
        if self.command != 'HEAD':
            self.wfile.write(data)

    do_HEAD = do_GET


def compare(exe, src, root):
    if hashlib.sha256(exe.read_bytes()).hexdigest() not in (
            'ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5',
            '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'):
        raise ValueError('Unreviewed tool')
    root.mkdir()
    servers = []
    for name in 'AB':
        server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), Handler)
        server.name, server.movie = name, (src / 'p021.mp4').read_bytes()
        server.url = 'http://127.0.0.1:' + str(server.server_port)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        servers.append(server)
    a, b = servers
    a.peer, b.peer = urllib.parse.urlsplit(b.url).netloc, urllib.parse.urlsplit(a.url).netloc
    media = a.url + '/p021.mp4'
    for f in (src / 'pages').glob('*.dump'):
        (root / f.name).write_text(f.read_text(encoding='utf-8').replace('https://example.invalid/video.mp4', media), encoding='utf-8')
    api = '--sponsorblock-api'
    mark, remove, off = ['--sponsorblock-mark', 'sponsor'], ['--sponsorblock-remove', 'sponsor'], ['--no-sponsorblock']
    cases = dict(default=[], only=[api, a.url], MarkA=mark, MarkB=mark, RemoveA=remove, RemoveB=remove,
                 AB=[*mark, api, a.url, api, b.url], BA=[*mark, api, b.url, api, a.url],
                 disableFirst=[*off, *mark], disableLast=[*remove, *off], generic=mark, analysis=mark, missingTool=mark)
    cases.update({k: mark for k in ('empty', '404', 'transport', 'duration', 'early', 'late', 'wrong', 'defaultMark', 'header')})
    results = {}
    (root / 'missing').mkdir()
    for name, options in cases.items():
        events = []
        for s in servers:
            s.events, s.case = events, name
        file = root / (name + '.mp4')
        args = [exe, '--ignore-config', '--no-plugin-dirs', '--no-remote-components', '--no-js-runtimes',
                '--no-cache-dir', '--no-playlist', '--retries', '0', '--extractor-retries', '0', '--socket-timeout', '3',
                '--ffmpeg-location', root / 'missing' if name == 'missingTool' else Path(FF).parent,
                '--proxy', a.url, '--load-pages', '--no-quiet', '--encoding', 'utf-8', '-f', 'b', '-o', file,
                '--sponsorblock-chapter-title', 'Test %(category)s']
        if name == 'header':
            args.extend(['--add-headers', 'X-Fixture:synthetic'])
        if api not in options and name not in ('default', 'defaultMark'):
            args.extend([api, b.url if name.endswith('B') else a.url])
        if name == 'analysis':
            args.extend(['--simulate', '--dump-single-json'])
        args.extend([*options, '--', media if name == 'generic' else URL])
        proc = subprocess.run(args, cwd=root, capture_output=True, encoding='utf-8', timeout=35)
        text = proc.stdout + proc.stderr
        results[name] = dict(exit=proc.returncode, events=events,
                             messages=[line[:140] for line in text.splitlines() if 'SponsorBlock' in line or 'ERROR:' in line],
                             file=description(file) if file.is_file() else None)
        (root / 'results.json').write_text(json.dumps(results, indent=2), encoding='utf-8')
        print(name, proc.returncode, [e[0] for e in events], results[name]['file'], flush=True)
    for s in servers:
        s.shutdown()
        s.server_close()


if __name__ == '__main__':
    mode = sys.argv[1]
    if mode == 'create':
        generate(Path(sys.argv[2]))
    elif mode == 'native':
        compare(*[Path(s).resolve() for s in sys.argv[2:]])
    elif mode == 'check-native':
        src, root = map(Path, sys.argv[2:])
        native = json.loads((root / 'results.json').read_text(encoding='utf-8'))
        assert len(native) == 22
        for case, record in native.items():
            calls = [e for e in record['events'] if e[0] != 'media']
            expected = [] if case in ('default', 'only', 'disableFirst', 'disableLast', 'generic') else (
                ['blocked'] if case == 'defaultMark' else ['B'] if case in ('AB', 'MarkB', 'RemoveB') else ['A'])
            assert [e[0] for e in calls] == expected, (case, calls)
            assert record['exit'] == int(case in ('missingTool', 'transport', 'defaultMark')), case
            for event in calls:
                if event[0] == 'blocked':
                    assert event[1] == 'sponsor.ajay.app:443'
                    continue
                url = urllib.parse.urlsplit(event[1])
                assert url.path == '/api/skipSegments/' + hashlib.sha256(VID.encode()).hexdigest()[:4]
                assert urllib.parse.parse_qs(url.query) == dict(service=['YouTube'], categories=['["sponsor"]'],
                    actionTypes=['["skip", "poi", "chapter"]'])
                assert VID not in json.dumps(event)
                assert (event[2].get('X-Fixture') == 'synthetic') == (case == 'header')
        samples = {case: check(root / (case + '.mp4'), case, src / 'p021.mp4', native_observation=True)
                   for case in ('default', 'MarkA', 'MarkB', 'RemoveA', 'RemoveB')}
        (root / 'samples.json').write_text(json.dumps(samples, indent=2), encoding='utf-8')
        print(len(native), 'native cases and', sum(len(v['samples']) for v in samples.values()), 'decoded pairs')
        for case, sample in samples.items():
            if sample['failed_pairs']:
                print(case, 'failed pairs', len(sample['failed_pairs']), sample['failed_pairs'][:3])
        if any(not s['frame_count_ok'] or s['failed_pairs'] for s in samples.values()):
            sys.exit(1)
    elif mode == 'check':
        src, root = map(Path, sys.argv[2:])
        results = {}
        for record in root.glob('*/published.json'):
            published = json.loads(record.read_text(encoding='utf-8'))
            if record.parent.name.startswith(('classic-', 'modern-')):
                assert set(published) == {'Off', 'MarkA', 'MarkB', 'RemoveA', 'RemoveB'}
            for case, filename in published.items():
                results[record.parent.name + '/' + case] = check(filename, case, src / 'p021.mp4')
        assert results
        (root / 'samples.json').write_text(json.dumps(results, indent=2), encoding='utf-8')
        for name, data in results.items():
            print(name, data['duration'], data['streams'], data['chapters'], len(data['samples']))
