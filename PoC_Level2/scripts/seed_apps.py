#!/usr/bin/env python3
"""Seed the aSaaSinator SQLite store with the three shipped example apps."""
import json, os, sqlite3, sys, datetime

db_path, examples_dir = sys.argv[1], sys.argv[2]
names = ['weather-now', 'game-releases', 'crypto-pulse-instinct']
os.makedirs(os.path.dirname(db_path), exist_ok=True)
con = sqlite3.connect(db_path)
con.executescript('''
CREATE TABLE IF NOT EXISTS asa_apps (
  name TEXT PRIMARY KEY, app_id TEXT NOT NULL, display_name TEXT NOT NULL,
  manifest_json TEXT NOT NULL, source TEXT DEFAULT 'local', tier TEXT DEFAULT 'free',
  version INTEGER DEFAULT 1, published INTEGER DEFAULT 0,
  created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS asa_settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS asa_fetch_events (
  id INTEGER PRIMARY KEY AUTOINCREMENT, source_type TEXT NOT NULL, host TEXT NOT NULL,
  model_id TEXT DEFAULT '', app_id TEXT DEFAULT '', success INTEGER NOT NULL,
  elapsed_ms INTEGER NOT NULL, timestamp TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS asa_app_versions (
  name TEXT NOT NULL, version INTEGER NOT NULL, manifest_json TEXT NOT NULL,
  created_at TEXT NOT NULL, PRIMARY KEY(name, version));
CREATE TABLE IF NOT EXISTS asa_feed_grants (
  id TEXT PRIMARY KEY, name TEXT NOT NULL, source_app TEXT NOT NULL, dest_app TEXT NOT NULL,
  fields_json TEXT NOT NULL, source_approved INTEGER DEFAULT 0, dest_approved INTEGER DEFAULT 0,
  revoked INTEGER DEFAULT 0, created_at TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS asa_feed_payloads (
  grant_id TEXT PRIMARY KEY, payload TEXT NOT NULL, updated_at TEXT NOT NULL);
''')
now = datetime.datetime.now(datetime.timezone.utc).isoformat().replace('+00:00', 'Z')
for name in names:
    path = os.path.join(examples_dir, name + '.asaapp')
    package = json.load(open(path, encoding='utf-8'))
    manifest = package['manifest']
    con.execute('INSERT OR REPLACE INTO asa_apps VALUES (?,?,?,?,?,?,?,?,?,?)', (
        name, manifest.get('appId', name), manifest.get('appName', name),
        json.dumps(manifest, ensure_ascii=False), 'example', 'free', 1, 0, now, now))
    con.execute('INSERT OR REPLACE INTO asa_app_versions VALUES (?,?,?,?)', (name, 1, json.dumps(manifest, ensure_ascii=False), now))

settings = {
    'language': 'en', 'theme': 'browser', 'mountMode': 'iframe', 'activeTab': 'workbench',
    'browserLastUrl': 'http://localhost:11434/', 'streaming': 'True'
}
for k, v in settings.items():
    con.execute('INSERT OR REPLACE INTO asa_settings VALUES (?,?)', (k, v))
con.commit(); con.close()
print('seeded', len(names), 'apps into', db_path)
