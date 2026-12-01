#!/usr/bin/env python3
"""Extract a tar.gz on Windows without needing symlink privileges."""
import os, sys, tarfile

archive, dst, strip = sys.argv[1], sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 0
os.makedirs(dst, exist_ok=True)
with tarfile.open(archive, 'r:gz') as tf:
    members = tf.getmembers()
    for m in members:
        parts = m.name.split('/')
        rel = '/'.join(parts[strip:]) if strip else m.name
        if not rel: continue
        target = os.path.join(dst, rel.replace('/', os.sep))
        if m.isfile():
            os.makedirs(os.path.dirname(target) or dst, exist_ok=True)
            with open(target, 'wb') as f: f.write(tf.extractfile(m).read())

with tarfile.open(archive, 'r:gz') as tf:
    for m in tf.getmembers():
        if not (m.issym() or m.islnk()): continue
        parts = m.name.split('/'); rel = '/'.join(parts[strip:]) if strip else m.name
        link = m.linkname
        if link.startswith('/'): continue
        if strip:
            lp = link.split('/')
            link = '/'.join(lp[strip:]) if len(lp) > strip else link
        target = os.path.join(dst, rel.replace('/', os.sep))
        source = os.path.normpath(os.path.join(os.path.dirname(target), link))
        if os.path.exists(source):
            os.makedirs(os.path.dirname(target) or dst, exist_ok=True)
            with open(source,'rb') as a, open(target,'wb') as b: b.write(a.read())
print('extracted', os.path.basename(archive))
