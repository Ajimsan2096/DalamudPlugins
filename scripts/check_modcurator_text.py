#!/usr/bin/env python3
"""Checks Mod Curator's interface texts.

Every text is written twice, T("English", "Español") or TF("English {0}", "Español {0}", args). This reports pairs
whose placeholders ({0}, {1:0.00}…) differ, and pairs with an empty side.
Usage: python3 scripts/check_modcurator_text.py   (exit code 1 when something needs fixing)
"""
import os
import re
import sys

ROOT = os.path.join(os.path.dirname(__file__), '..', 'src', 'ModCurator')
STRING = r'"((?:[^"\\]|\\.)*)"'
PAIR = re.compile(r'\bTF?\(\s*' + STRING + r'\s*,\s*' + STRING, re.S)
HOLE = re.compile(r'\{(\d+)(?:[:,][^}]*)?\}')


def holes(text):
    return sorted(set(HOLE.findall(text)))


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
            en, es = m.group(1), m.group(2)
            line = src.count('\n', 0, m.start()) + 1
            where = f'{os.path.relpath(path, ROOT)}:{line}'
            if not en.strip() or not es.strip():
                print(f'{where}: empty text')
                problems += 1
            elif holes(en) != holes(es):
                print(f'{where}: placeholders differ: {holes(en)} vs {holes(es)}\n    en: {en}\n    es: {es}')
                problems += 1

print(f'{pairs} text pairs checked, {problems} problems')
sys.exit(1 if problems else 0)
