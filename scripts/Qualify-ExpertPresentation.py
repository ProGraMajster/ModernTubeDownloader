"""Check reviewed yt-dlp title behavior with a recorder and an isolated Windows console."""
import ast
import ctypes
import enum
import hashlib
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time
from types import SimpleNamespace


def source(tree):
    package = tree / 'yt_dlp'
    options = (package / 'options.py').read_text(encoding='utf-8')
    init = (package / '__init__.py').read_text(encoding='utf-8')
    ydl = (package / 'YoutubeDL.py').read_text(encoding='utf-8')
    for flag, name in (('--console-title', 'consoletitle'), ('--bidi-workaround', 'bidi_workaround')):
        assert flag in options and f"dest='{name}'" in options and f"'{name}': opts.{name}" in init
    assert ydl.index('import pty') < ydl.index('pty.openpty()') < ydl.index("Popen(['bidiv'") < ydl.index("Popen(['fribidi'")
    assert "except OSError as ose:" in ydl
    utils = (package / 'utils/_utils.py').read_text(encoding='utf-8')
    progress = next(node for node in ast.parse(utils).body if getattr(node, 'name', '') == '_ProgressState')
    methods = ('_send_console_code', 'to_console_title', 'save_console_title', 'restore_console_title',
               '__enter__', '__exit__')
    cls = next(node for node in ast.parse(ydl).body if getattr(node, 'name', '') == 'YoutubeDL')
    cls.body = [node for node in cls.body if getattr(node, 'name', '') in methods]
    assert len(cls.body) == len(methods)
    common = (package / 'downloader/common.py').read_text(encoding='utf-8')
    report = next(node for node in ast.walk(ast.parse(common)) if getattr(node, 'name', '') == '_report_progress_status')
    for enabled, terminal, window in ((False, True, True), (True, True, True), (True, False, True), (True, False, False)):
        codes, titles = [], []
        kernel = SimpleNamespace(GetConsoleWindow=lambda: window, SetConsoleTitleW=titles.append)
        env = dict(enum=enum, os=SimpleNamespace(name='nt'), supports_terminal_sequences=lambda stream: terminal,
                   remove_terminal_sequences=lambda text: text, ctypes=SimpleNamespace(windll=SimpleNamespace(kernel32=kernel)))
        exec(compile(ast.Module([progress, cls, report], []), str(tree), 'exec'), env)
        client = env['YoutubeDL']()
        client.params = dict(consoletitle=enabled, simulate=True)
        client._out_files = SimpleNamespace(console='console')
        client._write_string = lambda code, stream: codes.append((stream, code))
        client.close = lambda: None
        client.evaluate_outtmpl = lambda template, data: template.replace('progress.', '') % data['progress']
        with client:
            pass
        assert codes == ([('console', '\033]9;4;3;0\007'), ('console', '\033]9;4;0;0\007')] if terminal and enabled else [])
        assert not titles
        codes.clear()
        sender = SimpleNamespace(ydl=client, ProgressStyles=SimpleNamespace(items_=()), params={},
                                 _multiline=SimpleNamespace(print_at_line=lambda *_: None),
                                 to_console_title=client.to_console_title)
        env[report.name](sender, dict(status='downloading', info_dict={}, _percent=37), 'controlled')
        assert titles == (['yt-dlp controlled'] if enabled and window and not terminal else [])
        assert codes == ([('console', '\033]0;yt-dlp controlled\007'), ('console', '\033]9;4;1;37\007')]
                         if terminal and enabled else [])
        print(json.dumps(dict(tree=tree.name, enabled=enabled, terminal=terminal, window=window, codes=codes, titles=titles)))


