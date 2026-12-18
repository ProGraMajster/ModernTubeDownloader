"""Replay synthetic public YouTube pages with reviewed Windows yt-dlp executables."""
import json
import subprocess
import sys
from pathlib import Path

VIDEO = 'mtd3o000001'
URL = 'https://www.youtube.com/watch?v=' + VIDEO
PLAYER = {
    'playabilityStatus': {'status': 'OK'},
    'videoDetails': {'videoId': VIDEO, 'title': 'Controlled discussion', 'lengthSeconds': '2',
                     'isPrivate': False, 'isLiveContent': False, 'isCrawlable': True},
    'microformat': {'playerMicroformatRenderer': {'isUnlisted': False}},
    'streamingData': {'formats': [{'itag': 18, 'url': 'https://example.invalid/video.mp4',
                                   'mimeType': 'video/mp4; codecs="avc1.42001E, mp4a.40.2"',
                                   'height': 360, 'width': 640, 'audioQuality': 'AUDIO_QUALITY_MEDIUM'}]},
}


def endpoint(token):
    return {'continuationCommand': {'token': token}}


def more(token):
    return {'continuationItemRenderer': {'continuationEndpoint': endpoint(token)}}


def page(*items):
    return {'onResponseReceivedEndpoints': [{'reloadContinuationItemsCommand': {'continuationItems': items}}]}


def thread(key, children=None, pinned=False):
    comment = {'commentId': key, 'contentText': {'simpleText': key}}
    if pinned:
        comment['pinnedCommentBadge'] = {'label': 'pinned'}
    row = {'comment': {'commentRenderer': comment}}
    if children:
        row['replies'] = {'commentRepliesRenderer': {'subThreads': children}}
    return {'commentThreadRenderer': row}


def webpage():
    section = {'sectionIdentifier': 'comment-item-section', 'contents': [more('HEADER')]}
    contents = [{'itemSectionRenderer': section}]
    data = {'contents': {'twoColumnWatchNextResults': {'results': {'results': {'contents': contents}}}}}
    return ('<html><script>var ytInitialPlayerResponse = ' + json.dumps(PLAYER)
            + ';var ytInitialData = ' + json.dumps(data) + ';</script></html>')


def run(exe, directory, args):
    flags = ['--ignore-config', '--no-plugin-dirs', '--no-remote-components', '--no-js-runtimes',
             '--no-cache-dir', '--no-playlist', '--skip-download', '--dump-single-json',
             '--ignore-no-formats-error', '--no-write-info-json', '--no-embed-info-json',
             '--write-comments', '--no-ignore-errors', '--encoding', 'utf-8', '--socket-timeout', '0.2',
             '--retries', '0', '--extractor-retries', '0', '--use-extractors', 'youtube',
             '--no-quiet', '--load-pages', '--proxy', 'http://127.0.0.1:1']
    for arg in args:
        flags.extend(['--extractor-args', 'youtube:' + arg])
    return subprocess.run([exe, *flags, '--', URL], cwd=directory, capture_output=True,
                          encoding='utf-8', timeout=25)


def header():
    items = [{'title': kind, 'serviceEndpoint': endpoint(kind)} for kind in ('TOP', 'NEW')]
    return page({'commentsHeaderRenderer': {'sortMenu': {'sortFilterSubMenuRenderer': {'subMenuItems': items}}}})


def sorted_page(kind, overflow):
    embedded = [thread('embedded' + str(i)) for i in range(4 if overflow else 2)]
    return page(thread(kind, [*embedded, more('REPLIES')] if overflow else embedded, True),
                thread(kind), thread('second', [more('SECOND')]), more('TAIL'))


def replies(key):
    return page(*(thread(key + str(i)) for i in range(6)))


def tail():
    return page(*(thread('tail' + str(i)) for i in range(110)))


# Names are request-body hashes produced by the two reviewed builds, including the continuation token.
PAGES = {
    'header': '7e3c5568b4cff896a2bf02ef604850c0',
    'top': 'c607101dd0768d7386467f19903a57cc',
    'new': 'b3642324cc417d57fd53ed606d6e53e6',
    'replies': '449a1f5d651a2864447d0edfff97239f',
    'second': 'ec24699040686c2046c1f41e544ee26f',
    'tail': '87f7d4ff9e55e1a2b13ebcdbe2ff72cc',
}


