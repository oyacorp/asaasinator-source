#!/usr/bin/env python3
"""Download a pinned artifact and verify its SHA-256 (or SHA-512)."""
import hashlib, os, sys, urllib.request

url, out, expected = sys.argv[1], sys.argv[2], sys.argv[3]
algo = 'sha512' if len(expected) == 128 else 'sha256'
os.makedirs(os.path.dirname(out) or '.', exist_ok=True)
if not os.path.exists(out):
    print(f'fetching {url}')
    urllib.request.urlretrieve(url, out)
h = hashlib.new(algo, open(out, 'rb').read()).hexdigest()
if h.lower() != expected.lower():
    os.remove(out)
    sys.exit(f'CHECKSUM MISMATCH {out}: {h} != {expected}')
print(f'verified {os.path.basename(out)} {algo}={h}')
