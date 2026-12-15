#!/usr/bin/env python3
"""Capability catalog tool: validate, update (quarantine), diff.

One versioned artifact is shared by the product site and aSaaSinator.
No third-party dependencies.

  python3 scripts/catalog.py validate catalog/capability-catalog.v1.json
  python3 scripts/catalog.py update   catalog/candidate.json
  python3 scripts/catalog.py diff     catalog/capability-catalog.v1.json catalog/candidate.json
"""
import json, sys, os, re, shutil, datetime

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CATALOG = os.path.join(ROOT, "catalog")
CURRENT = os.path.join(CATALOG, "capability-catalog.v1.json")
LKG = os.path.join(CATALOG, "last-known-good.v1.json")
QUARANTINE = os.path.join(CATALOG, "quarantine")

MAX_BYTES = 2 * 1024 * 1024
STATES = {"unknown", "unsupported", "documented", "tested", "stale", "conflicting"}
KINDS = {"model", "agent", "client", "adapter"}
ACCESS = {"free", "account", "credits", "byok", "development-only", "limited-promotion"}
CAPS = ["imageInput", "videoInput", "toolCalling", "structuredOutput", "computerUseAdapter"]
MODES_IN = {"text", "image", "audio", "video", "file"}
MODES_OUT = {"text", "image", "audio", "video", "json"}
STALE_DAYS = 180

class Report:
    def __init__(self):
        self.errors = []
        self.warnings = []
    def error(self, where, msg): self.errors.append(f"{where}: {msg}")
    def warn(self, where, msg): self.warnings.append(f"{where}: {msg}")

def _is_https(url):
    return isinstance(url, str) and url.startswith("https://") and " " not in url

def _date(value):
    try:
        return datetime.date.fromisoformat(value)
    except (TypeError, ValueError):
        return None

