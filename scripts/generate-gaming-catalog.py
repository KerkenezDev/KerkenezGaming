#!/usr/bin/env python3
"""
Deterministically generates gaming-catalog.json from */kerkenez.project.json
manifests in the KerkenezGaming monorepo.

Zero external dependencies (Python 3 stdlib only).

Usage:
    python scripts/generate-gaming-catalog.py
    python scripts/generate-gaming-catalog.py --check
    python scripts/generate-gaming-catalog.py --output /tmp/gaming-catalog.json
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import urllib.parse
from pathlib import Path
from typing import Any

ORG = "KerkenezDev"
REPO = "KerkenezGaming"
SECTION = "gaming"
SCHEMA_VERSION = 1

ID_RE = re.compile(r"^[a-z0-9][a-z0-9-]*$")
VALID_STATUSES = ("Active", "Open Beta", "Preview", "Archived")
VALID_PACKAGE_TYPES = ("exe", "zip")
KNOWN_TOOLCHAINS = ("dotnet", "node", "python", "go", "rust", "java")
TOOLCHAIN_STACK_MAP = {
    "dotnet": "C#",
    "rust": "Rust",
    "go": "Go",
    "python": "Python",
    "node": "TypeScript",
    "java": "Java",
}


def _ensure_non_empty_str(manifest_path: Path, field: str, value: Any) -> str:
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"{manifest_path}: '{field}' must be a non-empty string (got {value!r}).")
    return value.strip()


def _ensure_optional_str(manifest_path: Path, field: str, value: Any) -> str | None:
    if value is None:
        return None
    if not isinstance(value, str) or not value.strip():
        raise ValueError(
            f"{manifest_path}: '{field}' must be a non-empty string or null (got {value!r})."
        )
    return value.strip()


def _ensure_str_list(manifest_path: Path, field: str, value: Any) -> list[str]:
    if not isinstance(value, list) or not all(isinstance(v, str) and v.strip() for v in value):
        raise ValueError(f"{manifest_path}: '{field}' must be an array of non-empty strings.")
    result: list[str] = []
    seen: set[str] = set()
    for item in value:
        stripped = item.strip()
        if stripped in seen:
            raise ValueError(f"{manifest_path}: duplicate entry '{stripped}' in '{field}'.")
        seen.add(stripped)
        result.append(stripped)
    return result


def _infer_stack(toolchains: dict[str, str], is_windows: bool) -> str:
    for key in KNOWN_TOOLCHAINS:
        if toolchains.get(key):
            return TOOLCHAIN_STACK_MAP[key]
    return "Windows" if is_windows else "—"


def _infer_os(runners: list[str]) -> str:
    has_win = any(r.lower().startswith("windows") for r in runners)
    has_mac = any(r.lower().startswith("macos") for r in runners)
    has_linux = any(r.lower().startswith("ubuntu") or r.lower().startswith("linux") for r in runners)
    parts: list[str] = []
    if has_win:
        parts.append("Windows 10, Windows 11")
    if has_mac:
        parts.append("macOS")
    if has_linux:
        parts.append("Linux")
    return ", ".join(parts) if parts else "Windows 10, Windows 11"


def _validate_cli(manifest_path: Path, value: Any) -> dict[str, str] | None:
    if value is None:
        return None
    if not isinstance(value, dict):
        raise ValueError(f"{manifest_path}: 'cli' must be an object or null.")
    allowed = {"asset", "executable", "label"}
    unknown = set(value.keys()) - allowed
    if unknown:
        raise ValueError(f"{manifest_path}: unknown 'cli' key(s): {', '.join(sorted(unknown))}.")
    return {
        "asset": _ensure_non_empty_str(manifest_path, "cli.asset", value.get("asset")),
        "executable": _ensure_non_empty_str(manifest_path, "cli.executable", value.get("executable")),
        "label": _ensure_non_empty_str(manifest_path, "cli.label", value.get("label")),
    }


def load_project_entry(child: Path, manifest_path: Path) -> dict[str, Any] | None:
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    except Exception as exc:
        raise ValueError(f"Failed to parse {manifest_path}: {exc}") from exc

    if not isinstance(manifest, dict):
        raise ValueError(f"{manifest_path}: must contain a JSON object.")

    if manifest.get("enabled", True) is False:
        return None

    project_id = manifest.get("id")
    if not isinstance(project_id, str) or not ID_RE.match(project_id):
        raise ValueError(
            f"{manifest_path}: 'id' must match ^[a-z0-9][a-z0-9-]*$ (got {project_id!r})."
        )

    name = _ensure_non_empty_str(manifest_path, "name", manifest.get("name", child.name))
    slug = _ensure_non_empty_str(manifest_path, "slug", manifest.get("slug", project_id))
    if not ID_RE.match(slug):
        raise ValueError(
            f"{manifest_path}: 'slug' must match ^[a-z0-9][a-z0-9-]*$ (got {slug!r})."
        )

    status = _ensure_non_empty_str(manifest_path, "status", manifest.get("status", "Active"))
    if status not in VALID_STATUSES:
        raise ValueError(
            f"{manifest_path}: 'status' must be one of {', '.join(VALID_STATUSES)} (got {status!r})."
        )

    raw_runner = manifest.get("runner", "windows-latest")
    if isinstance(raw_runner, str) and raw_runner.strip():
        runners = [raw_runner.strip()]
    elif (
        isinstance(raw_runner, list)
        and len(raw_runner) > 0
        and all(isinstance(r, str) and r.strip() for r in raw_runner)
    ):
        runners = [r.strip() for r in raw_runner]
    else:
        raise ValueError(f"{manifest_path}: 'runner' must be a non-empty string or array of strings.")

    is_windows = any(r.lower().startswith("windows") for r in runners)

    raw_toolchains = manifest.get("toolchains", {})
    if raw_toolchains is None:
        raw_toolchains = {}
    if not isinstance(raw_toolchains, dict):
        raise ValueError(f"{manifest_path}: 'toolchains' must be a JSON object.")

    toolchains: dict[str, str] = {}
    for k, v in raw_toolchains.items():
        if k not in KNOWN_TOOLCHAINS:
            raise ValueError(
                f"{manifest_path}: unsupported toolchain '{k}'. Supported: {', '.join(KNOWN_TOOLCHAINS)}."
            )
        if v is None:
            continue
        if not isinstance(v, str):
            raise ValueError(f"{manifest_path}: toolchain '{k}' version must be a string.")
        if v.strip():
            toolchains[k] = v.strip()

    description = _ensure_non_empty_str(
        manifest_path,
        "description",
        manifest.get("description", f"{name} gaming utility in {REPO}."),
    )
    stack = _ensure_non_empty_str(
        manifest_path,
        "stack",
        manifest.get("stack", _infer_stack(toolchains, is_windows)),
    )
    operating_system = _ensure_non_empty_str(
        manifest_path,
        "operatingSystem",
        manifest.get("operatingSystem", _infer_os(runners)),
    )
    application_category = _ensure_non_empty_str(
        manifest_path,
        "applicationCategory",
        manifest.get("applicationCategory", "GameApplication"),
    )

    if "supported" in manifest:
        if not isinstance(manifest["supported"], bool):
            raise ValueError(f"{manifest_path}: 'supported' must be a boolean.")
        supported = manifest["supported"]
    else:
        supported = is_windows

    default_exe = f"{project_id}.exe" if is_windows else None
    executable = (
        _ensure_optional_str(manifest_path, "executable", manifest["executable"])
        if "executable" in manifest
        else default_exe
    )
    asset = (
        _ensure_optional_str(manifest_path, "asset", manifest["asset"])
        if "asset" in manifest
        else executable
    )

    if "packageType" in manifest:
        package_type = _ensure_optional_str(manifest_path, "packageType", manifest["packageType"])
        if package_type is not None and package_type not in VALID_PACKAGE_TYPES:
            raise ValueError(
                f"{manifest_path}: 'packageType' must be 'exe', 'zip', or null (got {package_type!r})."
            )
    elif asset:
        package_type = "exe" if asset.lower().endswith(".exe") else "zip"
    else:
        package_type = None

    uninstall_key = _ensure_non_empty_str(
        manifest_path,
        "uninstallKey",
        manifest.get("uninstallKey", f"KerkenezGaming-{project_id}"),
    )
    default_dir_name = _ensure_non_empty_str(
        manifest_path,
        "defaultDirName",
        manifest.get("defaultDirName", uninstall_key),
    )
    shortcut_name = _ensure_non_empty_str(
        manifest_path,
        "shortcutName",
        manifest.get("shortcutName", name),
    )

    if "processNames" in manifest:
        process_names = _ensure_str_list(manifest_path, "processNames", manifest["processNames"])
    else:
        process_names = [executable] if executable else []

    if "requiresElevation" in manifest:
        if not isinstance(manifest["requiresElevation"], bool):
            raise ValueError(f"{manifest_path}: 'requiresElevation' must be a boolean.")
        requires_elevation = manifest["requiresElevation"]
    else:
        requires_elevation = False

    if "requiresDotNet" in manifest:
        requires_dotnet = _ensure_optional_str(
            manifest_path, "requiresDotNet", manifest["requiresDotNet"]
        )
    elif toolchains.get("dotnet") or stack == "C#":
        requires_dotnet = "10.0-desktop"
    else:
        requires_dotnet = None

    if "minWindowsBuild" in manifest:
        raw_build = manifest["minWindowsBuild"]
        if raw_build is not None and (not isinstance(raw_build, int) or isinstance(raw_build, bool) or raw_build < 1):
            raise ValueError(
                f"{manifest_path}: 'minWindowsBuild' must be a positive integer or null."
            )
        min_windows_build = raw_build
    else:
        min_windows_build = 22000 if operating_system == "Windows 11" else None

    cli = _validate_cli(manifest_path, manifest.get("cli"))
    recommendations = (
        _ensure_str_list(manifest_path, "recommendations", manifest["recommendations"])
        if "recommendations" in manifest
        else []
    )

    encoded_dir = urllib.parse.quote(child.name, safe="")

    return {
        "id": project_id,
        "slug": slug,
        "name": name,
        "dir": child.name,
        "description": description,
        "status": status,
        "stack": stack,
        "operatingSystem": operating_system,
        "applicationCategory": application_category,
        "tagPrefix": f"{project_id}-v",
        "url": f"https://github.com/{ORG}/{REPO}/tree/main/{encoded_dir}",
        "install": {
            "supported": supported,
            "packageType": package_type,
            "asset": asset,
            "executable": executable,
            "shortcutName": shortcut_name,
            "defaultDirName": default_dir_name,
            "uninstallKey": uninstall_key,
            "processNames": process_names,
            "requiresElevation": requires_elevation,
            "requiresDotNet": requires_dotnet,
            "minWindowsBuild": min_windows_build,
            "cli": cli,
            "recommendations": recommendations,
        },
    }


def generate_catalog(repo_root: Path) -> dict[str, Any]:
    entries: list[dict[str, Any]] = []
    seen_ids: dict[str, str] = {}
    seen_uninstall_keys: dict[str, str] = {}

    for child in sorted(repo_root.iterdir(), key=lambda p: p.name.lower()):
        if not child.is_dir() or child.name.startswith("."):
            continue
        manifest_path = child / "kerkenez.project.json"
        if not manifest_path.is_file():
            continue

        entry = load_project_entry(child, manifest_path)
        if entry is None:
            continue

        pid = entry["id"]
        if pid in seen_ids:
            raise ValueError(
                f"Duplicate project id '{pid}' in '{seen_ids[pid]}' and '{child.name}'."
            )
        seen_ids[pid] = child.name

        ukey = entry["install"]["uninstallKey"]
        if ukey in seen_uninstall_keys:
            raise ValueError(
                f"Duplicate uninstallKey '{ukey}' in '{seen_uninstall_keys[ukey]}' and '{child.name}'."
            )
        seen_uninstall_keys[ukey] = child.name

        entries.append(entry)

    entries.sort(key=lambda item: item["id"])

    return {
        "schemaVersion": SCHEMA_VERSION,
        "repo": REPO,
        "org": ORG,
        "section": SECTION,
        "projects": entries,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Generate deterministic gaming-catalog.json from */kerkenez.project.json."
    )
    parser.add_argument(
        "--repo-root",
        type=Path,
        default=Path(__file__).resolve().parent.parent,
        help="Path to KerkenezGaming monorepo root.",
    )
    parser.add_argument(
        "--output",
        type=Path,
        default=None,
        help="Output path (defaults to <repo-root>/gaming-catalog.json).",
    )
    parser.add_argument(
        "--check",
        action="store_true",
        help="Verify existing output file matches generated JSON without modifying it.",
    )
    args = parser.parse_args(argv)

    repo_root = args.repo_root.resolve()
    output_path = (args.output if args.output is not None else repo_root / "gaming-catalog.json").resolve()

    try:
        catalog = generate_catalog(repo_root)
    except ValueError as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1

    rendered = json.dumps(catalog, indent=2, ensure_ascii=False) + "\n"

    if args.check:
        if not output_path.is_file():
            print(f"ERROR: {output_path} does not exist. Run scripts/generate-gaming-catalog.py.", file=sys.stderr)
            return 1
        existing = output_path.read_text(encoding="utf-8").replace("\r\n", "\n")
        if existing != rendered:
            print(
                f"ERROR: {output_path} is out of date. Run scripts/generate-gaming-catalog.py.",
                file=sys.stderr,
            )
            return 1
        print(f"OK: {output_path} is up to date ({len(catalog['projects'])} project(s)).")
        return 0

    output_path.parent.mkdir(parents=True, exist_ok=True)
    with output_path.open("w", encoding="utf-8", newline="\n") as fh:
        fh.write(rendered)
    print(f"Wrote {output_path} ({len(catalog['projects'])} project(s)).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
