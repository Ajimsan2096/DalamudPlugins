#!/usr/bin/env python3
"""Checks the interface texts of the plugins written with T()/TF() (Mod Curator and Skin Studio).

Every text is written twice, T("English", "Español") or TF("English {0}", "Español {0}", args). This reports pairs
whose placeholders ({0}, {1:0.00}…) differ, and pairs with an empty side.
It also checks each plugin's German, French and Japanese tables (src/<Plugin>/Localization/*.json, keyed by the
English text): a translation whose placeholders differ is a problem; an English text with no translation is only counted,
because it shows in English until someone translates it.
Usage: python3 scripts/check_plugin_text.py [Plugin ...]   (default: ModCurator SkinStudio; exit code 1 when something
needs fixing)
"""
import json
import os
import re
import sys

SRC = os.path.join(os.path.dirname(__file__), '..', 'src')
PLUGINS = sys.argv[1:] or ['ModCurator', 'SkinStudio']
LITERAL = r'"(?:[^"\\]|\\.)*"'
# A text may be several literals joined with + (long tour texts): the key is the whole text.
STRING = r'(' + LITERAL + r'(?:\s*\+\s*' + LITERAL + r')*)'
PAIR = re.compile(r'\bTF?\(\s*' + STRING + r'\s*,\s*' + STRING, re.S)


def joined(source):
    """The text of literals joined with +, still escaped."""
    return ''.join(re.findall(r'"((?:[^"\\]|\\.)*)"', source))
HOLE = re.compile(r'\{(\d+)(?:[:,][^}]*)?\}')


def holes(text):
    return sorted(set(HOLE.findall(text)))


def unescape(text):
    return re.sub(r'\\(u[0-9a-fA-F]{4}|.)',
                  lambda m: chr(int(m.group(1)[1:], 16)) if m.group(1)[0] == 'u' and len(m.group(1)) == 5
                  else {'n': '\n', 't': '\t', 'r': '\r', '0': '\0'}.get(m.group(1), m.group(1)), text)


def check(plugin):
    """Problems found in one plugin."""
    ROOT = os.path.join(SRC, plugin)
    print(f'== {plugin}')
    english = set()


    problems = 0
    pairs = 0
    for folder, _, files in os.walk(ROOT):
        if os.sep + 'obj' in folder or os.sep + 'bin' in folder:
            continue
        for name in files:
            if not name.endswith('.cs'):
                continue
            path = os.path.join(folder, name)
            src = open(path, encoding='utf-8').read()
            for m in PAIR.finditer(src):
                pairs += 1
                en, es = joined(m.group(1)), joined(m.group(2))
                english.add(unescape(en))
                line = src.count('\n', 0, m.start()) + 1
                where = f'{os.path.relpath(path, ROOT)}:{line}'
                if not en.strip() or not es.strip():
                    print(f'{where}: empty text')
                    problems += 1
                elif holes(en) != holes(es):
                    print(f'{where}: placeholders differ: {holes(en)} vs {holes(es)}\n    en: {en}\n    es: {es}')
                    problems += 1

    for lang in ('de', 'fr', 'ja'):
        path = os.path.join(ROOT, 'Localization', lang + '.json')
        table = json.load(open(path, encoding='utf-8')) if os.path.exists(path) else {}
        for en, text in table.items():
            if holes(en) != holes(text):
                print(f'Localization/{lang}.json: placeholders differ: {holes(en)} vs {holes(text)}\n    en: {en}\n    {lang}: {text}')
                problems += 1
        missing = sorted(english - table.keys())
        unused = len(table.keys() - english)
        print(f'{lang}: {len(english) - len(missing)}/{len(english)} translated, {unused} no longer used')
        for en in missing[:5]:
            print(f'    not translated: {en[:90]}')


    print(f'{pairs} text pairs checked, {problems} problems')
    return problems


total = sum(check(p) for p in PLUGINS)
sys.exit(1 if total else 0)
