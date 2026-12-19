"""Apply the Windows 3Q oracle to publications from the real default-route editor tests."""
import json
from pathlib import Path
import runpy
import sys

oracle = runpy.run_path(str(Path(__file__).with_name('Qualify-SponsorBlock.py')))
root, source = map(Path, sys.argv[1:])
results = {}
for receipt in sorted(root.glob('*/observed.json')):
    name = receipt.parent.name.split('-')[0]
    if name.endswith('0'):  # Separate header controls
        continue
    path = Path(json.loads(receipt.read_text(encoding='utf-8'))['FinalFile'])
    case = name.rstrip('14') + ('B' if name.endswith('14') else 'A')
    result = oracle['check'](path, case, source / 'p021.mp4', native_observation=case.startswith('Remove'))
    results[name] = result
    print(name, path.suffix, result['duration'], result['streams'], result['frame_count'],
          len(result['failed_pairs']), 'failed pairs of', len(result['samples']))
assert set(results) == {'Off4', 'Mark4', 'Mark14', 'Remove4', 'Remove14'}
(root / 'measurements.json').write_text(json.dumps(results), encoding='utf-8')
if any(not r['frame_count_ok'] or r['failed_pairs'] for r in results.values()):
    sys.exit('Native output outside 3Q tolerances')
