"""Compare verified yt-dlp help and parser facts without importing upstream code."""
import argparse
import ast
from collections import Counter, defaultdict
import hashlib
import json
from pathlib import Path
import re
import sys


SCHEMA_VERSION = 1
OPTION = r"(?:--[a-zA-Z0-9][a-zA-Z0-9-]*|-[a-zA-Z0-9])"
OPTION_ROW = re.compile(rf"^    ({OPTION}(?:, {OPTION})*)(?=\s|$)")
CATEGORY_ROW = re.compile(r"^ {2}(\S[^:]*):$")
NO_VALUE = {"store_true", "store_false", "store_const", "count", "help", "version"}
KNOWN_ACTIONS = NO_VALUE | {"store", "append", "append_const", "callback"}
ROUTES = {"Direct", "Managed", "Typed", "Scoped", "Local", "Unavailable"}
ROOT = Path(__file__).resolve().parents[1]


def digest(data):
    return hashlib.sha256(data).hexdigest()


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def read_evidence(directory):
    stamp = read_json(directory / "evidence.json")
    if stamp["schemaVersion"] != SCHEMA_VERSION:
        raise ValueError("Unsupported evidence schema")
    for key, width in (("upstreamCommit", 40), ("binarySha256", 64)):
        if not re.fullmatch(rf"[a-f0-9]{{{width}}}", stamp[key]):
            raise ValueError(f"Invalid {key}")
    files = {}
    for name in ("help.txt", "options.py", "__init__.py"):
        data = (directory / name).read_bytes()
        if digest(data) != stamp["files"][name]:
            raise ValueError(f"Evidence hash mismatch: {name}")
        files[name] = data.decode("utf-8")
    return stamp, files


def literal(node, fallback=None):
    if node is None:
        return fallback
    try:
        return ast.literal_eval(node)
    except (ValueError, SyntaxError):
        return ast.unparse(node)


def callee(node, name):
    return isinstance(node, ast.Call) and getattr(node.func, "attr", None) == name


def assignments(body):
    return {
        node.targets[0].id: node.value
        for node in body
        if isinstance(node, ast.Assign) and len(node.targets) == 1
        and isinstance(node.targets[0], ast.Name)
    }


def option_facts(call, names, categories, deprecated=False):
    keywords = {kw.arg: kw.value for kw in call.keywords}
    spread = keywords.get(None)
    if spread and (not isinstance(spread, ast.Call) or ast.unparse(spread.func) != "when_prefix"
                   or sum(kw.arg is None for kw in call.keywords) != 1):
        raise ValueError(f"Unreviewed parser keyword expansion at line {call.lineno}")
    action = literal(keywords.get("action"), "callback" if spread else "store")
    if action not in KNOWN_ACTIONS:
        raise ValueError(f"Unreviewed action {action}")
    arg_type = literal(keywords.get("type"), "str" if spread else None)
    if arg_type is None and action in {"store", "append"}:
        arg_type = "string"
    arity = literal(keywords.get("nargs"), int(arg_type is not None))
    if type(arity) is not int or arity < 0:
        raise ValueError(f"Unreviewed arity for {names}")
    callback = ast.unparse(keywords["callback"]) if "callback" in keywords else None
    callback_args = keywords.get("callback_kwargs")
    callback_settings = (
        {literal(key): value for key, value in zip(callback_args.keys, callback_args.values)}
        if isinstance(callback_args, ast.Dict) else {}
    )
    if spread:
        repetition = f"append per stage ({literal(spread.args[0])} by default)"
    elif callback == "_dict_from_options_callback":
        repetition = "append per key" if literal(callback_settings.get("append"), False) else "replace per key"
    elif callback == "_list_from_options_callback":
        append = literal(callback_settings.get("append"), True)
        repetition = {-1: "prepend", False: "replace", True: "append"}.get(append, str(append))
    elif action in {"append", "append_const", "count"}:
        repetition = action
    else:
        repetition = {
            "_set_from_options_callback": "ordered set mutation",
            "_create_alias": "define repeatedly",
            "_preset_alias_callback": "expand in argument order",
        }.get(callback, "last value")
    canonical = next((name for name in names if name.startswith("--")), names[0])
    default = keywords.get("default")
    return {
        "canonical": canonical,
        "aliases": names,
        "category": categories.get(ast.unparse(call.func.value), "Parser compatibility"),
        "parserLine": call.lineno,
        "arity": arity,
        "argType": arg_type,
        "metavar": literal(keywords.get("metavar")),
        "action": action,
        "callback": callback or ("when_prefix" if spread else None),
        "repetition": repetition,
        "destination": literal(keywords.get("dest"), canonical.lstrip("-").replace("-", "_")),
        "parserDefault": ast.unparse(default) if default else "{}" if spread else None,
        "hidden": deprecated or ast.unparse(keywords["help"]) == "optparse.SUPPRESS_HELP",
        "deprecatedNoop": deprecated,
    }


