#!/usr/bin/env python3
"""Rebuild every system app package from its sources.

For each system-apps/<name>/ with app.html, app.css and app.js:
  - ui.css = shared/design.css + the app's own css
  - the <name>.asaapp wrapper fields (privilege, system, permissions, ...) are
    preserved from the existing package
  - manifest.json is refreshed from the same sources

Usage: python3 system-apps/build-all.py [name ...]
"""
import glob
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
APPS = os.path.join(ROOT, "system-apps")
SHARED = open(os.path.join(APPS, "shared", "design.css"), encoding="utf-8").read()

wanted = set(sys.argv[1:])
rebuilt, skipped = [], []
for app_dir in sorted(glob.glob(os.path.join(APPS, "*"))):
    if not os.path.isdir(app_dir):
        continue
    name = os.path.basename(app_dir)
    if name == "shared" or (wanted and name not in wanted):
        continue
    html = os.path.join(app_dir, "app.html")
    css = os.path.join(app_dir, "app.css")
    js = os.path.join(app_dir, "app.js")
    if not all(os.path.exists(p) for p in (html, css, js)):
        skipped.append(name)
        continue

    pkg_path = os.path.join(app_dir, name + ".asaapp")
    if os.path.exists(pkg_path):
        pkg = json.load(open(pkg_path, encoding="utf-8"))
    else:
        pkg = {"format": "asaasinator-app", "version": 2,
               "exportedAt": "2026-12-16T00:00:00.0000000Z", "name": name, "tier": "free",
               "privilege": 0, "system": True, "permissions": []}

    manifest = pkg.get("manifest") or {}
    manifest.setdefault("appId", name)
    manifest.setdefault("appName", name)
    manifest.setdefault("theme", "midnight")
    manifest.setdefault("dataSource", {"type": "NONE", "url": "", "selectorOrRegex": ""})
    manifest["ui"] = {
        "html": open(html, encoding="utf-8").read(),
        "css": SHARED + "\n" + open(css, encoding="utf-8").read(),
        "js": open(js, encoding="utf-8").read(),
    }
    pkg["manifest"] = manifest
    json.dump(pkg, open(pkg_path, "w", encoding="utf-8", newline="\n"), ensure_ascii=False)
    json.dump(manifest, open(os.path.join(app_dir, "manifest.json"), "w", encoding="utf-8", newline="\n"),
              ensure_ascii=False, indent=2)
    rebuilt.append(name)

print("rebuilt:", ", ".join(rebuilt))
if skipped:
    print("skipped (no app.html/app.css/app.js):", ", ".join(skipped))
