#!/usr/bin/env python3
"""Minimal ISO helper: extract all files, or rebuild a remastered ISO preserving boot."""
import os, sys, json
from pycdlib import PyCdlib

cmd = sys.argv[1]

if cmd == 'extract':
    src, dst = sys.argv[2], sys.argv[3]
    os.makedirs(dst, exist_ok=True)
    iso = PyCdlib(); iso.open(src)
    count = 0
    for root, dirs, files in iso.walk(iso_path='/'):
        for name in files:
            iso_path = (root.rstrip('/') + '/' + name)
            local = os.path.join(dst, iso_path.lstrip('/').replace(';1', '').replace('/', os.sep))
            os.makedirs(os.path.dirname(local), exist_ok=True)
            iso.get_file_from_iso(local, iso_path=iso_path)
            count += 1
    print(f'extracted {count} files')
    sys.exit(0)

if cmd == 'rebuild':
    src, dst, mapping_json = sys.argv[2], sys.argv[3], sys.argv[4]
    mapping = json.load(open(mapping_json))
    iso = PyCdlib(); iso.open(src)
    for iso_path, local in mapping.items():
        if not os.path.exists(local):
            sys.exit(f'missing replacement: {local}')
        rr_name = iso_path.rsplit('/', 1)[-1].replace(';1', '')
        try:
            iso.rm_file(iso_path=iso_path, rr_name=rr_name)
        except Exception:
            pass
        iso.add_file(local, iso_path=iso_path, rr_name=rr_name)
    # pycdlib can fail to reshuffle an isohybrid EFI table after file replacement.
    iso.isohybrid_mbr = None
    with open(dst, 'wb') as fp:
        iso.write_fp(fp)
    print(f'wrote {dst} with {len(mapping)} replacements')
    sys.exit(0)

sys.exit('usage: iso.py extract|rebuild ...')
