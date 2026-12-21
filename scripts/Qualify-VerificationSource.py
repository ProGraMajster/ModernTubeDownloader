"""Source-only controls against a local, pinned yt-dlp tree. No HTTP handler is used."""
from pathlib import Path
import sys


def offline(event, args):
    if event in ('socket.connect', 'socket.getaddrinfo', 'socket.gethostbyname', 'subprocess.Popen'):
        raise AssertionError(event)


if not __debug__ or not sys.flags.isolated or not sys.dont_write_bytecode:
    raise SystemExit('Run with -I -B and assertions enabled')
sys.addaudithook(offline)
tree = Path(sys.argv[1]).resolve(strict=True)
sys.path.insert(0, str(tree))
import yt_dlp
from yt_dlp.extractor.common import InfoExtractor
from yt_dlp.utils import GeoRestrictedError
from yt_dlp.utils.networking import HTTPHeaderDict, clean_proxies

assert Path(yt_dlp.__file__).resolve().is_relative_to(tree)


def options(*args):
    return yt_dlp.parse_options(['--ignore-config', '--no-plugin-dirs', '--no-js-runtimes',
                                 '--no-cache-dir', '--quiet', '--no-warnings', *args]).ydl_opts


def state(*args):
    opts = options(*args)
    return tuple(opts.get(k) for k in ('geo_bypass', 'geo_bypass_country', 'geo_bypass_ip_block'))


assert state() == state('--xff', 'default') == state('--xff=never', '--geo-bypass') == (True, None, None)
assert state('--xff=never') == state('--xff=default', '--no-geo-bypass') == (False, None, None)
assert state('--geo-bypass-country=DE', '--xff=never') == state('--no-geo-bypass')
assert state('--geo-bypass-country', 'DE') == (True, 'DE', None)
assert state('--xff=never', '--geo-bypass-ip-block=192.0.2.0/24') == (True, None, '192.0.2.0/24')
assert state('--xff=never', '--xff=default') == state()


class RetryIE(InfoExtractor):
    _VALID_URL = r'http://127[.]0[.]0[.]1/(?P<id>\d+)'
    attempts = 0

    def _real_extract(self, url):
        self.attempts += 1
        if self.attempts == 1:
            raise GeoRestrictedError('Synthetic restriction', countries=['DE'])
        return {'id': '1', 'url': url}


url = 'http://127.0.0.1/1'
for automatic in (True, False):
    cfg = options('--xff', 'default' if automatic else 'never', '--geo-verification-proxy=http://127.0.0.1:2',
                  '--geo-verification-proxy', 'http://127.0.0.1:3')
    with yt_dlp.YoutubeDL(cfg, auto_init=False) as ydl:
        ie = RetryIE(ydl)
        try:
            assert ie.extract(url)['__x_forwarded_for_ip'] and automatic
        except GeoRestrictedError:
            assert not automatic
        assert ie.attempts == (2 if automatic else 1)
        headers = HTTPHeaderDict(ie.geo_verification_headers())
        proxies = {'all': 'http://127.0.0.1:1', 'no': '*'}
        clean_proxies(proxies, headers)
        assert not headers and proxies == {'all': 'http://127.0.0.1:3'}
        data = dict(url=url, __x_forwarded_for_ip='192.0.2.10')
        assert ydl._calc_headers(data)['X-Forwarded-For'] == '192.0.2.10'
        data['http_headers'] = {'X-Forwarded-For': '192.0.2.11'}
        assert ydl._calc_headers(data)['X-Forwarded-For'] == '192.0.2.11'
        print('auto', automatic, 'attempts', ie.attempts, 'marker consumed, stored headers retained')