def create(directory, overflow):
    directory.mkdir()
    files = {
        VIDEO + '_https_-_www.youtube.com_watchv=' + VIDEO + '_bpctr=9999999999_has_verified=1.dump': webpage(),
        VIDEO + '_b5c60991fabd96b9bf1d90306a995415_https_-_www.youtube.com_youtubei_v1_playerprettyPrint=false.dump':
            json.dumps(PLAYER),
    }
    for last, digest in [('2', '483c008297057d97bb588803698dd205'), ('3', '9f7fb59520f646ed0f1198f908657604')]:
        alias = VIDEO[:-1] + last
        for name, value in list(files.items()):
            if name.startswith(VIDEO):
                files[name.replace(VIDEO, alias).replace('b5c60991fabd96b9bf1d90306a995415', digest)] = value.replace(VIDEO, alias)
    # Metadata and transfer invocations also use the approved Deno runtime.
    for index, digest in enumerate(['c87084311b4839b6e4caa6742c1d6f4d', 'ba2def0c28e61134bb6f2fffc94cf48f',
                                    '62ddd03c316e4bbaf2b0759535e5311e'], 1):
        alias = VIDEO[:-1] + str(index)
        files[alias + '_https_-_www.youtube.com_tv.dump'] = '<html></html>'
        files[alias + '_' + digest + '_https_-_www.youtube.com_youtubei_v1_playerprettyPrint=false.dump'] = (
            json.dumps(PLAYER).replace(VIDEO, alias))
    for key, data in [('header', header()), ('top', sorted_page('TOP', overflow)), ('new', sorted_page('NEW', overflow)),
                      ('replies', replies('r')), ('second', replies('s')), ('tail', tail())]:
        files[PAGES[key] + '_https_-_www.youtube.com_youtubei_v1_nextprettyPrint=false.dump'] = json.dumps(data)
    for name, value in files.items():
        (directory / name).write_text(value, encoding='utf-8')


def check(exe, folder, case, args, order, parents, children, requests):
    result = run(exe, folder, args)
    assert result.returncode == 0 and 'Unable to load' not in result.stderr, (case, result.stderr)
    assert 'Sorting comments by ' + order in result.stdout, case
    seen = [key for key, digest in PAGES.items() if digest in result.stdout]
    assert order in seen and ('new' if order == 'top' else 'top') not in seen
    rows = json.loads(result.stdout.splitlines()[-1])['comments']
    assert rows[0]['text'] == order.upper() and sum(r['id'] == order.upper() for r in rows) == 1
    counts = (sum(r['parent'] == 'root' for r in rows), sum(r['parent'] != 'root' for r in rows),
              len({'replies', 'second'}.intersection(seen)))
    assert counts == (parents, children, requests), (case, counts, seen)
    print(case, order, 'parents/replies/reply-pages', *counts, 'tail', 'tail' in seen, flush=True)


def main(exe, root):
    import hashlib
    digest = hashlib.sha256(Path(exe).read_bytes()).hexdigest()
    if digest not in ('ac8abef21e2c2a6a341cff7969b05497aad40390b22beb5ab1bd1cdcf8792df5',
                      '4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6'):
        raise ValueError('Expected a reviewed Windows executable')
    root.mkdir()
    normal, overflow = root / 'normal', root / 'overflow'
    create(normal, False)
    create(overflow, True)
    top, new, cap = 'comment_sort=top', 'comment_sort=new', 'max_comments=25,25,25,2,2'
    check(exe, normal, 'unset', [], 'new', 112, 8, 1)
    check(exe, normal, 'legacy', ['max_comments=100,100,100,5,2'], 'new', 93, 7, 1)
    check(exe, normal, 'combined', [top + ';' + cap], 'top', 21, 4, 1)
    check(exe, normal, 'parents-only', [new + ';max_comments=25,25,0,0,1'], 'new', 25, 0, 0)
    check(exe, normal, 'one', ['max_comments=1,1,1,2,2'], 'new', 1, 0, 0)
    check(exe, normal, 'parents', ['max_comments=25,1,25,2,2'], 'new', 1, 2, 0)
    check(exe, normal, 'reply-total', ['max_comments=25,25,3,5,2'], 'new', 22, 3, 1)
    check(exe, normal, 'same-key', [top + ';' + new + ';' + cap], 'new', 21, 4, 1)
    check(exe, normal, 'reverse-key', [new + ';' + top + ';' + cap], 'top', 21, 4, 1)
    check(exe, normal, 'replace-sort', [top, cap], 'new', 21, 4, 1)
    check(exe, normal, 'replace-cap', [cap, top], 'top', 112, 8, 1)
    check(exe, overflow, 'embedded-plus-page', [top + ';' + cap], 'top', 17, 8, 2)
    check(exe, overflow, 'zero-depth-two', ['max_comments=25,25,0,0,2'], 'new', 21, 4, 0)
    check(exe, overflow, 'depth-one', ['max_comments=25,25,25,2,1'], 'new', 25, 0, 0)


if __name__ == '__main__':
    main(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