def validate_file(path, today=None):
    today = today or datetime.date.today()
    rep = Report()
    try:
        size = os.path.getsize(path)
    except OSError as exc:
        rep.error(path, f"cannot read: {exc}")
        return rep, None
    if size > MAX_BYTES:
        rep.error(path, f"file is {size} bytes (max {MAX_BYTES})")
        return rep, None
    try:
        data = json.load(open(path, encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        rep.error(path, f"invalid JSON: {exc}")
        return rep, None
    validate(data, rep, today)
    return rep, data

def validate(data, rep, today):
    where = "catalog"
    if not isinstance(data, dict):
        rep.error(where, "top level must be an object"); return
    for key in ("schemaVersion", "datasetVersion", "generatedAt", "entries"):
        if key not in data: rep.error(where, f"missing {key}")
    if not re.fullmatch(r"\d+\.\d+\.\d+", str(data.get("schemaVersion", ""))):
        rep.error(where, "schemaVersion must be semver")
    if not re.fullmatch(r"\d{4}\.\d{2}\.\d+", str(data.get("datasetVersion", ""))):
        rep.error(where, "datasetVersion must look like 2026.12.1")
    try:
        datetime.datetime.fromisoformat(str(data.get("generatedAt", "")).replace("Z", "+00:00"))
    except ValueError:
        rep.error(where, "generatedAt must be ISO-8601")
    entries = data.get("entries")
    if not isinstance(entries, list) or not entries:
        rep.error(where, "entries must be a non-empty array"); return
    if len(entries) > 2000:
        rep.error(where, "too many entries")
    ids, offers, families = set(), set(), {}
    for i, e in enumerate(entries):
        w = f"entries[{i}]"
        if not isinstance(e, dict): rep.error(w, "must be an object"); continue
        for key in ("id", "offerId", "kind", "name", "provider", "channel", "capabilities",
                    "access", "limits", "modalities", "provenance", "compatibility"):
            if key not in e: rep.error(w, f"missing {key}")
        idv, offer = e.get("id", ""), e.get("offerId", "")
        if not re.fullmatch(r"[a-z0-9-]+/[a-z0-9.-]+(?:/[a-z0-9.-]+)?", str(idv)):
            rep.error(w, f"bad id format: {idv}")
        if not re.fullmatch(r"[a-z0-9-]+:[a-z0-9-]+:[a-zA-Z0-9._-]+", str(offer)):
            rep.error(w, f"bad offerId format: {offer}")
        if idv in ids: rep.error(w, f"duplicate id {idv}")
        ids.add(idv)
        if offer in offers: rep.error(w, f"duplicate offerId {offer}")
        offers.add(offer)
        if e.get("kind") not in KINDS: rep.error(w, f"bad kind {e.get('kind')}")
        family = (e.get("provider"), e.get("channel"), e.get("name"))
        families.setdefault(family, set()).add(offer)
        caps = e.get("capabilities") or {}
        for cap in CAPS:
            node = caps.get(cap)
            if not isinstance(node, dict) or node.get("state") not in STATES:
                rep.error(w, f"capability {cap} needs a valid state")
        acc = e.get("access") or {}
        if acc.get("classification") not in ACCESS: rep.error(w, "bad access classification")
        for b in ("requiresAccount", "requiresCredits", "byok", "developmentOnly", "promotion"):
            if not isinstance(acc.get(b), bool): rep.error(w, f"access.{b} must be boolean")
        if acc.get("classification") == "free" and (acc.get("requiresAccount") or acc.get("requiresCredits") or acc.get("byok")):
            rep.error(w, "free must not require account/credits/byok")
        if acc.get("classification") == "development-only" and not acc.get("developmentOnly"):
            rep.error(w, "development-only classification needs developmentOnly=true")
        prov = e.get("provenance") or []
        if not isinstance(prov, list): rep.error(w, "provenance must be an array"); prov = []
        has_evidence = False
        for pr in prov:
            if not isinstance(pr, dict): rep.error(w, "provenance item must be an object"); continue
            if not _is_https(pr.get("sourceUrl")): rep.error(w, f"provenance URL must be https: {pr.get('sourceUrl')}")
            d = _date(pr.get("checkedDate"))
            if d is None: rep.error(w, f"provenance checkedDate invalid: {pr.get('checkedDate')}")
            elif d > today: rep.error(w, f"provenance checkedDate is in the future: {d}")
            elif (today - d).days > STALE_DAYS: rep.warn(w, f"provenance is stale ({d})")
            has_evidence = True
        evidenced = [c for c in CAPS if (caps.get(c) or {}).get("state") in ("documented", "tested")]
        if evidenced and not has_evidence:
            rep.error(w, f"capabilities {evidenced} are documented/tested without provenance")
        lim = e.get("limits")
        if not isinstance(lim, list): rep.error(w, "limits must be an array")
        else:
            for j, item in enumerate(lim):
                if not isinstance(item, dict) or not item.get("unit"):
                    rep.error(w, f"limits[{j}] needs a unit")
        mods = e.get("modalities") or {}
        if not set(mods.get("input") or []) <= MODES_IN: rep.error(w, "bad input modality")
        if not set(mods.get("output") or []) <= MODES_OUT: rep.error(w, "bad output modality")
        if len(set(mods.get("input") or [])) != len(mods.get("input") or []): rep.error(w, "duplicate input modality")
        comp = e.get("compatibility") or {}
        if comp.get("state") not in STATES: rep.error(w, "compatibility.state invalid")
        if comp.get("state") == "tested" and not comp.get("testedAppVersions"):
            rep.error(w, "tested compatibility needs testedAppVersions")
    for family, offer_set in families.items():
        if len(offer_set) > 1:
            rep.warn("catalog", f"{family} has {len(offer_set)} offers; verify each keeps its own limits")

def cmd_validate(argv):
    path = argv[1] if len(argv) > 1 else CURRENT
    rep, _ = validate_file(path)
    for w in rep.warnings: print("WARN ", w)
    for e in rep.errors: print("ERROR", e)
    print(f"{os.path.basename(path)}: {len(rep.errors)} error(s), {len(rep.warnings)} warning(s)")
    return 0 if not rep.errors else 1

def cmd_update(argv):
    if len(argv) < 2:
        print("usage: catalog.py update <candidate.json>"); return 2
    candidate = argv[1]
    rep, _ = validate_file(candidate)
    for w in rep.warnings: print("WARN ", w)
    if rep.errors:
        os.makedirs(QUARANTINE, exist_ok=True)
        stamp = datetime.datetime.utcnow().strftime("%Y%m%dT%H%M%SZ")
        dest = os.path.join(QUARANTINE, f"{stamp}-{os.path.basename(candidate)}")
        shutil.copy2(candidate, dest)
        for e in rep.errors: print("ERROR", e)
        print(f"quarantined -> {dest}; last-known-good kept at {LKG}")
        return 1
    shutil.copy2(candidate, CURRENT)
    shutil.copy2(candidate, LKG)
    print(f"accepted -> {CURRENT} (and last-known-good)")
    return 0

def _load(path):
    return json.load(open(path, encoding="utf-8"))

def cmd_diff(argv):
    if len(argv) < 3:
        print("usage: catalog.py diff <old.json> <new.json>"); return 2
    old, new = _load(argv[1]), _load(argv[2])
    o = {e["offerId"]: e for e in old.get("entries", [])}
    n = {e["offerId"]: e for e in new.get("entries", [])}
    lines = []
    for offer in sorted(set(n) - set(o)): lines.append(f"+ offer {offer}")
    for offer in sorted(set(o) - set(n)): lines.append(f"- offer {offer}")
    for offer in sorted(set(o) & set(n)):
        a, b = o[offer], n[offer]
        if a.get("access", {}).get("classification") != b.get("access", {}).get("classification"):
            lines.append(f"~ {offer} access {a['access']['classification']} -> {b['access']['classification']}")
        if a.get("limits") != b.get("limits"):
            lines.append(f"~ {offer} limits changed")
        for cap in CAPS:
            sa = (a.get("capabilities", {}).get(cap) or {}).get("state")
            sb = (b.get("capabilities", {}).get(cap) or {}).get("state")
            if sa != sb: lines.append(f"~ {offer} {cap} {sa} -> {sb}")
        ca = a.get("compatibility", {}).get("state")
        cb = b.get("compatibility", {}).get("state")
        if ca != cb: lines.append(f"~ {offer} compatibility {ca} -> {cb}")
    if not lines: lines.append("(no changes)")
    print("\n".join(lines))
    return 0

def main(argv):
    if len(argv) < 2:
        print(__doc__); return 2
    handler = {"validate": cmd_validate, "update": cmd_update, "diff": cmd_diff}.get(argv[1])
    if handler is None:
        print(__doc__); return 2
    # Hand the command's own arguments to the handler (argv[1] there is the path).
    return handler([argv[0]] + argv[2:])

if __name__ == "__main__":
    sys.exit(main(sys.argv))
