"""Replay the Windows archive matrix, or consume an actual Expert export in fresh processes."""
import hashlib
import http.server
import json
import runpy
import subprocess
import sys
import threading
from pathlib import Path

comments = runpy.run_path(str(Path(__file__).with_name('Qualify-YtDlpComments.py')))
A, B, D, C, EMPTY = ('mtd3o00000' + str(i) for i in range(1, 6))
CASE = 'Mtd3o000001'
URL = 'https://www.youtube.com/watch?v='
FORCE = '--force-write-archive'
FILE = ['--download-archive', 'list.txt']
BOTH = [*FILE, FORCE]


def create(folder):
    comments['create'](folder, False)
    for video, digest in [(C, 'bfb1907752f4be187c1c25a1de34dd07'), (EMPTY, 'd357de81d1b704dd65ae00364562e86c'),
                          (CASE, '7e206a721e74f820790a94f30fb5ce39')]:
        player = comments['PLAYER'].copy()
        if video != CASE:
            player.pop('streamingData')
        if video == C:
            player['playabilityStatus'] = {'status': 'ERROR', 'reason': 'Video unavailable'}
        data = json.dumps(player).replace(A, video)
        name = video + '_' + digest + '_https_-_www.youtube.com_youtubei_v1_playerprettyPrint=false.dump'
        (folder / name).write_text(data, encoding='utf-8')
        if video != CASE:  # Windows resolves the watch page case-insensitively. Isolate CASE below.
            name = video + '_https_-_www.youtube.com_watchv=' + video + '_bpctr=9999999999_has_verified=1.dump'
            (folder / name).write_text(comments['webpage']().replace(json.dumps(comments['PLAYER']), data), encoding='utf-8')


class Reject(http.server.BaseHTTPRequestHandler):
    def do_CONNECT(self):
        self.server.requests.append(self.path)
        self.server.entered.set()
        self.server.release.wait(20)
        if self.server.interrupt:
            return
        self.send_error(403)

    do_GET = do_POST = do_HEAD = do_CONNECT


def qualify(exe, root, export=None):
    if hashlib.sha256(exe.read_bytes()).hexdigest() not in (
            'ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5',
            '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'):
        raise ValueError('Unreviewed executable')
    root.mkdir()
    rows = []
    with http.server.ThreadingHTTPServer(('127.0.0.1', 0), Reject) as proxy:
        threading.Thread(target=proxy.serve_forever, daemon=True).start()
        origin = 'http://127.0.0.1:' + str(proxy.server_port)
        proxy.release = threading.Event()
        proxy.release.set()

        def run(name, flags, ids=(A,), initial=None):
            folder = root / name
            create(folder)
            target = folder / 'list.txt'
            if initial is not None:
                target.write_bytes(initial)
            if name == 'write-error':
                target.touch()
                target.chmod(0o444)
            if ids == (CASE,):
                watch = next(folder.glob(A + '*watch*'))
                watch.write_text(watch.read_text(encoding='utf-8').replace(A, CASE), encoding='utf-8')
            proxy.entered, proxy.requests = threading.Event(), []
            proxy.interrupt = name == 'interrupt'
            if proxy.interrupt:
                next(folder.glob(A + '*watch*')).unlink()
                proxy.release.clear()
            tail = ['--', *(URL + video for video in ids)]
            if name == 'flat':
                (folder / 'flat.json').write_text(json.dumps(dict(_type='playlist', id='fixture', title='Fixture',
                    extractor='youtube:tab', extractor_key='YoutubeTab', webpage_url='https://www.youtube.com/playlist?list=PLfixture',
                    entries=[dict(_type='url', ie_key='Youtube', id=A, url=URL + A)])), encoding='utf-8')
                tail = ['--flat-playlist', '--no-clean-info-json', '--load-info-json', 'flat.json']
            cmd = [str(exe), '--ignore-config', '--no-plugin-dirs', '--no-remote-components', '--no-js-runtimes',
                   '--no-cache-dir', '--simulate', '--no-playlist', '--no-ignore-errors', '--use-extractors', 'youtube',
                   '--retries', '0', '--extractor-retries', '0', '--load-pages', '--proxy', origin, '--encoding', 'utf-8',
                   '--no-quiet', *flags, *tail]
            def contents():
                return 'directory' if target.is_dir() else target.read_bytes().decode() if target.exists() else None
            before = contents()
            with subprocess.Popen(cmd, cwd=folder, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding='utf-8') as child:
                if name == 'interrupt':
                    assert proxy.entered.wait(15) and child.poll() is None
                    subprocess.run(['taskkill', '/F', '/T', '/PID', str(child.pid)], check=True)
                    proxy.release.set()
                out, _ = child.communicate(timeout=30)
            if name == 'write-error':
                target.chmod(0o644)
            skipped = [line for line in out.splitlines() if 'already been recorded' in line]
            row = dict(name=name, exit=child.returncode, runs=1, extractor=out.count('[youtube] Extracting URL'),
                       metadata=out.count('Loading request from'), network=proxy.requests, skipped=skipped,
                       before=before, after=contents(), errors=[line[:140] for line in out.splitlines() if 'ERROR:' in line])
            assert all('youtube.com' in req for req in proxy.requests) if name == 'interrupt' else not proxy.requests, row
            rows.append(row)
            print(json.dumps(row), flush=True)
            (root / 'results.json').write_text(json.dumps(rows, indent=2), encoding='utf-8')
            return row

        if export:
            data = export.read_bytes()
            assert data.decode('utf-8').splitlines() == ['youtube ' + A, 'youtube ' + B]
            print(len(data), hashlib.sha256(data).hexdigest())
            for video in (A, B, D):
                control = run(video + '-without', [], (video,))
                used = run(video + '-with', FILE, (video,), data)
                assert control['exit'] == used['exit'] == 0 and not control['skipped']
                assert control['metadata'] == 2 and used['metadata'] == (2 if video == D else 0)
                assert bool(used['skipped']) == (video != D) and used['before'] == used['after']
            proxy.shutdown()
            return
        run('ordinary', FILE)
        run('no-file', [FORCE])
        a = run('both', BOTH)['after'].encode()
        run('long-alias', [*FILE, '--force-write-download-archive'])
        run('short-alias', [*FILE, '--force-download-archive'])
        run('repeat', [*BOTH, FORCE])
        run('disable-last', [*BOTH, '--no-download-archive'])
        run('enable-last', ['--no-download-archive', *BOTH])
        run('existing', BOTH, initial=a)
        ab = run('append', BOTH, (B,), a)['after'].encode()
        run('case', BOTH, (CASE,), a)
        run('reuse', BOTH, (A, B), ab)
        run('unavailable', BOTH, (C,))
        run('empty', BOTH, (EMPTY,))
        run('write-error', BOTH)
        run('late-error', BOTH, (A, C))
        run('flat', BOTH)
        run('interrupt', BOTH)
        proxy.shutdown()


if __name__ == '__main__':
    if sys.argv[1] == '--pages':
        create(Path(sys.argv[2]))
    else:
        qualify(*[Path(arg).resolve() for arg in sys.argv[1:]])