def console(exe):
    from WindowsOfflineLab import verify
    verify()
    digest = hashlib.sha256(exe.read_bytes()).hexdigest()
    assert digest in ('ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5',
                      '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6')
    kernel = ctypes.windll.kernel32
    # Create a separate hidden console in the same AppContainer. Never attach to a host console.
    if sys.argv[1] == 'console':
        startup = subprocess.STARTUPINFO()
        startup.dwFlags = subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = subprocess.SW_HIDE
        with tempfile.TemporaryFile() as output:
            result = subprocess.run([sys.executable, '-I', '-B', __file__, 'observe', str(exe)], startupinfo=startup,
                                    creationflags=subprocess.CREATE_NEW_CONSOLE, stdin=subprocess.DEVNULL,
                                    stdout=output, stderr=output, timeout=100)
            output.seek(0)
            print(output.read().decode('utf-8', 'replace').encode('ascii', 'backslashreplace').decode(), end='')
            result.check_returncode()
        return
    owners = (ctypes.c_ulong * 4)()
    if kernel.GetConsoleProcessList(owners, len(owners)) != 1 or owners[0] != kernel.GetCurrentProcessId():
        raise OSError('Could not allocate a private console')
    try:
        initial = 'MTD-3W-INITIAL'
        target = 'MTD-3W-TRANSFER'
        data = bytes(range(256)) * 2048

        class Origin(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_GET(self):
                assert self.path == '/clip.mp4' and self.headers['Host'] == f'127.0.0.1:{self.server.server_port}'
                assert not any(key in self.headers for key in ('Cookie', 'Authorization', 'Proxy-Authorization'))
                self.server.calls += 1
                self.send_response(200)
                self.send_header('Content-Type', 'video/mp4')
                self.send_header('Content-Length', str(len(data)))
                self.end_headers()
                try:
                    for offset in range(0, len(data), 8192):
                        self.wfile.write(data[offset:offset + 8192])
                        time.sleep(.04)
                except (ConnectionResetError, ConnectionAbortedError):
                    # GenericIE closes the first, metadata-only response after its prefix.
                    assert self.server.calls % 2 == 1

        with HTTPServer(('127.0.0.1', 0), Origin) as srv:
            srv.calls = 0
            threading.Thread(target=srv.serve_forever, daemon=True).start()
            try:
                for enabled in (False, True):
                    with tempfile.TemporaryDirectory() as tmp:
                        assert kernel.SetConsoleTitleW(initial)
                        args = [str(exe), '--ignore-config', '--no-plugin-dirs', '--no-js-runtimes',
                                '--no-remote-components', '--no-cookies', '--no-cookies-from-browser', '--no-cache-dir',
                                '--proxy', '', '--ffmpeg-location', tmp, '--progress', '--no-playlist',
                                '--progress-template', 'download-title:' + target, '-o', 'clip.mp4']
                        if enabled:
                            args.append('--console-title')
                        args += ['--', f'http://127.0.0.1:{srv.server_port}/clip.mp4']
                        seen = set()
                        with open('CONOUT$', 'wb') as terminal, subprocess.Popen(
                                args, cwd=tmp, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                                stderr=terminal) as proc:
                            deadline = time.monotonic() + 45
                            while proc.poll() is None:
                                if time.monotonic() > deadline:
                                    proc.kill()
                                    raise TimeoutError()
                                buffer = ctypes.create_unicode_buffer(256)
                                if kernel.GetConsoleTitleW(buffer, len(buffer)):
                                    seen.add(buffer.value)
                                time.sleep(.02)
                            assert proc.returncode == 0
                        assert (Path(tmp) / 'clip.mp4').read_bytes() == data
                        assert srv.calls == 2 * (1 + int(enabled))
                        print(json.dumps(dict(sha256=digest, enabled=enabled, initial=initial in seen,
                                              target=target in seen, requests=2, matched_bytes=len(data))), flush=True)
                        assert (target in seen) == enabled
            finally:
                srv.shutdown()
    finally:
        kernel.FreeConsole()


if __name__ == '__main__':
    if not __debug__ or not sys.flags.isolated or not sys.dont_write_bytecode:
        raise SystemExit('Use -I -B with assertions enabled')
    mode, location = sys.argv[1:]
    {'source': source, 'console': console, 'observe': console}[mode](Path(location).resolve(strict=True))
