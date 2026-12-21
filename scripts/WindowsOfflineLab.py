"""Run 3U fixture processes inside a temporary, capability-free Windows AppContainer.

Use a new private directory. No loopback exemptions, firewall changes or network capabilities.
Only the dedicated scratch subdirectory is writable by the sandbox.
"""
import ctypes as w
import msvcrt
import os
from pathlib import Path
import subprocess
import sys
import uuid

P, I, W = w.c_void_p, w.c_ulong, w.c_wchar_p


def api(library, name, types):
    fn = getattr(w.WinDLL(library, use_last_error=True), name)
    fn.argtypes = types
    return fn


def check(ok):
    if not ok:
        raise w.WinError(w.get_last_error())


def verify():
    token = P()
    check(api('advapi32', 'OpenProcessToken', [P, I, P])(P(-1), 8, w.byref(token)))
    for kind, expected in ((29, 1), (30, 0)):  # TokenIsAppContainer, TokenCapabilities.GroupCount
        buf, size = w.create_string_buffer(1024), I()
        check(api('advapi32', 'GetTokenInformation', [P, I, P, I, P])(token, kind, buf, len(buf), w.byref(size)))
        if I.from_buffer(buf).value != expected:
            raise RuntimeError('The fixture requires an AppContainer with no network capabilities')


def launch(lab, sid, args):
    # STARTUPINFOEXW layout for Windows x64. Children inherit the redirected test pipes.
    start, size = w.create_string_buffer(112), w.c_size_t()
    I.from_buffer(start).value = len(start)
    I.from_buffer(start, 60).value = 0x100
    for i, stream in enumerate((sys.stdin, sys.stdout, sys.stderr)):
        handle = msvcrt.get_osfhandle(stream.fileno())
        os.set_handle_inheritable(handle, True)
        P.from_buffer(start, 80 + 8 * i).value = handle
    init = api('kernel32', 'InitializeProcThreadAttributeList', [P, I, I, P])
    init(None, 1, 0, w.byref(size))
    attrs = w.create_string_buffer(size.value)
    check(init(attrs, 1, 0, w.byref(size)))
    caps = (P * 3)(sid, 0, 0)
    check(api('kernel32', 'UpdateProcThreadAttribute', [P, I, P, P, P, P, P])(
        attrs, 0, 0x20009, caps, w.sizeof(caps), None, None))
    P.from_buffer(start, 104).value = w.addressof(attrs)
    process = (P * 3)()
    app = (lab / args[0]).resolve(strict=True)
    if not app.is_relative_to(lab) or app.suffix != '.exe':
        raise ValueError('Use a laboratory executable')
    cmd = w.create_unicode_buffer(subprocess.list2cmdline([str(app), *args[1:]]))
    os.environ['TMPDIR'] = os.environ['TMP'] = os.environ['TEMP'] = str(lab / 'scratch')
    # Preserve the application's private working directory only inside this lab's scratch tree.
    cwd = Path.cwd().resolve()
    if not cwd.is_relative_to(lab / 'scratch'):
        cwd = lab
    check(api('kernel32', 'CreateProcessW', [W, W, P, P, I, I, P, W, P, P])(
        str(app), cmd, None, None, True, 0x08080000, None, str(cwd), start, process))
    if api('kernel32', 'WaitForSingleObject', [P, I])(process[0], 0xffffffff) != 0:
        raise RuntimeError('Cannot wait for the test process')
    rc = I()
    check(api('kernel32', 'GetExitCodeProcess', [P, P])(process[0], w.byref(rc)))
    sys.exit(rc.value)


def main():
    if w.sizeof(P) != 8 or not sys.flags.isolated or not sys.dont_write_bytecode:
        raise SystemExit('Use Windows x64 Python with -I -B')
    mode, root, *args = sys.argv[1:]
    root = Path(root).resolve(strict=True)
    lab, owner = root / 'local-lab', root / 'lab.owner'
    sid = P()
    if mode == 'create':
        if owner.exists() or lab.exists():
            raise ValueError('Use a new evidence root')
        name = 'MTD.Offline' + uuid.uuid4().hex
        result = api('userenv', 'CreateAppContainerProfile', [W, W, W, P, I, P])(name, name, name, None, 0, w.byref(sid))
        if result:
            raise RuntimeError('Cannot create a new isolated profile')
        owner.write_text(name)
        lab.mkdir()
        data = lab / 'scratch'
        data.mkdir()
        string = W()
        check(api('advapi32', 'ConvertSidToStringSidW', [P, P])(sid, w.byref(string)))
        for folder, right in ((lab, 'RX'), (data, 'M')):
            subprocess.run(['icacls', folder, '/grant', f'*{string.value}:(OI)(CI)({right})'], check=True)
        subprocess.run(['icacls', data, '/setintegritylevel', '(OI)(CI)L'], check=True)
        return
    name = owner.read_text()
    if not name.startswith('MTD.Offline') or len(name) != 43 or any(c not in '0123456789abcdef' for c in name[11:]):
        raise ValueError('Unexpected profile')
    if mode == 'dispose':
        if api('userenv', 'DeleteAppContainerProfile', [W])(name):
            raise RuntimeError('Cannot remove the temporary AppContainer profile')
        owner.unlink()
    elif mode == 'run':
        if api('userenv', 'DeriveAppContainerSidFromAppContainerName', [W, P])(name, w.byref(sid)):
            raise RuntimeError('Invalid AppContainer SID')
        launch(lab, sid, args)
    else:
        raise ValueError('Expected create, run or dispose')


if __name__ == '__main__':
    main()
