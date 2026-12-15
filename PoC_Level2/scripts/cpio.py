#!/usr/bin/env python3
"""Minimal newc cpio unpack/pack for Tiny Core rootfs.gz."""
import os, sys, stat, gzip, json

MAGIC = b'070701'
FIELDS = ('ino','mode','uid','gid','nlink','mtime','filesize','devmajor','devminor','rdevmajor','rdevminor','namesize','check')

def align4(n): return (n + 3) & ~3

def unpack(gz_path, dst):
    os.makedirs(dst, exist_ok=True)
    data = gzip.decompress(open(gz_path,'rb').read())
    off = 0
    while off + 110 <= len(data):
        if data[off:off+6] != MAGIC:
            raise SystemExit(f'bad cpio magic at {off}')
        vals = {}
        pos = off + 6
        for f in FIELDS:
            vals[f] = int(data[pos:pos+8], 16); pos += 8
        name_end = data.index(b'\0', pos)
        name = data[pos:name_end].decode('utf-8', 'replace')
        data_start = align4(name_end + 1)
        payload = data[data_start:data_start+vals['filesize']]
        off = align4(data_start + vals['filesize'])
        if name == 'TRAILER!!!': break
        target = os.path.join(dst, name.lstrip('/'))
        if name.endswith('/'):
            os.makedirs(target, exist_ok=True); continue
        os.makedirs(os.path.dirname(target) or dst, exist_ok=True)
        mode = vals['mode']
        if stat.S_ISLNK(mode):
            # Windows cannot create symlinks; keep them in a manifest and restore at pack time.
            mf = os.path.join(dst, '.cpio-symlinks.json')
            syms = json.load(open(mf)) if os.path.exists(mf) else {}
            syms[name.lstrip('/')] = payload.decode()
            json.dump(syms, open(mf, 'w'))
            continue
        elif stat.S_ISDIR(mode):
            os.makedirs(target, exist_ok=True)
        else:
            with open(target,'wb') as f: f.write(payload)
            try: os.chmod(target, stat.S_IMODE(mode))
            except OSError: pass
            # Windows filesystems lose Unix mode bits; keep them for pack time.
            mf = os.path.join(dst, '.cpio-modes.json')
            modes = json.load(open(mf)) if os.path.exists(mf) else {}
            modes[name.lstrip('/')] = mode
            json.dump(modes, open(mf, 'w'))

def pack(src, gz_path):
    out = bytearray(); ino = 1
    mode_file = os.path.join(src, '.cpio-modes.json')
    modes = json.load(open(mode_file)) if os.path.exists(mode_file) else {}

    def is_executable(rel):
        return (rel in ('init', 'opt/bootlocal.sh', 'opt/asaasinator/bin/aSaaSinator')
                or rel.startswith(('bin/', 'sbin/', 'usr/bin/', 'usr/sbin/', 'usr/local/bin/'))
                or rel.endswith('.start'))

    def write(name, mode, payload=b''):
        nonlocal ino
        nb = name.encode() + b'\0'
        values = [ino, mode, 0, 0, 1, 0, len(payload), 0, 0, 0, 0, len(nb), 0]
        header = MAGIC + b''.join(f'{v:08X}'.encode() for v in values)
        out.extend(header + nb)
        out.extend(b'\0' * (align4(len(header)+len(nb)) - len(header)-len(nb)))
        out.extend(payload)
        out.extend(b'\0' * (align4(len(payload)) - len(payload)))
        ino += 1
    for root, dirs, files in os.walk(src):
        for d in dirs:
            p = os.path.join(root,d); rel = os.path.relpath(p,src).replace(os.sep,'/')+'/'
            write(rel, 0o040755)
        for f in files:
            p = os.path.join(root,f); rel = os.path.relpath(p,src).replace(os.sep,'/')
            if os.path.islink(p):
                write(rel, 0o120777, os.readlink(p).encode())
            else:
                original = modes.get(rel, 0)
                if stat.S_IFMT(original) == stat.S_IFREG:
                    mode = original
                else:
                    mode = 0o100755 if is_executable(rel) else 0o100644
                write(rel, mode, open(p,'rb').read())
    symfile = os.path.join(src, '.cpio-symlinks.json')
    if os.path.exists(symfile):
        for name, target in json.load(open(symfile)).items():
            write(name, 0o120777, target.encode())
    write('TRAILER!!!', 0)
    with gzip.open(gz_path,'wb') as f: f.write(out)

if sys.argv[1] == 'unpack': unpack(sys.argv[2], sys.argv[3])
elif sys.argv[1] == 'pack': pack(sys.argv[2], sys.argv[3])
else: sys.exit('usage: cpio.py unpack|pack ...')
