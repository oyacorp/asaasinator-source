#!/usr/bin/env python3
"""Fixture tests for scripts/catalog.py (no third-party dependencies)."""
import json, os, shutil, subprocess, sys, tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CAT = os.path.join(ROOT, "scripts", "catalog.py")
SEED = os.path.join(ROOT, "catalog", "capability-catalog.v1.json")
passed = failed = 0

def run(*args, cwd=None):
    return subprocess.run([sys.executable, CAT, *args], capture_output=True, text=True, cwd=cwd)

def check(name, ok, detail=""):
    global passed, failed
    if ok: passed += 1; print(f"PASS  {name}")
    else: failed += 1; print(f"FAIL  {name}\n      {detail}")

def fixture(mutator):
    data = json.load(open(SEED, encoding="utf-8"))
    mutator(data)
    fd, path = tempfile.mkstemp(suffix=".json"); os.close(fd)
    json.dump(data, open(path, "w", encoding="utf-8"))
    return path

def main():
    base = json.load(open(SEED, encoding="utf-8"))

    r = run("validate", SEED)
    check("seed validates", r.returncode == 0, r.stdout + r.stderr)

    def dup(data): data["entries"][1]["id"] = data["entries"][0]["id"]
    def dup_offer(data): data["entries"][1]["offerId"] = data["entries"][0]["offerId"]
    def bad_enum(data): data["entries"][0]["capabilities"]["imageInput"]["state"] = "maybe"
    def bad_kind(data): data["entries"][0]["kind"] = "model-ish"
    def bad_url(data): data["entries"][0]["provenance"][0]["sourceUrl"] = "http://insecure.example/"
    def future(data): data["entries"][0]["provenance"][0]["checkedDate"] = "2999-01-01"
    def no_prov(data): data["entries"][0]["provenance"] = []; data["entries"][0]["capabilities"]["toolCalling"]["state"] = "documented"
    def conflict(data): data["entries"][0]["access"]["classification"] = "free"; data["entries"][0]["access"]["requiresCredits"] = True
    def no_unit(data): data["entries"][0]["limits"][0]["unit"] = ""
    def tested_no_evidence(data):
        data["entries"][0]["compatibility"] = {"state": "tested", "testedAppVersions": [], "platformVersions": []}
    def bad_schema(data): data["schemaVersion"] = "v1"

    cases = [
        ("duplicate id rejected", dup), ("duplicate offer rejected", dup_offer),
        ("unknown enum rejected", bad_enum), ("unknown kind rejected", bad_kind),
        ("http provenance rejected", bad_url), ("future evidence date rejected", future),
        ("documented without provenance rejected", no_prov),
        ("free + credits conflict rejected", conflict),
        ("limit without unit rejected", no_unit),
        ("tested compatibility without app version rejected", tested_no_evidence),
        ("non-semver schema rejected", bad_schema),
    ]
    for name, mut in cases:
        path = fixture(mut)
        try:
            r = run("validate", path)
            check(name, r.returncode == 1, r.stdout)
        finally: os.unlink(path)

    # Oversized file.
    fd, big = tempfile.mkstemp(suffix=".json"); os.close(fd)
    with open(SEED, encoding="utf-8") as src, open(big, "w", encoding="utf-8") as dst:
        dst.write(src.read() + " " * (2 * 1024 * 1024))
    try:
        r = run("validate", big)
        check("oversized catalog rejected", r.returncode == 1, r.stdout)
    finally: os.unlink(big)

    # Update: a valid candidate replaces last-known-good; an invalid one is quarantined.
    with tempfile.TemporaryDirectory() as tmp:
        catalog = os.path.join(tmp, "catalog"); os.makedirs(catalog)
        shutil.copy2(SEED, os.path.join(catalog, "capability-catalog.v1.json"))
        shutil.copy2(SEED, os.path.join(catalog, "last-known-good.v1.json"))
        os.makedirs(os.path.join(tmp, "scripts"))
        script = os.path.join(tmp, "scripts", "catalog.py"); shutil.copy2(CAT, script)
        good = json.load(open(SEED, encoding="utf-8"))
        good["datasetVersion"] = "2026.12.2"
        good_path = os.path.join(tmp, "good.json"); json.dump(good, open(good_path, "w", encoding="utf-8"))
        r = subprocess.run([sys.executable, script, "update", good_path], capture_output=True, text=True, cwd=tmp)
        lkg = json.load(open(os.path.join(catalog, "last-known-good.v1.json"), encoding="utf-8"))
        check("valid update replaces last-known-good", r.returncode == 0 and lkg["datasetVersion"] == "2026.12.2", r.stdout)

        bad = json.load(open(SEED, encoding="utf-8")); bad["entries"][0]["kind"] = "nope"
        bad_path = os.path.join(tmp, "bad.json"); json.dump(bad, open(bad_path, "w", encoding="utf-8"))
        r = subprocess.run([sys.executable, script, "update", bad_path], capture_output=True, text=True, cwd=tmp)
        lkg = json.load(open(os.path.join(catalog, "last-known-good.v1.json"), encoding="utf-8"))
        quarantined = os.path.isdir(os.path.join(catalog, "quarantine")) and os.listdir(os.path.join(catalog, "quarantine"))
        check("invalid update quarantined, LKG kept", r.returncode == 1 and lkg["datasetVersion"] == "2026.12.2" and quarantined, r.stdout)

    # Diff reports an access change.
    changed = json.load(open(SEED, encoding="utf-8"))
    changed["entries"][0]["access"]["classification"] = "credits"
    fd, path = tempfile.mkstemp(suffix=".json"); os.close(fd)
    json.dump(changed, open(path, "w", encoding="utf-8"))
    try:
        r = run("diff", SEED, path)
        check("diff reports access change", r.returncode == 0 and "access account -> credits" in r.stdout, r.stdout)
    finally: os.unlink(path)

    print(f"\nRESULT: {passed} passed, {failed} failed")
    return 0 if failed == 0 else 1

if __name__ == "__main__":
    sys.exit(main())
