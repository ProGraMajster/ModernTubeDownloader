"""Run with py -3.10 -I -B against an existing disposable WindowsOfflineLab root."""
import hashlib
import json
import os
import re
from pathlib import Path
import secrets
import shlex
import subprocess
import sys

REVIEWED = {
    'y06.exe': 'ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5',
    'y12.exe': '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6',
}
PROBES = [
    ['username', 'password', 'twofactor', 'video-password'],
    ['netrc-location'],
    ['ap-username', 'ap-password'],
    ['client-certificate', 'client-certificate-key', 'client-certificate-password'],
]
VERBOSE_ECHO = {'twofactor', 'netrc-location', 'client-certificate', 'client-certificate-key', 'client-certificate-password'}
root = Path(sys.argv[1]).resolve(strict=True)
lab = root / 'local-lab'
runner = Path(__file__).with_name('WindowsOfflineLab.py').resolve(strict=True)
environment = {k: v for k, v in os.environ.items() if k.upper() in {
    'SYSTEMROOT', 'WINDIR', 'COMSPEC', 'SYSTEMDRIVE', 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'PROGRAMDATA'}}
environment['HOME'] = str(lab / 'scratch')
environment['PATH'] = str(Path(os.environ['SYSTEMROOT']) / 'System32')
for binary, expected in REVIEWED.items():
    if hashlib.sha256((lab / binary).read_bytes()).hexdigest() != expected:
        raise ValueError('Unreviewed fixture')
    for fields in PROBES:
        for verbose in (False, True):
            values = {key: 'synthetic' + secrets.token_hex(12) for key in fields}
            args = [sys.executable, '-I', '-B', str(runner), 'run', str(root), binary,
                    '--ignore-config', '--config-locations', '-', '--no-cache-dir',
                    '--no-plugin-dirs', '--no-js-runtimes', '--no-remote-components',
                    '--no-cookies', '--proxy', '', '--simulate']
            if verbose:
                args.append('--verbose')
            # Only exercise parser behavior. The process receives no URL or real credential.
            prefix = ['--netrc'] if 'netrc-location' in fields else ['--ap-mso', 'DTV'] if 'ap-username' in fields else []
            content = shlex.join(prefix + [s for key, value in values.items() for s in ('--' + key, value)]) + '\n'
            result = subprocess.run(args, input=content.encode('ascii'), stdout=subprocess.PIPE,
                                    stderr=subprocess.PIPE, timeout=45, cwd=lab / 'scratch',
                                    env=environment, creationflags=subprocess.CREATE_NO_WINDOW)
            def hits(data):
                return [key for key, value in values.items() if value.encode('ascii') in data]
            print(json.dumps(dict(binary=binary, sha256=expected, fields=fields, verbose=verbose,
                                  exit=result.returncode, argv=hits(subprocess.list2cmdline(args).encode()),
                                  stdout=hits(result.stdout), stderr=hits(result.stderr),
                                  noUrl=b'provide at least one URL' in result.stderr,
                                  inputRecognized=b'config "-"' in result.stderr or b'config: ' in result.stderr,
                                  stderrBytes=len(result.stderr))), flush=True)
            expected_echo = set(fields).intersection(VERBOSE_ECHO) if verbose else set()
            if (result.returncode != 2 or b'provide at least one URL' not in result.stderr
                    or hits(subprocess.list2cmdline(args).encode()) or hits(result.stdout)
                    or set(hits(result.stderr)) != expected_echo):
                print(re.findall(rb'WinError [0-9]+', result.stderr), file=sys.stderr)
                # Only expose diagnostic categories, never process output.
                for category in (b'PermissionError', b'FileNotFoundError', b'CreateProcessW', b'WinError', b'RuntimeError', b'ModuleNotFoundError', b'cannot find', b'KeyError'):
                    if category in result.stderr:
                        print(category.decode(), file=sys.stderr)
                raise RuntimeError('Unexpected fixture result')
