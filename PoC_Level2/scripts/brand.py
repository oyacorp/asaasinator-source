#!/usr/bin/env python3
"""Render the PoC Level 2 kiosk branding from flavor.env into the rootfs."""
import json
import os
import re
import sys

here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
rootfs, outdir = sys.argv[1], sys.argv[2]
values = {}
with open(os.path.join(here, 'flavor.env'), encoding='utf-8') as f:
    for line in f:
        line = line.strip()
        if not line or line.startswith('#') or '=' not in line:
            continue
        key, value = line.split('=', 1)
        values[key.strip()] = value.strip().strip('"')

pattern = re.compile(r'\$\{([A-Z_][A-Z0-9_]*)\}')


def render(name, target, mode=None):
    with open(os.path.join(here, 'templates', name + '.tmpl'), encoding='utf-8') as f:
        text = f.read()
    text = pattern.sub(lambda m: values.get(m.group(1), m.group(0)), text)
    os.makedirs(os.path.dirname(target), exist_ok=True)
    with open(target, 'w', encoding='utf-8', newline='\n') as f:
        f.write(text)
    if mode is not None:
        os.chmod(target, mode)
    try:
        label = os.path.relpath(target, rootfs)
    except ValueError:
        label = target
    print('branded', label)


render('isolinux.cfg', os.path.join(outdir, 'isolinux.cfg'))
render('bootlocal.sh', os.path.join(rootfs, 'opt', 'bootlocal.sh'), 0o755)
os_release = os.path.join(rootfs, 'etc', 'os-release')
render('os-release', os_release)
site_config = os.path.join(here, '..', 'config', 'site.json')
try:
    show_repo = json.load(open(site_config, encoding='utf-8')).get('SHOW_REPO_LINK') is True
except (OSError, ValueError):
    show_repo = False
if not show_repo:
    lines = open(os_release, encoding='utf-8').read().splitlines()
    with open(os_release, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(line for line in lines if not line.startswith('HOME_URL=')) + '\n')
render('issue', os.path.join(rootfs, 'etc', 'issue'))
render('motd', os.path.join(rootfs, 'etc', 'motd'))

wallpaper = values['WALLPAPER'].lstrip('/')
source = os.path.join(here, '..', 'os', 'common', 'overlay', 'usr', 'share', 'backgrounds', 'aios-wallpaper.jpg')
if os.path.isfile(source):
    target = os.path.join(rootfs, wallpaper)
    os.makedirs(os.path.dirname(target), exist_ok=True)
    with open(source, 'rb') as src, open(target, 'wb') as dst:
        dst.write(src.read())
    print('branded', wallpaper)
else:
    print('wallpaper source missing:', source)
