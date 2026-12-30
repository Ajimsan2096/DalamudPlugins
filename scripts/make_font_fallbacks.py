#!/usr/bin/env python3
"""Writes src/SkinStudio/Assets/FontFallbacks.txt: which Noto family of Fontsource writes each part of Unicode.

Body Studio uses it for the characters the chosen font doesn't have. One family per line, "id<TAB>ranges" in hexadecimal,
in the order they are tried. A family only says here what it may have: the plugin looks in the font itself afterwards.
Chinese, Japanese and Korean are not in the file, because which one is right depends on the text (see FontFallbacks.cs).
Usage: python3 scripts/make_font_fallbacks.py   (needs internet; only when Fontsource adds scripts)
"""
import concurrent.futures
import json
import os
import urllib.request

API = 'https://api.fontsource.org/v1/fonts'
OUT = os.path.join(os.path.dirname(__file__), '..', 'src', 'SkinStudio', 'Assets', 'FontFallbacks.txt')
FIRST = ['noto-sans', 'noto-sans-arabic', 'noto-sans-hebrew', 'noto-sans-devanagari', 'noto-sans-armenian', 'noto-sans-syriac', 'noto-sans-coptic',
         'noto-serif-tibetan', 'noto-serif-tangut', 'noto-serif-khitan-small-script']
LAST = ['noto-sans-symbols', 'noto-emoji', 'noto-sans-symbols-2', 'noto-sans-math', 'noto-music', 'noto-znamenny-musical-notation', 'dejavu-sans']
# What Fontsource doesn't say: these come in a single file with everything.
MORE = {'dejavu-sans': [(0x2010, 0x2BFF)], 'noto-sans-math': [(0x2100, 0x22FF), (0x27C0, 0x27EF), (0x2900, 0x2AFF), (0x1D400, 0x1D7FF), (0x1EE00, 0x1EEFF)]}
CJK = {'noto-sans-jp', 'noto-sans-kr', 'noto-sans-sc', 'noto-sans-tc', 'noto-sans-hk'}
OTHER = ('-ui', '-unjoined', '-looped', '-display', '-mono', '-eastern', '-western', '-cypro', '-n-ko', '-phagspa')
COMMON = {'latin', 'latin-ext', 'vietnamese', 'extra', 'math', 'symbols', 'greek', 'greek-ext', 'cyrillic', 'cyrillic-ext'}


def get(url):
    for _ in range(4):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'curl/8'}), timeout=30) as r:
                return json.load(r)
        except OSError as e:
            error = e
    raise error


def ranges(text):
    for part in text.replace(' ', '').split(','):
        a, _, b = part.removeprefix('U+').partition('-')
        yield (int(a.replace('?', '0'), 16), int((b or a).replace('?', 'F'), 16))


def merged(parts):
    out = []
    for a, b in sorted(parts):
        if out and a <= out[-1][1] + 1:
            out[-1][1] = max(out[-1][1], b)
        else:
            out.append([a, b])
    return out


def main():
    ids = [f['id'] for f in get(API)]
    rest = sorted(i for i in ids if i.startswith('noto-sans-') and i not in CJK and i not in LAST and not i.endswith(OTHER))
    order = [i for i in FIRST + rest + LAST if i in ids]
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        fonts = dict(zip(order, pool.map(lambda i: get(f'{API}/{i}'), order)))
    lines = []
    for i in order:
        everything = i in FIRST[:1] or i in LAST
        parts = [r for key, text in fonts[i]['unicodeRange'].items() if everything or key not in COMMON for r in ranges(text)]
        if not everything:
            # Punctuation and marks shared by many scripts say nothing about which one to use.
            parts = [(a, b) for a, b in parts if a >= 0x370 and not 0x1CD0 <= a <= 0x1CFF and not 0x2000 <= a <= 0x2BFF and not 0xFE00 <= a <= 0xFE2F]
        parts += MORE.get(i, [])
        if parts:
            lines.append(i + '\t' + ','.join(f'{a:X}' if a == b else f'{a:X}-{b:X}' for a, b in merged(parts)))
    with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(lines) + '\n')
    print(f'{len(lines)} families')


if __name__ == '__main__':
    main()