def parse_parser(source):
    tree = ast.parse(source)
    entry = next(node for node in tree.body if isinstance(node, ast.FunctionDef) and node.name == "create_parser")
    values = assignments(entry.body)
    categories = {
        name: ast.literal_eval(node.args[1])
        for name, node in values.items() if callee(node, "OptionGroup")
    }
    groups = []
    for stmt in entry.body:
        if isinstance(stmt, ast.Expr) and callee(stmt.value, "add_option"):
            call = stmt.value
            names = [ast.literal_eval(arg) for arg in call.args]
            groups.append(option_facts(call, names, categories))
        elif isinstance(stmt, ast.For) and any(callee(node, "add_option") for node in ast.walk(stmt)):
            if not isinstance(stmt.iter, ast.Name) or stmt.iter.id not in {"deprecated_switches", "deprecated_arguments"}:
                raise ValueError(f"Unreviewed option registration loop at line {stmt.lineno}")
            member, = stmt.body
            for name in ast.literal_eval(values[stmt.iter.id]):
                groups.append(option_facts(member.value, [name], categories, deprecated=True))
        elif not isinstance(stmt, ast.FunctionDef) and any(callee(node, "add_option") for node in ast.walk(stmt)):
            raise ValueError(f"Unreviewed option registration at line {stmt.lineno}")

    # This nested registration declares caller-defined aliases, which have no fixed spelling.
    nested = [node.name for node in entry.body if isinstance(node, ast.FunctionDef)
              and any(callee(child, "add_option") for child in ast.walk(node))]
    if nested != ["_create_alias"]:
        raise ValueError(f"Unreviewed dynamic option registration: {nested}")
    presets = ast.literal_eval(assignments(tree.body)["_PRESET_ALIASES"])
    return groups, presets


def verify_help(help_text, groups, presets):
    by_name = {}
    for group in groups:
        for name in group["aliases"]:
            if not re.fullmatch(OPTION, name) or name in by_name:
                raise ValueError(f"Invalid or duplicate parser spelling: {name}")
            by_name[name] = group

    visible = {}
    section = None
    seen_presets = set()
    category = None
    for line in help_text.splitlines():
        heading = CATEGORY_ROW.match(line)
        if heading:
            category = heading[1]
            section = None
        match = OPTION_ROW.match(line)
        if not match:
            if section is not None and line.startswith("     "):
                section["description"].append(line.strip())
            continue
        if category == "Preset Aliases":
            preset = line.strip().split()[1]
            if match[1] != "-t" or preset not in presets or preset in seen_presets:
                raise ValueError(f"Unrecognized or duplicate help preset: {line.strip()}")
            seen_presets.add(preset)
            continue
        names = match[1].split(", ")
        group = by_name.get(names[0])
        if (group is None or group["hidden"] or group["category"] != category
                or any(by_name.get(name) is not group for name in names)):
            raise ValueError(f"Help row and parser disagree: {line.strip()}")
        expected_names = [
            next((name for name in group["aliases"] if name.startswith(prefix)
                  and (prefix == "--" or not name.startswith("--"))), None)
            for prefix in ("-", "--")
        ]
        if names != [name for name in expected_names if name]:
            raise ValueError(f"Displayed alias mismatch: {line.strip()}")
        rest = line[match.end():]
        metavar = group["metavar"]
        if group["arity"]:
            if metavar and not rest.lstrip().startswith(metavar):
                raise ValueError(f"Help argument syntax disagrees with parser: {line.strip()}")
            if metavar:
                rest = rest.lstrip()[len(metavar):]
        canonical = group["canonical"]
        if canonical in visible:
            raise ValueError(f"Duplicate help row: {canonical}")
        section = {"spellings": names, "description": [rest.strip()]}
        visible[canonical] = section
    missing = {g["canonical"] for g in groups if not g["hidden"]} - visible.keys()
    if missing or seen_presets != presets.keys():
        raise ValueError(f"Parser options absent from help: {sorted(missing)}; preset mismatch: {sorted(seen_presets ^ presets.keys())}")
    return visible


