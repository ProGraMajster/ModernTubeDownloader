"""Run focused inventory regression checks against a verified release capture."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile


GENERATOR = Path(__file__).with_name("Update-YtDlpOptionCatalog.py")


def run(directory, *arguments, error=None):
    process = subprocess.run(
        [sys.executable, GENERATOR, directory, *arguments],
        text=True, encoding="utf-8", capture_output=True, check=False,
        env={**os.environ, "PYTHONIOENCODING": "utf-8"},
    )
    if error:
        if process.returncode == 0 or error not in process.stderr:
            raise AssertionError(f"Expected {error!r}, got {process.returncode}: {process.stderr}")
        return None
    if process.returncode != 0:
        raise AssertionError(process.stderr)
    return json.loads(process.stdout)


def restore_evidence(directory, original, changed_name=None, changed_text=None, **edits):
    shutil.copytree(original, directory, dirs_exist_ok=True)
    evidence_path = directory / "evidence.json"
    evidence = json.loads(evidence_path.read_text(encoding="utf-8"))
    evidence.update(edits)
    if changed_name:
        data = changed_text.encode("utf-8")
        (directory / changed_name).write_bytes(data)
        evidence["files"][changed_name] = hashlib.sha256(data).hexdigest()
    evidence_path.write_text(json.dumps(evidence), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("inventory", type=Path)
    parser.add_argument("policy", type=Path)
    args = parser.parse_args()
    reviewed = run(args.inventory, "--policy", args.policy)
    public = [g for g in reviewed["groups"] if not g["hidden"]]
    all_names = [name for g in reviewed["groups"] for name in g["aliases"]]
    if len(all_names) != len(set(all_names)) or any(not g["route"] for g in public):
        raise AssertionError("Incomplete or duplicate capability accounting")
    if not any(set(g["aliases"]) > set(g["helpSpellings"]) for g in public):
        raise AssertionError("Fixture should exercise public aliases elided by upstream help")
    if any("route" in g for g in reviewed["groups"] if g["hidden"]):
        raise AssertionError("Hidden parser options must have no public product route")

    with tempfile.TemporaryDirectory(prefix="mtd-catalog-tests-") as directory:
        root = Path(directory)
        fixture = root / "capture"
        prior = root / "prior.json"
        prior.write_text(json.dumps(reviewed), encoding="utf-8")
        diff = run(args.inventory, "--compare", prior)
        if diff["changed"] or diff["added"] or diff["removed"] or diff["validationConflictsChanged"]:
            raise AssertionError("Exact inventory changed on reanalysis")

        restore_evidence(fixture, args.inventory)
        (fixture / "help.txt").write_text("wrong", encoding="utf-8")
        run(fixture, error="Evidence hash mismatch: help.txt")

        help_text = (args.inventory / "help.txt").read_text(encoding="utf-8")
        alias_row = re.sub(r"(?m)^    -h, --help", "    --help", help_text, count=1)
        restore_evidence(fixture, args.inventory, "help.txt", alias_row)
        run(fixture, error="Displayed alias mismatch")

        without_version = re.sub(r"(?m)^    --version .*?\n", "", help_text, count=1)
        restore_evidence(fixture, args.inventory, "help.txt", without_version)
        run(fixture, error="Parser options absent from help")

        version = reviewed["evidence"]["version"] + ".999"
        restore_evidence(fixture, args.inventory, version=version)
        run(fixture, "--policy", args.policy, error="different version")
        restore_evidence(fixture, args.inventory, schemaVersion=999)
        run(fixture, error="Unsupported evidence schema")

        source = (args.inventory / "options.py").read_text(encoding="utf-8")
        original = "dest='print_to_file', nargs=2"
        if source.count(original) != 1:
            raise AssertionError("Update the arity mutation fixture for this parser")
        restore_evidence(fixture, args.inventory, "options.py", source.replace(original, "dest='print_to_file', nargs=1"))
        diff = run(fixture, "--compare", prior)
        if diff["changed"]["--print-to-file"]["arity"] != {"before": 2, "after": 1}:
            raise AssertionError("Changed arity was not reported")

        stale = json.loads(args.policy.read_text(encoding="utf-8-sig"))
        stale["routes"].pop()
        policy_file = root / "stale-policy.json"
        policy_file.write_text(json.dumps(stale), encoding="utf-8")
        run(args.inventory, "--policy", policy_file, error="Missing routes")

    print("Catalog regression checks passed: public/hidden accounting, repeatability, hashes, aliases, missing help, version, schema, arity and missing route.")


if __name__ == "__main__":
    main()
