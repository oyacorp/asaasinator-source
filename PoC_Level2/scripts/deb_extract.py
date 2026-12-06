#!/usr/bin/env python3
"""Extract a .deb data payload into a directory using only stdlib."""
import io, os, sys, tarfile, gzip, lzma, bz2

deb, dst = sys.argv[1], sys.argv[2]
b = open(deb,'rb').read(); off = 8
while off + 60 <= len(b):
    name = b[off:off+16].split(b'\0')[0].decode(errors='replace').strip()
    size = int(b[off+48:off+58].decode().strip() or '0')
    content = b[off+60:off+60+size]
    off += 60 + size + (size % 2)
    if name.startswith('data.tar'):
        if name.endswith('.gz'): content = gzip.decompress(content)
        elif name.endswith('.xz'): content = lzma.decompress(content)
        elif name.endswith('.bz2'): content = bz2.decompress(content)
        os.makedirs(dst, exist_ok=True)
        with tarfile.open(fileobj=io.BytesIO(content), mode='r:') as tf:
            for m in tf.getmembers():
                n = m.name
                if any(p in n for p in ('/usr/share/man/', '/usr/share/doc/', '/usr/share/perl/', '/usr/lib/perl/', ':')):
                    continue
                if m.issym() or m.islnk():
                    continue
                if not (m.isfile() or m.isdir()):
                    continue
                tf.extract(m, dst, filter='data')
        print('extracted', os.path.basename(deb))
        sys.exit(0)
sys.exit('no data.tar in ' + deb)
