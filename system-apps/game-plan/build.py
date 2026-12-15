#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Build/check the native Game Plan bundle. No host files are touched."""
import argparse
import json
from pathlib import Path

HERE = Path(__file__).resolve().parent
PARSER = argparse.ArgumentParser(description=__doc__)
PARSER.add_argument('--check', action='store_true', help='check the generated files without rewriting them')
PARSER.add_argument('--preview-html', type=Path, help='also write a local browser preview (outside the system bundle)')
ARGS = PARSER.parse_args()

manifest = {
    'appId': 'game-plan',
    'appName': 'Game Plan',
    'theme': 'inherit',
    'dataSource': {'type': 'NONE', 'url': '', 'selectorOrRegex': ''},
    'ui': {ext: (HERE / f'app.{ext}').read_text(encoding='utf-8') for ext in ('html', 'css', 'js')},
}
package = {
    'format': 'asaasinator-app',
    'version': 1,
    'exportedAt': '2026-12-11T00:00:00.0000000Z',
    'name': 'game-plan',
    'tier': 'free',
    'privilege': 1,
    'system': True,
    'description': 'Game Plan (built-in aSaaSinator project workspace)',
    'permissions': ['sysCall:browserOpen'],
    'manifest': manifest,
}
for name, data in [('manifest.json', manifest), ('package.json', package), ('game-plan.asaapp', package)]:
    path = HERE / name
    text = json.dumps(data, ensure_ascii=False, indent=2) + '\n'
    if ARGS.check:
        if not path.is_file() or path.read_text(encoding='utf-8') != text:
            PARSER.exit(1, f'{name} is stale; run build.py\n')
    else:
        path.write_text(text, encoding='utf-8', newline='\n')
if ARGS.preview_html:
    ui = manifest['ui']
    js = ui['js'] + '\n' + (HERE / 'preview.js').read_text(encoding='utf-8')
    if '</script' in js.lower():
        PARSER.exit(1, 'Preview script contains a closing script delimiter\n')
    css = ui['css'] + '\nbody{margin:0;background:#101e25}#app-root .gp-preview-label{padding:8px 10px;margin:0 0 18px;background:#1d3440;border:1px solid #4b6770;border-radius:7px;color:#c6dadf;font:700 11px monospace}'
    html = ('<!doctype html>\n<html lang="en"><head><meta charset="utf-8">'
            '<meta name="viewport" content="width=device-width,initial-scale=1">'
            '<title>Game Plan | Browser preview</title><style>' + css + '</style></head><body>'
            + ui['html'] + '<script>\n' + js + '\n</script></body></html>\n')
    ARGS.preview_html.write_text(html, encoding='utf-8', newline='\n')
    print(f'Browser preview written to {ARGS.preview_html}')
print('Game Plan bundle matches source' if ARGS.check else 'Built game-plan.asaapp')
