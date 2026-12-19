"""Independent 3Q.3 oracle for synthetic default-service editor publications."""
import array
import json
from pathlib import Path
import runpy
import sys

q = runpy.run_path(str(Path(__file__).with_name('Qualify-SponsorBlock.py')))
call, ff, probe = q['call'], q['FF'], q['PROBE']
source, root = Path(sys.argv[1]) / 'p021.mp4', Path(sys.argv[2])
native = '--native' in sys.argv[3:]
keys = json.loads(call([probe, '-v', 'error', '-select_streams', 'v', '-skip_frame', 'nokey',
                        '-show_frames', '-show_entries', 'frame=pts_time', '-of', 'json', source]))['frames']
key_times = {float(f['pts_time']) for f in keys}
assert {4, 8, 14, 18} <= key_times and not key_times.intersection({4.4, 8.4})


def accurate(path, name):
    # Independent reference, in 25 fps frame indices. Half-open intervals in source time.
    ranges = {'RemoveA': [(100, 200)], 'RemoveB': [(350, 450)], 'Both': [(100, 200), (350, 450)],
              'Offset': [(110, 210)]}[name]
    indices = [i for i in range(600) if not any(a <= i < b for a, b in ranges)]
    joins = [i for i in range(1, len(indices)) if indices[i] != indices[i-1] + 1]
    d = q['description'](path)
    v, a = d['streams']
    assert [v[0], a[0]] == ['h264', 'aac'] and not d['chapters']
    assert all(abs(n - len(indices) / 25) <= .08 for n in (d['duration'], v[2], a[2]))
    assert abs(v[1] - a[1]) <= .04 and abs(v[2] - a[2]) <= .065
    y = call([ff, '-v', 'error', '-i', path, '-vf', 'extractplanes=y,scale=1:1', '-pix_fmt', 'gray',
              '-fps_mode', 'passthrough', '-f', 'rawvideo', '-'])
    sound = array.array('h', call([ff, '-v', 'error', '-i', path, '-ac', '1', '-ar', '48000', '-f', 's16le', '-']))
    assert abs(len(y) - len(indices)) <= 1
    mismatches = [(i, f, y[i]) for i, f in enumerate(indices[:len(y)]) if abs(y[i] - (24 + 8 * (f // 25))) > 3]
    assert not mismatches, (name, mismatches[:6])
    samples = []
    # The standard 3Q windows plus two per join. ±50 ms never crosses a splice or tone boundary.
    times = {s + fraction for s in range(len(indices) // 25) for fraction in (.12, .5, .88)}
    times.update(round(j / 25 + delta, 2) for j in joins for delta in (-.08, .08))
    for t in sorted(times):
        index = round(t * 25)
        second = indices[index] // 25
        assert all(indices[int((t + dt) * 25)] // 25 == second for dt in (-.05, .05))
        k = round(t * 48000)
        hz = 10 * sum(x <= 0 < z for x, z in zip(sound[k-2400:k+2400], sound[k-2399:k+2401]))
        samples.append([t, indices[index] / 25, y[index], hz])
    failed = [s for s in samples if abs(s[3] - (320 + 80 * int(s[1]))) > 20]
    assert not failed, (name, failed)
    return dict(**d, frame_count=len(y), joins=[[j / 25, indices[j-1], indices[j], y[j-1], y[j]] for j in joins],
                failed_pairs=failed, samples=samples)


results = {}
for receipt in sorted(root.glob('*/editor.json')):
    item = json.loads(receipt.read_text(encoding='utf-8'))
    name, file = item['scenario'], Path(item['FinalFile'])
    if native != (name in ('Force', 'Negative')):
        continue
    if native:
        data = q['check'](file, 'RemoveA', source, native_observation=True)
    elif name in ('RemoveA', 'RemoveB', 'Both', 'Offset'):
        data = accurate(file, name)
    else:
        data = q['check'](file, name, source)
        if name in ('Empty', 'Html', 'Invalid', 'Timeout'):
            assert file.read_bytes() == source.read_bytes()
    print(name, data['frame_count'], len(data['samples']), len(data['failed_pairs']), data.get('joins', []))
    assert name not in results
    results[name] = data
expected = {'Force', 'Negative'} if native else {
    'Off', 'Disabled', 'MarkA', 'MarkB', 'RemoveA', 'RemoveB', 'Both', 'Offset', 'Empty', 'Html', 'Invalid', 'Timeout'}
assert set(results) == expected, expected.symmetric_difference(results)
(root / ('native.json' if native else 'decoded.json')).write_text(json.dumps(results), encoding='utf-8')
if any(not r.get('frame_count_ok', True) or r['failed_pairs'] for r in results.values()):
    sys.exit('Native output outside 3Q tolerances')