def validation_conflicts(source):
    """Extract explicit ignore/override relationships; other checks need semantic review."""
    validator = next(node for node in ast.parse(source).body
                     if isinstance(node, ast.FunctionDef) and node.name == "validate_options")
    conflicts = []
    for node in validator.body:
        if not isinstance(node, ast.Expr) or not isinstance(node.value, ast.Call):
            continue
        call = node.value
        if not isinstance(call.func, ast.Name) or call.func.id != "report_conflict":
            continue
        option = ast.literal_eval(call.args[0])
        winner = ast.literal_eval(call.args[2]) if len(call.args) > 2 else "--allow-unplayable-formats"
        conflicts.append({"option": option, "ignoredWhen": winner,
                          "conditions": {kw.arg: ast.unparse(kw.value) for kw in call.keywords},
                          "validationLine": call.lineno})
    return conflicts


def baseline_guard(groups, catalog_file):
    old_catalog = read_json(catalog_file)
    old_by_name = {name: g for g in old_catalog["groups"] for name in g["options"]}
    tokenizer = (ROOT / "ModernTubeDownloader/Utilities/CommandLineArgumentTokenizer.cs").read_text(encoding="utf-8-sig")
    body = tokenizer.split("ForbiddenOptions = ", 1)[1].split("};", 1)[0]
    forbidden = set(re.findall(r'"(-[^"]+)"', body))
    for group in groups:
        statuses = {}
        for name in group["aliases"]:
            if name not in old_by_name:
                statuses[name] = "absent"
            else:
                prior = old_by_name[name]
                if forbidden.intersection(prior["options"]):
                    statuses[name] = "blocked"
                elif prior["arity"] != group["arity"]:
                    statuses[name] = f"old arity {prior['arity']}"
                else:
                    statuses[name] = "conditional" if "--add-headers" in prior["options"] else "pass"
        group["baselineExactSpellings"] = statuses

    current = {name: g for g in groups for name in g["aliases"]}
    return {
        "upstreamCommit": old_catalog["upstreamCommit"],
        "groups": len(old_catalog["groups"]),
        "spellings": len(old_by_name),
        "addedSpellings": sorted(current.keys() - old_by_name.keys()),
        "removedSpellings": sorted(old_by_name.keys() - current.keys()),
        "changedArity": sorted(name for name in current.keys() & old_by_name.keys()
                               if current[name]["arity"] != old_by_name[name]["arity"]),
        "regroupedAliases": sorted(name for name in current.keys() & old_by_name.keys()
                                   if set(current[name]["aliases"]) != set(old_by_name[name]["options"])),
    }


def apply_policy(groups, policy, evidence):
    if policy["schemaVersion"] != SCHEMA_VERSION or any(
        policy[key] != evidence[key] for key in ("version", "upstreamCommit", "binarySha256")
    ):
        raise ValueError("Policy was reviewed for a different version, binary or parser commit")
    seen = set()
    public = {group["canonical"]: group for group in groups if not group["hidden"]}
    baseline_uses = {}
    for label, rule in policy["baselineUses"].items():
        for name in rule["options"].split():
            if name in baseline_uses or name not in public:
                raise ValueError(f"Duplicate or non-public baseline identity: {name}")
            baseline_uses[name] = {"label": label, "description": rule["note"]}
    destinations = defaultdict(list)
    for group in groups:
        if group["destination"] != "_":
            destinations[group["destination"]].append(group["canonical"])
    for rule in policy["routes"]:
        if rule["route"] not in ROUTES or not all(rule[key] for key in ("test", "context", "note", "options")):
            raise ValueError(f"Invalid route record: {rule}")
        for name in rule["options"].split():
            if name in seen or name not in public:
                raise ValueError(f"Duplicate or non-public policy identity: {name}")
            seen.add(name)
            group = public[name]
            group["route"] = rule["route"]
            group["test"] = rule["test"]
            group["context"] = rule["context"]
            group["review"] = policy["notes"].get(name, rule["note"])
            group["sharedDestination"] = [sibling for sibling in destinations[group["destination"]] if sibling != name]
            group["baselineUse"] = baseline_uses.get(name)
    if seen != public.keys() or policy["notes"].keys() - seen:
        raise ValueError(f"Missing routes: {sorted(public.keys() - seen)}; stale notes: {sorted(policy['notes'].keys() - seen)}")


