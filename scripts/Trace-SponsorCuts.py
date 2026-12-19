"""Trace the approved Windows 3Q synthetic movie through yt-dlp and FFmpeg, offline."""
import hashlib
import http.server
import json
import os
from pathlib import Path
import runpy
import subprocess
import sys
import threading
import urllib.parse

q = runpy.run_path(str(Path(__file__).with_name('Qualify-SponsorBlock.py')))
exe, src, root = (Path(arg).resolve() for arg in sys.argv[1:])
assert hashlib.sha256(exe.read_bytes()).hexdigest() in (
    'ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5',
    '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6')
root.mkdir()
# Capture only the local FFmpeg commands and temporary inputs in this synthetic experiment.
# Forward the original argument tail and standard streams to the unmodified executable.
recorder = root / 'Recorder.cs'
recorder.write_text(r'''
using System;
using System.IO;
using System.Diagnostics;
class Recorder {
    static int Main(string[] args) {
        string line = Environment.CommandLine;
        bool probe = Path.GetFileNameWithoutExtension(Environment.GetCommandLineArgs()[0]) == "ffprobe";
        string folder = Environment.GetEnvironmentVariable("CUT_TRACE");
        if (!probe && Array.IndexOf(args, "-i") >= 0) {
            File.AppendAllText(Path.Combine(folder, "commands.txt"), line + "\n");
            foreach (string a in args) {
                if (!a.EndsWith(".concat")) continue;
                File.Copy(a.StartsWith("file:") ? a.Substring(5) : a, Path.Combine(folder, "list.concat"));
            }
        }
        int start = line[0] == '"' ? line.IndexOf('"', 1) + 1 : line.IndexOf(' ');
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable(probe ? "MTD_STAGE3A_FFPROBE" : "MTD_STAGE3A_FFMPEG"), line.Substring(start).TrimStart());
        info.UseShellExecute = false;
        using (var child = Process.Start(info)) {
            child.WaitForExit();
            if (child.ExitCode == 0 && Array.IndexOf(args, "-force_key_frames") >= 0) {
                var file = args[args.Length - 1];
                File.Copy(file.StartsWith("file:") ? file.Substring(5) : file, Path.Combine(folder, "encoded.mp4"));
            }
            return child.ExitCode;
        }
    }
}
''', encoding='utf-8')
compiler = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
subprocess.run([compiler, '/nologo', '/out:' + str(root / 'ffmpeg.exe'), recorder], check=True, timeout=20)
# yt-dlp can discover FFprobe next to the test recorder.
subprocess.run([compiler, '/nologo', '/out:' + str(root / 'ffprobe.exe'), recorder], check=True, timeout=20)


def timeline(args, start):
    result = {}
    for kind, fields in [('packet', 'stream_index,pts_time,dts_time,flags'),
                         ('frame', 'stream_index,pts_time,key_frame')]:
        rows = json.loads(q['call']([q['PROBE'], '-v', 'error', *args, '-show_' + kind + 's',
                                     '-show_entries', kind + '=' + fields, '-of', 'json']))[kind + 's']
        result[kind] = [r for r in rows if any(abs(float(r['pts_time']) - t) < .16 for t in (0, start, start + 4))]
        result[kind + '_counts'] = [sum(r['stream_index'] == s for r in rows) for s in (0, 1)]
    return result


on, off = '--force-keyframes-at-cuts', '--no-force-keyframes-at-cuts'
movie = src / 'p021.mp4'
with http.server.ThreadingHTTPServer(('127.0.0.1', 0), q['Handler']) as server:
    server.url = 'http://127.0.0.1:' + str(server.server_port)
    server.movie = movie.read_bytes()
    server.peer = urllib.parse.urlsplit(server.url).netloc
    threading.Thread(target=server.serve_forever, daemon=True).start()
    for f in (src / 'pages').glob('*.dump'):
        (root / f.name).write_text(f.read_text(encoding='utf-8').replace(
            'https://example.invalid/video.mp4', server.url + '/p021.mp4'), encoding='utf-8')
    for start, label in [(4, 'A'), (14, 'B')]:
        for name, flags in [('default', []), ('off', [off]), ('on', [on]), ('onOff', [on, off]), ('offOn', [off, on])]:
            case = root / (label + name)
            case.mkdir()
            server.name, server.events, server.case = label, [], name
            target = case / 'out.mp4'
            args = [exe, '--ignore-config', '--no-plugin-dirs', '--no-remote-components', '--no-js-runtimes',
                    '--no-cache-dir', '--no-playlist', '--retries', '0', '--extractor-retries', '0',
                    '--socket-timeout', '3', '--ffmpeg-location', root, '--proxy', server.url, '--load-pages',
                    '--encoding', 'utf-8', '-f', 'b', '-o', target, '--sponsorblock-api', server.url,
                    '--sponsorblock-remove', 'sponsor', *flags, '--', q['URL']]
            p = subprocess.run(args, cwd=root, env=dict(os.environ, CUT_TRACE=str(case)),
                               capture_output=True, encoding='utf-8', timeout=45)
            assert p.returncode == 0, p.stderr
            assert [e[0] for e in server.events if e[0] != 'media'] == [label]
            spec = (case / 'list.concat').read_text(encoding='utf-8')
            assert f'outpoint {start:.6f}' in spec and f'inpoint {start+4:.6f}' in spec
            encoded = case / 'encoded.mp4'
            commands = (case / 'commands.txt').read_text(encoding='utf-8')
            assert commands.count('-force_key_frames') == int(encoded.exists()) == int(flags[-1:] == [on])
            before = encoded if encoded.exists() else movie
            # Reopen the captured concat list against the retained, byte-identical input.
            replay = case / 'replay.concat'
            replay.write_text(''.join(f"file 'file:{before.as_posix()}'\n" if line.startswith('file ') else line
                                      for line in spec.splitlines(True)), encoding='utf-8')
            data = q['check'](target, 'Remove' + label, movie, native_observation=True)
            data.update(source=timeline([movie], start), before=timeline([before], start),
                        concat=timeline(['-f', 'concat', '-safe', '0', replay], start),
                        after=timeline([target], start), flags=flags, encodes=int(encoded.exists()), exit=p.returncode)
            (case / 'trace.json').write_text(json.dumps(data), encoding='utf-8')
            print(case.name, data['encodes'], data['frame_count'], len(data['failed_pairs']), flush=True)
    server.shutdown()
