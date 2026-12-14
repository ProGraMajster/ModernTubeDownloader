"""Join implementation evidence to the public groups in the reviewed yt-dlp matrix."""

import argparse
from collections import Counter
import json
from pathlib import Path
import re


ROOT = Path(__file__).resolve().parents[1] / "docs/development/1.5.0"

SUPPORT_BY_STATUS = {
    "baseline-scoped": "baseline workflow",
    "expert-local-integration": "scoped Expert integration",
    "expert-local-reviewed": "qualified scoped Expert",
    "managed-partial": "partial managed equivalent",
    "managed-real-representative": "managed equivalent with representative effects",
    "typed-integration": "typed integration",
    "typed-real-representative": "typed route with representative effects",
}


def build_registry():
    overlay = json.loads((ROOT / "YTDLP-OPTION-IMPLEMENTATION.json").read_text(encoding="utf-8"))
    matrix = (ROOT / "YTDLP-CAPABILITY-MATRIX.md").read_text(encoding="utf-8")
    capture = matrix.split("<!-- BEGIN GENERATED INVENTORY -->", 1)[1].split("<!-- END GENERATED INVENTORY -->", 1)[0]
    version = re.search(r"yt-dlp\.exe` version \*\*(.*?)\*\*", capture)[1]
    commit = re.search(r"Upstream commit `([a-f0-9]+)`", capture)[1]
    if (version, commit) != (overlay["version"], overlay["upstreamCommit"]):
        raise ValueError("The implementation overlay names a different parser capture")
    implemented = {}
    for rule in overlay["implementation"]:
        for option in rule["groups"].split():
            if option in implemented:
                raise ValueError(f"Duplicate implementation entry: {option}")
            implemented[option] = {key: value for key, value in rule.items() if key != "groups"}

    public = {}
    for row in capture.splitlines():
        if not row.startswith("| `-"):
            continue
        cells = row.split(" | ")
        if len(cells) != 7:  # Skip the preset-expansion table.
            continue
        spellings = re.findall(r"`(--?[\w-]+)`", cells[0])
        options = [spelling for spelling in spellings if spelling.startswith("--")]
        option = options[0] if options else re.search(r"`(-\w)`", cells[0])[1]
        if option in public:
            raise ValueError(f"Duplicate public group: {option}")
        route, context = cells[4].split(" · ", 1)
        if option in implemented:
            progress = implemented.pop(option)
        else:
            baseline = cells[3].startswith(("Built-in ·", "MTD behavior ·"))
            progress = {
                "status": "baseline-scoped" if baseline else "inventoried",
                "stage": "1.4.1" if baseline else None,
                "values": "Existing workflow controls" if baseline else None,
                "context": context if baseline else None,
                "platform": "Windows" if baseline else None,
                "runtime": "1.4.1 reviewed baseline" if baseline else None,
                "evidence": ["YTDLP-CAPABILITY-MATRIX.md#generated-inventory"] if baseline else [],
                "limits": "See the referenced matrix row and its qualification card.",
            }
        for reference in progress["evidence"]:
            if not (ROOT / reference.split("#", 1)[0]).is_file():
                raise ValueError(f"Missing evidence for {option}: {reference}")
        status = progress["status"]
        if route == "Unavailable":
            if status != "inventoried":
                raise ValueError(f"Unavailable group cannot have an execution claim: {option}")
            support = "unavailable"
        elif status == "inventoried":
            support = "pending"
        elif option in {"--help", "--version"} and status == "expert-local-reviewed":
            support = "native Expert utility"
        else:
            support = SUPPORT_BY_STATUS[status]
        public[option] = {
            "spellings": spellings, "parserArgument": cells[1],
            "support": support, "targetRoute": route, "targetContext": context,
            "legacy141": cells[3], "contract": cells[5], "requiredTest": cells[6].removesuffix(" |"),
            **progress,
        }

    expected = int(re.search(r"\*\*(\d+) public groups\*\*", capture)[1])
    if implemented or len(public) != expected:
        raise ValueError(f"Incomplete coverage: {len(public)}/{expected}, unknown overrides {sorted(implemented)}")
    return {
        "schemaVersion": 2, "version": version, "upstreamCommit": commit,
        "catalog": "YTDLP-CAPABILITY-MATRIX.md#generated-inventory", "publicGroups": len(public),
        "byStatus": dict(sorted(Counter(entry["status"] for entry in public.values()).items())),
        "bySupport": dict(sorted(Counter(entry["support"] for entry in public.values()).items())),
        "byStage": dict(sorted(Counter(entry["stage"] for entry in public.values() if entry["stage"]).items())),
        "plannedUnavailable": sum(entry["targetRoute"] == "Unavailable" for entry in public.values()),
        "pendingImplementation": sum(entry["status"] == "inventoried" and entry["targetRoute"] != "Unavailable"
                                     for entry in public.values()),
        "pendingByRoute": dict(sorted(Counter(entry["targetRoute"] for entry in public.values()
                                              if entry["status"] == "inventoried" and entry["targetRoute"] != "Unavailable").items())),
        "reviewedExecutables": overlay.get("reviewedExecutables", []),
        "groups": public,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="Write the generated per-group registry to this path")
    parser.add_argument("--check", action="store_true", help="Verify the committed registry matches the current evidence")
    args = parser.parse_args()
    registry = build_registry()
    output = json.dumps(registry, indent=2, ensure_ascii=False) + "\n"
    if args.check:
        existing = (ROOT / "YTDLP-OPTION-PROGRESS.json").read_text(encoding="utf-8")
        if output != existing:
            parser.error("The committed progress registry is stale")
    elif args.output:
        args.output.write_text(output, encoding="utf-8", newline="\n")
    else:
        print(output, end="")


if __name__ == "__main__":
    main()