def code(values):
    return ", ".join(f"\x60{str(value).replace('|', '&#124;')}\x60" for value in values) or "—"


def render_markdown(catalog):
    stamp, groups = catalog["evidence"], catalog["groups"]
    public = [g for g in groups if not g["hidden"]]
    if any("route" not in g for g in public):
        raise ValueError("Markdown requires a reviewed policy")
    counts = Counter(g["route"] for g in public)
    lines = [
        f"Captured {code([stamp['asset']])} version **{stamp['version']}**.",
        f"- Binary SHA-256 {code([stamp['binarySha256']])}",
        f"- Upstream commit {code([stamp['upstreamCommit']])}",
        *(f"- {name} SHA-256 {code([value])}" for name, value in stamp["files"].items()),
        f"- **{len(public)} public groups**, **{sum(len(g['aliases']) for g in public)} public spellings** "
        f"({sum(len(g['helpSpellings']) for g in public)} displayed), **{len(groups) - len(public)} parser-only groups**, "
        f"**{len(catalog['presetAliases'])} named preset values**.",
        "- Planned routes " + ", ".join(f"{route} {count}" for route, count in sorted(counts.items())) + ".",
        "",
    ]
    baseline = catalog["baselineDiff"]
    lines += [
        f"Embedded guard reference {code([baseline['upstreamCommit']])} "
        f"({baseline['groups']} groups, {baseline['spellings']} spellings).",
        "",
        f"- Added parser spellings ({len(baseline['addedSpellings'])}) {code(baseline['addedSpellings'])}",
        f"- Removed parser spellings ({len(baseline['removedSpellings'])}) {code(baseline['removedSpellings'])}",
        f"- Changed arity ({len(baseline['changedArity'])}) {code(baseline['changedArity'])}",
        f"- Changed alias-group membership ({len(baseline['regroupedAliases'])}) {code(baseline['regroupedAliases'])}",
        "",
    ]
    by_category = defaultdict(list)
    for group in public:
        by_category[group["category"]].append(group)
    for category, rows in by_category.items():
        lines.extend([
            f"### {category}", "",
            "| Spellings | Argument · repeat | Parser default | 1.4.1 behavior · exact guard | Route · context | Dependency, conflict or behavior review | Required tests |",
            "| --- | --- | --- | --- | --- | --- | --- |",
        ])
        for row in rows:
            grammar = "switch"
            if row["arity"]:
                grammar = f"{row['arity']} × {row['argType']} {code([row['metavar']]) if row['metavar'] else ''}".rstrip()
            guards = row["baselineExactSpellings"]
            unique = set(guards.values())
            guard = next(iter(unique)) if len(unique) == 1 else "; ".join(f"{code([n])} {s}" for n, s in guards.items())
            if row["baselineUse"]:
                guard = f"{row['baselineUse']['label']} · {guard}"
            default = code([row["parserDefault"]]) if row["parserDefault"] is not None else "—"
            sibling = f" Shared parser setting with {code(row['sharedDestination'])}." if row["sharedDestination"] else ""
            fields = [
                code(row["aliases"]), f"{grammar} · {row['repetition']}", default, guard,
                f"{row['route']} · {row['context']}", row["review"] + sibling, row["test"],
            ]
            lines.append("| " + " | ".join(field.replace("|", "&#124;") for field in fields) + " |")
        lines.append("")
    lines += [
        "### Preset alias values", "",
        "These values expand at their position in argv. Each needs order, reset/override and unknown-value tests in local mode.",
        "",
        "| Value | Parser expansion |", "| --- | --- |",
        *(f"| {code([name])} | {code(argv)} |" for name, argv in catalog["presetAliases"].items()), "",
        "### Parser-only groups", "",
        "These spellings are hidden upstream. Existing guard recognition is compatibility evidence only.",
        "",
        "| Spellings | Arity | Upstream disposition |", "| --- | --- | --- |",
        *(f"| {code(g['aliases'])} | {g['arity']} | "
          f"{'Deprecated notice, no option effect' if g['deprecatedNoop'] else 'Hidden compatibility/internal option'} |"
          for g in groups if g["hidden"]), "",
    ]
    return "\n".join(lines)


