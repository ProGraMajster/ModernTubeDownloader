"""Windows 3R.1. Make packet-aligned MP4 controls and measure the reviewed Windows CLI on loopback."""
import hashlib
import http.server
import json
import os
from pathlib import Path
import re
import struct
import subprocess
import sys
import threading
import urllib.parse


def sha(data):
    return hashlib.sha256(data).hexdigest()


def tool(name):
    return os.environ['MTD_STAGE3A_' + name]


def ff(video, *args):
    return subprocess.check_output([tool('FFMPEG'), '-nostdin', '-v', 'error', '-xerror', '-i', video, *args],
                                   timeout=25)


def inspect(path):
    probe = json.loads(subprocess.check_output([tool('FFPROBE'), '-v', 'error', '-show_packets', '-show_streams',
                       '-show_entries', 'stream=index,codec_name,duration,width,height,sample_rate:packet=stream_index,pts,pos,size',
                       '-of', 'json', path], timeout=20))
    assert [s['codec_name'] for s in probe['streams']] == ['h264', 'aac']
    raw = ff(path, '-map', '0:v:0', '-pix_fmt', 'yuv420p', '-f', 'rawvideo', '-')
    audio = ff(path, '-map', '0:a:0', '-f', 's16le', '-')
    assert len(raw) == 100 * 23040 and audio
    luma = []
    for pos in range(0, len(raw), 23040):
        y = raw[pos:pos + 15360]
        assert min(y) == max(y)
        luma.append(y[0])
    return dict(sha256=sha(path.read_bytes()), bytes=path.stat().st_size, luma=luma, pcm=sha(audio), **probe)


def padded(source, cut):
    # This fixture has interleaved single-frame video chunks and a faststart moov.
    # Place the entire randomized first YouTube range boundary in unused mdat space.
    size = 10 << 20
    data = bytearray(source)
    mdat = data.index(b'mdat') - 4
    def read(offset):
        return struct.unpack_from('>I', data, offset)[0]
    def advance(offset):
        struct.pack_into('>I', data, offset, read(offset) + size)
    assert mdat < cut < mdat + read(mdat) == len(data)
    advance(mdat)
    tables = list(re.finditer(b'stco', source[:mdat]))
    assert len(tables) == 2
    for table in tables:
        count = read(table.start() + 8)
        for i in range(count):
            offset = table.start() + 12 + i * 4
            if read(offset) >= cut:
                advance(offset)
    return bytes(data[:cut]) + bytes(size) + bytes(data[cut:])


def create(root):
    root.mkdir()
    results = {}
    for key, y in [('A', 40), ('B', 216)]:
        path = root / (key + '.mp4')
        frame = bytes([y]) * 15360 + bytes([128]) * 7680
        subprocess.run([tool('FFMPEG'), '-nostdin', '-v', 'error', '-f', 'rawvideo', '-pix_fmt', 'yuv420p',
                        '-s', '160x96', '-r', '25', '-i', 'pipe:0', '-f', 'lavfi', '-i',
                        'sine=frequency=440:sample_rate=48000:duration=4', '-c:v', 'libx264', '-qp', '0',
                        '-g', '1', '-c:a', 'aac', '-movflags', '+faststart', path],
                       input=frame * 100, check=True, timeout=30)
        results[key] = inspect(path)
        assert results[key]['luma'] == [y] * 100
    n = int([p for p in results['A']['packets'] if p['stream_index'] == 0][50]['pos'])
    for prefix in ['', 'wide']:
        for k in ['A', 'B']:
            if prefix:
                path = root / (prefix + k + '.mp4')
                path.write_bytes(padded((root / (k + '.mp4')).read_bytes(), n))
                results[prefix + k] = inspect(path)
                assert results[prefix + k]['luma'] == results[k]['luma']
        a, b = [(root / (prefix + k + '.mp4')).read_bytes() for k in ['A', 'B']]
        path = root / (prefix + 'mixed.mp4')
        path.write_bytes(a[:n] + b[n:])
        results[prefix + 'mixed'] = inspect(path)
        assert results[prefix + 'mixed']['luma'] == [40] * 50 + [216] * 50
        for key in ['packets', 'streams', 'pcm', 'bytes']:
            assert results[prefix + 'A'][key] == results[prefix + 'B'][key] == results[prefix + 'mixed'][key]
    print('cut', n)
    for k, v in results.items():
        print(k, v['bytes'], v['sha256'])
    (root / 'reference.json').write_text(json.dumps(dict(cut=n, files=results), indent=2), encoding='utf-8')


class Origin(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        path = urllib.parse.urlsplit(self.path).path
        if path not in ('/watch', '/clip.mp4'):
            return self.send_error(404)
        is_media = path == '/clip.mp4'
        first = not any(e['path'] == path for e in events)
        tag = 'A' if case in ('same', 'good') or first and case not in ('foreign', 'near416', 'nearFull') else 'B'
        data = media[tag] if is_media else b'<title>Clip</title><video src="/clip.mp4" width="160" height="96"></video>'
        validator = '"' + tag + '"'
        condition = self.headers.get('If-Range')
        byte_range = self.headers.get('Range')
        start, stop, status = 0, len(data), 200
        if byte_range and condition in (None, validator) and case != 'ignore' and (case != 'nearFull' or first):
            match = re.fullmatch(r'bytes=(\d+)-(\d*)', byte_range)
            assert match
            start = int(match[1])
            stop = min(stop, int(match[2]) + 1) if match[2] else stop
            status = 206 if start < stop else 416
        payload = data[start:stop]
        self.send_response(status)
        self.send_header('Content-Type', 'video/mp4' if is_media else 'text/html')
        self.send_header('Content-Length', str(len(payload)))
        self.send_header('ETag', validator)
        if status != 200:
            interval = '*' if status == 416 else f'{start}-{stop-1}'
            self.send_header('Content-Range', f'bytes {interval}/{len(data)}')
        self.end_headers()
        if is_media and first and case not in ('good', 'foreign', 'near416', 'chunk'):
            payload = payload[:cut]
        events.append(dict(path=path, status=status, tag=tag, start=start, size=len(payload),
                           range=byte_range, ifRange=condition))
        self.wfile.write(payload)


def compare(exe, root, output):
    global media, cut, events, case
    assert sha(exe.read_bytes()) in {'ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5',
                                      '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'}
    media = {k: (root / (k + '.mp4')).read_bytes() for k in ('A', 'B')}
    cut = json.loads((root / 'reference.json').read_text())['cut']
    output.mkdir()
    observations = {}
    with http.server.ThreadingHTTPServer(('127.0.0.1', 0), Origin) as server:
        url = 'http://127.0.0.1:' + str(server.server_port)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        for case in ('same', 'continue', 'disabled', 'defaults', 'zero', 'ignore', 'chunk', 'good', 'foreign', 'near416', 'nearFull'):
            events = []
            folder = output / case
            folder.mkdir()
            part, final = folder / 'clip.mp4.part', folder / 'clip.mp4'
            if case in ('good', 'foreign', 'near416', 'nearFull'):
                part.write_bytes(media['A'] + bytes(32) if case in ('near416', 'nearFull') else media['A'][:cut])
            args = ['--ignore-config', '--no-plugin-dirs', '--no-cache-dir', '--no-remote-components', '--no-js-runtimes',
                    '--no-playlist', '--proxy', url, '--no-overwrites', '--extractor-retries', '0', '--socket-timeout', '5',
                    '--continue' if case in ('continue', 'same', 'good', 'foreign', 'near416', 'nearFull') else '--no-continue',
                    '--retries', '0' if case in ('zero', 'chunk') else '1', '--fragment-retries', '0',
                    '--http-chunk-size', str(cut) if case == 'chunk' else '0', '-f', 'b', '-o', 'clip.%(ext)s']
            if case not in ('defaults', 'chunk'):
                args += ['--buffer-size', str(cut), '--no-resize-buffer']
            with subprocess.Popen([exe, *args, '--', url + '/watch'], cwd=folder, stdout=subprocess.PIPE,
                                  stderr=subprocess.PIPE) as proc:
                _, error = proc.communicate(timeout=30)
            result = final if final.exists() else part
            data = result.read_bytes() if result.exists() else b''
            gets = [e for e in events if e['path'] == '/clip.mp4']
            offsets = [e['start'] for e in gets if e['status'] == 206 and e['start']]
            identity = next((k for k, v in media.items() if v == data), 'other' if final.exists() else 'partial')
            if offsets and data == media['A'][:offsets[0]] + media['B'][offsets[0]:]:
                identity = 'splice'
            if case in ('near416', 'nearFull') and data == media['A'] + bytes(32):
                identity = 'retained-overlong'
            frames = None
            if final.exists():
                try:
                    decoded = inspect(final)['luma']
                    frames = [decoded.count(40), decoded.count(216)]
                except (AssertionError, subprocess.CalledProcessError):
                    frames = 'not a clean decode'
            observations[case] = dict(args=args, pid=proc.pid, exit=proc.returncode, events=events, output=identity,
                                      bytes=len(data), digest=sha(data), frames=frames, error=error.decode('utf-8', 'replace')[-350:])
            print(case, proc.returncode, identity, len(data), frames, [(e['status'], e['start'], e['size']) for e in gets],
                  flush=True)
            (output / 'native.json').write_text(json.dumps(observations, indent=2))
        server.shutdown()
    for name, result in observations.items():
        assert result['exit'] == int(name in ('zero', 'near416')), name
        assert result['output'] == {
            'same': 'A', 'zero': 'partial', 'ignore': 'B', 'good': 'A', 'near416': 'retained-overlong', 'nearFull': 'retained-overlong'
        }.get(name, 'splice'), name


if __name__ == '__main__':
    if sys.argv[1] == 'create':
        create(Path(sys.argv[2]))
    else:
        assert sys.argv[1] == 'compare'
        compare(*(Path(x).resolve() for x in sys.argv[2:]))