def compare_catalogs(prior, current):
    def group_index(doc):
        return {g["canonical"]: g for g in doc["groups"]}

    old, new = group_index(prior), group_index(current)
    changes = {}
    for name in sorted(old.keys() & new.keys()):
        fields = [
            key for key in ("aliases", "category", "arity", "argType", "metavar", "action", "callback",
                            "repetition", "destination", "parserDefault", "hidden", "deprecatedNoop",
                            "helpSpellings", "helpTextSha256")
            if old[name].get(key) != new[name].get(key)
        ]
        if fields:
            changes[name] = {key: {"before": old[name].get(key), "after": new[name].get(key)} for key in fields}
    return {
        "before": prior["evidence"], "after": current["evidence"],
        "added": sorted(new.keys() - old.keys()),
        "removed": sorted(old.keys() - new.keys()),
        "changed": changes,
        "presetAliasesChanged": prior["presetAliases"] != current["presetAliases"],
        "validationConflictsChanged": [
            {key: value for key, value in item.items() if key != "validationLine"}
            for item in prior["validationConflicts"]
        ] != [
            {key: value for key, value in item.items() if key != "validationLine"}
            for item in current["validationConflicts"]
        ],
    }


def runtime_subtitle_facts(catalog):
    shapes = {
        "--write-subs": 0, "--no-write-subs": 0,
        "--write-auto-subs": 0, "--no-write-auto-subs": 0,
        "--sub-format": 1, "--sub-langs": 1,
        "--embed-subs": 0, "--no-embed-subs": 0, "--convert-subs": 1,
    }
    registrations = {group["canonical"]: group for group in catalog["groups"]}
    groups = []
    for name, arity in shapes.items():
        group = registrations.get(name)
        if not group or group["hidden"] or group["arity"] != arity:
            raise ValueError(f"{name} requires runtime policy review")
        groups.append({"options": group["aliases"], "arity": arity})
    return {
        "schemaVersion": catalog["schemaVersion"],
        "upstreamCommit": catalog["evidence"]["upstreamCommit"],
        "sourceSha256": catalog["evidence"]["files"]["options.py"],
        "groups": groups,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("inventory", type=Path)
    parser.add_argument("--policy", type=Path)
    parser.add_argument("--compare", type=Path, help="Diff against previously generated catalog JSON")
    parser.add_argument("--format", choices=("json", "markdown", "runtime-subtitles"), default="json")
    parser.add_argument("--output", type=Path, help="Write UTF-8 output instead of stdout")
    args = parser.parse_args()
    evidence, files = read_evidence(args.inventory)
    groups, presets = parse_parser(files["options.py"])
    visible = verify_help(files["help.txt"], groups, presets)
    for group in groups:
        help_row = visible.get(group["canonical"])
        group["helpSpellings"] = help_row["spellings"] if help_row else []
        group["helpTextSha256"] = digest(" ".join(filter(None, help_row["description"])).encode("utf-8")) if help_row else None
    baseline_diff = baseline_guard(groups, ROOT / "ModernTubeDownloader/Resources/YtDlpOptions.json")
    if args.policy:
        apply_policy(groups, read_json(args.policy), evidence)
    catalog = {
        "schemaVersion": SCHEMA_VERSION,
        "evidence": evidence,
        "baselineDiff": baseline_diff,
        "groups": groups,
        "presetAliases": presets,
        "validationConflicts": validation_conflicts(files["__init__.py"]),
    }
    if args.compare:
        if args.format != "json":
            parser.error("--compare requires JSON output")
        catalog = compare_catalogs(read_json(args.compare), catalog)
    if args.format == "runtime-subtitles":
        catalog = runtime_subtitle_facts(catalog)
    result = render_markdown(catalog) if args.format == "markdown" else json.dumps(catalog, indent=2, ensure_ascii=False) + "\n"
    if args.output:
        args.output.write_text(result, encoding="utf-8", newline="\n")
    else:
        sys.stdout.write(result)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, KeyError) as error:
        sys.exit(f"Inventory rejected: {error}")
