"""
12-point AGP 9.0.1 + compileSdk 36 + FAIL_ON_PROJECT_REPOS post-export patcher
for Unity 6000.6 Unity-as-a-Library (unityLibrary/) Gradle modules.

Usage:
    python tools/android/patch_unity_library_agp9.py --unity-library android-companion-app/unityLibrary
"""

from __future__ import annotations

import argparse
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from typing import Dict, List, Tuple

ANDROID_NS = "http://schemas.android.com/apk/res/android"
ET.register_namespace("android", ANDROID_NS)

FORBIDDEN_LIBRARY_PERMISSIONS = {
    "android.permission.CAMERA",
    "android.permission.RECORD_AUDIO",
    "android.permission.READ_EXTERNAL_STORAGE",
    "android.permission.WRITE_EXTERNAL_STORAGE",
    "android.permission.CHANGE_WIFI_MULTICAST_STATE",
    "android.permission.ACCESS_FINE_LOCATION",
    "android.permission.ACCESS_COARSE_LOCATION",
}


def _is_escaped(text: str, idx: int) -> bool:
    """Return True if text[idx] is preceded by an odd number of backslashes."""
    backslashes = 0
    pos = idx - 1
    while pos >= 0 and text[pos] == "\\":
        backslashes += 1
        pos -= 1
    return (backslashes % 2) == 1


def _find_matching_brace(text: str, brace_start: int) -> int:
    """
    Scan from `{` at brace_start to its matching `}`, respecting Groovy single/double strings,
    escape sequences (including `\\\\`), `//` line comments, and `/* ... */` block comments.
    Raises ValueError if the block is unclosed.
    """
    depth = 0
    idx = brace_start
    n = len(text)
    in_single = False
    in_double = False
    in_line_comment = False
    in_block_comment = False

    while idx < n:
        ch = text[idx]
        nxt = text[idx + 1] if idx + 1 < n else ""

        if in_line_comment:
            if ch == "\n":
                in_line_comment = False
            idx += 1
            continue
        if in_block_comment:
            if ch == "*" and nxt == "/":
                in_block_comment = False
                idx += 2
                continue
            idx += 1
            continue

        if not in_single and not in_double:
            if ch == "/" and nxt == "/":
                in_line_comment = True
                idx += 2
                continue
            if ch == "/" and nxt == "*":
                in_block_comment = True
                idx += 2
                continue

        if ch == "'" and not in_double and not _is_escaped(text, idx):
            in_single = not in_single
        elif ch == '"' and not in_single and not _is_escaped(text, idx):
            in_double = not in_double
        elif not in_single and not in_double:
            if ch == "{":
                depth += 1
            elif ch == "}":
                depth -= 1
                if depth == 0:
                    return idx
        idx += 1

    raise ValueError(f"Unclosed Groovy block starting at character offset {brace_start}")


def _strip_named_blocks(text: str, block_names: Tuple[str, ...]) -> Tuple[str, int]:
    """Remove top-level or nested Groovy blocks like `buildscript { ... }` or `repositories { ... }`."""
    removed = 0
    pattern = re.compile(r"(?m)^[ \t]*(" + "|".join(re.escape(n) for n in block_names) + r")[ \t]*\{")
    while True:
        match = pattern.search(text)
        if not match:
            break
        start = match.start()
        brace_start = text.find("{", match.start())
        close_idx = _find_matching_brace(text, brace_start)
        end = close_idx + 1
        while end < len(text) and text[end] in " \t":
            end += 1
        if end < len(text) and text[end] == "\r":
            end += 1
        if end < len(text) and text[end] == "\n":
            end += 1
        text = text[:start] + text[end:]
        removed += 1
    return text, removed


def _find_block_span(text: str, header_regex: str) -> Tuple[int, int] | None:
    """Locate (open_brace_index, close_brace_index) for the first Groovy block matching header_regex."""
    match = re.search(header_regex, text, flags=re.MULTILINE)
    if not match:
        return None
    brace_start = text.find("{", match.start())
    if brace_start < 0:
        return None
    close_idx = _find_matching_brace(text, brace_start)
    return (brace_start, close_idx)


def patch_unity_build_gradle(text: str, compile_sdk: int = 36, min_sdk: int = 31) -> Tuple[str, Dict[str, int]]:
    """Apply all AGP 9.0.1 + FAIL_ON_PROJECT_REPOS build.gradle patches idempotently."""
    stats: Dict[str, int] = {}

    # 1 & 2. Strip buildscript {}, repositories {}, allprojects {}, flatDir {}, and ../shared/*.gradle hooks
    text, removed_blocks = _strip_named_blocks(text, ("buildscript", "repositories", "allprojects", "flatDir"))
    stats["stripped_forbidden_blocks"] = removed_blocks
    text, removed_shared = re.subn(
        r"(?m)^[ \t]*apply\s+from\s*:\s*['\"]\.\./shared/[^'\"]+\.gradle['\"][ \t]*\r?\n?",
        "",
        text,
    )
    stats["stripped_shared_gradle_hooks"] = removed_shared

    # Also strip stray `apply plugin: 'com.android.application'` if mis-exported and ensure library plugin
    text = re.sub(
        r"apply\s+plugin\s*:\s*['\"]com\.android\.application['\"]",
        "apply plugin: 'com.android.library'",
        text,
    )

    # 8. Expose unityLibrary/libs/*.jar|*.aar via `api` (not `implementation`) so `:app` sees
    #    com.unity3d.player.UnityPlayerForActivityOrService without flatDir, deduplicating repeats.
    text, flat_dep_count = re.subn(
        r"implementation\s*\(\s*name\s*:\s*['\"][^'\"]+['\"]\s*,\s*ext\s*:\s*['\"](?:jar|aar)['\"]\s*\)",
        "api fileTree(dir: 'libs', include: ['*.jar', '*.aar'])",
        text,
    )
    text = re.sub(
        r"(?m)^([ \t]*)implementation\s+fileTree\s*\(\s*dir\s*:\s*['\"]libs['\"][^)]*\)",
        r"\1api fileTree(dir: 'libs', include: ['*.jar', '*.aar'])",
        text,
    )
    seen_libs_api = False
    deduped_lines: List[str] = []
    for line in text.splitlines(keepends=True):
        if line.strip() == "api fileTree(dir: 'libs', include: ['*.jar', '*.aar'])":
            if seen_libs_api:
                continue
            seen_libs_api = True
        deduped_lines.append(line)
    text = "".join(deduped_lines)
    stats["replaced_flatdir_deps"] = flat_dep_count

    # 7. Migrate deprecated AGP DSL blocks to AGP 9.0.1 syntax
    text = re.sub(r"(?m)^(\s*)aaptOptions(\s*\{)", r"\1androidResources\2", text)
    text = re.sub(r"(?m)^(\s*)packagingOptions(\s*\{)", r"\1packaging\2", text)
    text = re.sub(r"(?m)^(\s*)lintOptions(\s*\{)", r"\1lint\2", text)

    # 4. Normalize compileSdk / minSdk and strip deprecated targetSdkVersion & buildToolsVersion
    text = re.sub(r"(?m)^(\s*)compileSdk(?:Version)?\s*=?\s*\S+.*$", rf"\1compileSdk = {compile_sdk}", text)
    text = re.sub(r"(?m)^(\s*)minSdk(?:Version)?\s*=?\s*\S+.*$", rf"\1minSdk = {min_sdk}", text)
    text = re.sub(r"(?m)^\s*targetSdk(?:Version)?\s*=?\s*.*\r?\n", "", text)
    text = re.sub(r"(?m)^\s*buildToolsVersion\s*=?\s*.*\r?\n", "", text)

    # 9. Guard unityStreamingAssets, unity.androidNdkPath, and unity.androidSdkPath safely
    #    (never relies on overwriting host root gradle.properties)
    text = text.replace(
        "unityStreamingAssets.tokenize(', ')",
        "(project.findProperty('unityStreamingAssets') ?: '.vrm, .glb, .vrma').toString().tokenize(', ')",
    )
    text = text.replace(
        'getProperty("unity.androidNdkPath")',
        '(project.findProperty("unity.androidNdkPath") ?: android.ndkPath ?: "").toString()',
    )
    text = text.replace(
        'getProperty("unity.androidSdkPath")',
        '(project.findProperty("unity.androidSdkPath") ?: getSdkDir() ?: "").toString()',
    )
    text = re.sub(
        r"(?m)^(\s*)ndkPath\s+(['\"])([^'\"]+)\2",
        r"\1ndkPath System.getenv('ANDROID_NDK_HOME') ?: \2\3\2",
        text,
    )

    # 5. Normalize Java 17 compileOptions (or insert inside android {} if absent)
    text = re.sub(r"JavaVersion\.VERSION_1[1-6]|JavaVersion\.VERSION_1_8", "JavaVersion.VERSION_17", text)

    # 3, 6, 10, 12. Ensure namespace, compileOptions, buildFeatures, consumerProguardFiles, and arm64-v8a inside android {}
    android_span = _find_block_span(text, r"^[ \t]*android[ \t]*\{")
    if android_span is not None:
        a_start, a_end = android_span
        android_body = text[a_start + 1 : a_end]

        # Enforce namespace = 'com.unity3d.player'
        if re.search(r"(?m)^\s*namespace\s*=?\s*['\"]", android_body):
            android_body = re.sub(
                r"(?m)^(\s*)namespace\s*=?\s*['\"][^'\"]+['\"]",
                r"\1namespace = 'com.unity3d.player'",
                android_body,
            )
        else:
            android_body = "\n    namespace = 'com.unity3d.player'" + android_body

        # Ensure compileSdk exists
        if not re.search(r"(?m)^\s*compileSdk\s*=", android_body):
            android_body = f"\n    compileSdk = {compile_sdk}" + android_body

        # Ensure compileOptions Java 17 exists
        if "compileOptions" not in android_body:
            android_body += (
                "\n\n    compileOptions {\n"
                "        sourceCompatibility JavaVersion.VERSION_17\n"
                "        targetCompatibility JavaVersion.VERSION_17\n"
                "    }\n"
            )

        # Ensure buildFeatures exists (AGP 9 explicit opt-in)
        if "buildFeatures" not in android_body:
            android_body += (
                "\n    buildFeatures {\n"
                "        buildConfig = true\n"
                "        aidl = false\n"
                "        renderScript = false\n"
                "    }\n"
            )

        # Enforce defaultConfig { minSdk, ndk { abiFilters 'arm64-v8a' }, consumerProguardFiles }
        dc_span = _find_block_span(android_body, r"^[ \t]*defaultConfig[ \t]*\{")
        if dc_span is not None:
            dc_start, dc_end = dc_span
            dc_body = android_body[dc_start + 1 : dc_end]
            if not re.search(r"(?m)^\s*minSdk\s*=", dc_body):
                dc_body = f"\n        minSdk = {min_sdk}" + dc_body
            # Replace any existing abiFilters syntax (space, parens, =, +=) with arm64-v8a only
            if re.search(r"\babiFilters\b", dc_body):
                dc_body = re.sub(
                    r"\babiFilters(?:\s*\([^)]*\)|\s*\+?=?\s*[^\r\n}]+|\s+[^\r\n}]+)",
                    "abiFilters 'arm64-v8a'",
                    dc_body,
                )
            else:
                dc_body += "\n        ndk {\n            abiFilters 'arm64-v8a'\n        }\n"
            if "consumerProguardFiles" not in dc_body:
                dc_body += "\n        consumerProguardFiles 'proguard-unity.txt'\n"
            android_body = android_body[: dc_start + 1] + dc_body + android_body[dc_end:]
        else:
            android_body += (
                "\n    defaultConfig {\n"
                f"        minSdk = {min_sdk}\n"
                "        ndk {\n"
                "            abiFilters 'arm64-v8a'\n"
                "        }\n"
                "        consumerProguardFiles 'proguard-unity.txt'\n"
                "    }\n"
            )

        # Ensure libil2cpp.usym.so is excluded from llvm-strip inside packaging.jniLibs (AGP 9 MutableSet API)
        pkg_span = _find_block_span(android_body, r"^[ \t]*packaging[ \t]*\{")
        if pkg_span is not None:
            p_start, p_end = pkg_span
            pkg_body = android_body[p_start + 1 : p_end]
            # Upgrade legacy `keepDebugSymbols += "..."` to AGP 9 `keepDebugSymbols.add("...")`
            pkg_body = re.sub(
                r'keepDebugSymbols\s*\+=\s*["\']\*\*/libil2cpp\.usym\.so["\']',
                'keepDebugSymbols.add("**/libil2cpp.usym.so")',
                pkg_body,
            )
            if "libil2cpp.usym.so" not in pkg_body:
                jni_span = _find_block_span(pkg_body, r"^[ \t]*jniLibs[ \t]*\{")
                if jni_span is not None:
                    j_start, j_end = jni_span
                    jni_body = pkg_body[j_start + 1 : j_end]
                    jni_body += '\n            keepDebugSymbols.add("**/libil2cpp.usym.so")\n'
                    pkg_body = pkg_body[: j_start + 1] + jni_body + pkg_body[j_end:]
                else:
                    pkg_body += '\n        jniLibs {\n            keepDebugSymbols.add("**/libil2cpp.usym.so")\n        }\n'
            android_body = android_body[: p_start + 1] + pkg_body + android_body[p_end:]
        else:
            android_body += (
                "\n    packaging {\n"
                "        jniLibs {\n"
                '            keepDebugSymbols.add("**/libil2cpp.usym.so")\n'
                "        }\n"
                "    }\n"
            )

        text = text[: a_start + 1] + android_body + text[a_end:]

    # Collapse excessive blank lines
    text = re.sub(r"\n{3,}", "\n\n", text).strip() + "\n"
    stats["patched"] = 1
    return text, stats


def sanitize_unity_manifest(xml_text: str) -> Tuple[str, Dict[str, int]]:
    """
    Patch #11: Sanitize unityLibrary/src/main/AndroidManifest.xml for AGP 9.0.1 library merge:
      - Strip legacy `package="..."` attribute on <manifest>
      - Remove MAIN/LAUNCHER <intent-filter> (and launcher-only <activity> if it only existed for LAUNCHER)
      - Remove android:usesCleartextTraffic="true"
      - Remove over-broad <uses-permission> declarations owned exclusively by the host app
    """
    stats = {
        "stripped_package_attr": 0,
        "stripped_launcher_filters": 0,
        "stripped_cleartext_attr": 0,
        "stripped_permissions": 0,
    }
    # Preserve all XML namespace prefixes declared in source manifest (e.g. xmlns:tools)
    for prefix, uri in re.findall(r'xmlns:([A-Za-z_][\w.-]*)\s*=\s*["\']([^"\']+)["\']', xml_text):
        ET.register_namespace(prefix, uri)
    root = ET.fromstring(xml_text)

    if "package" in root.attrib:
        del root.attrib["package"]
        stats["stripped_package_attr"] = 1

    android_name_key = f"{{{ANDROID_NS}}}name"
    cleartext_key = f"{{{ANDROID_NS}}}usesCleartextTraffic"

    # Strip forbidden permissions from library manifest
    for perm in list(root.findall("uses-permission")):
        pname = perm.attrib.get(android_name_key, "")
        if pname in FORBIDDEN_LIBRARY_PERMISSIONS:
            root.remove(perm)
            stats["stripped_permissions"] += 1

    app_el = root.find("application")
    if app_el is not None:
        if cleartext_key in app_el.attrib:
            del app_el.attrib[cleartext_key]
            stats["stripped_cleartext_attr"] = 1

        # Prevent manifest merger conflicts with host app <application> attributes
        for conflict_attr in ("appCategory", "enableOnBackInvokedCallback", "extractNativeLibs"):
            k = f"{{{ANDROID_NS}}}{conflict_attr}"
            if k in app_el.attrib:
                del app_el.attrib[k]

        exported_key = f"{{{ANDROID_NS}}}exported"
        for act in list(app_el.findall("activity")):
            for filt in list(act.findall("intent-filter")):
                has_main = any(
                    a.attrib.get(android_name_key) == "android.intent.action.MAIN"
                    for a in filt.findall("action")
                )
                has_launcher = any(
                    c.attrib.get(android_name_key) == "android.intent.category.LAUNCHER"
                    for c in filt.findall("category")
                )
                if has_main or has_launcher:
                    act.remove(filt)
                    stats["stripped_launcher_filters"] += 1
            if act.attrib.get(android_name_key) in (
                "com.unity3d.player.UnityPlayerActivity",
                "com.unity3d.player.UnityPlayerGameActivity",
            ):
                act.attrib[exported_key] = "false"

    output = '<?xml version="1.0" encoding="utf-8"?>\n' + ET.tostring(root, encoding="unicode") + "\n"
    return output, stats


def patch_unity_library_dir(unity_library_dir: Path, compile_sdk: int = 36, min_sdk: int = 31) -> Dict[str, int]:
    """Patch an exported unityLibrary/ directory in-place for AGP 9.0.1."""
    if not unity_library_dir.is_dir():
        raise FileNotFoundError(f"unityLibrary directory not found: {unity_library_dir}")

    gradle_path = unity_library_dir / "build.gradle"
    if not gradle_path.is_file():
        raise FileNotFoundError(f"Missing unityLibrary build.gradle: {gradle_path}")

    original_gradle = gradle_path.read_text(encoding="utf-8")
    patched_gradle, gradle_stats = patch_unity_build_gradle(
        original_gradle, compile_sdk=compile_sdk, min_sdk=min_sdk
    )
    gradle_path.write_text(patched_gradle, encoding="utf-8")

    summary = dict(gradle_stats)

    manifest_path = unity_library_dir / "src" / "main" / "AndroidManifest.xml"
    if manifest_path.is_file():
        original_xml = manifest_path.read_text(encoding="utf-8")
        patched_xml, manifest_stats = sanitize_unity_manifest(original_xml)
        manifest_path.write_text(patched_xml, encoding="utf-8")
        summary.update(manifest_stats)

    # Ensure consumer proguard file exists so AGP release shrinking never fails
    proguard_path = unity_library_dir / "proguard-unity.txt"
    if not proguard_path.is_file():
        proguard_path.write_text(
            "-keep class com.unity3d.player.** { *; }\n"
            "-keep class com.joyfulpascal.companion.ui.components.MiyukiUnityReceiver { *; }\n",
            encoding="utf-8",
        )
        summary["created_proguard_unity"] = 1

    # Remove any stray gradle wrapper/settings accidentally placed inside unityLibrary/
    for stray in ("settings.gradle", "settings.gradle.kts", "gradlew", "gradlew.bat"):
        p = unity_library_dir / stray
        if p.is_file():
            p.unlink()

    return summary


def main(argv: List[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Patch Unity 6 unityLibrary/ for AGP 9.0.1 + compileSdk 36")
    parser.add_argument("--unity-library", type=Path, required=True, help="Path to android-companion-app/unityLibrary")
    parser.add_argument("--compile-sdk", type=int, default=36)
    parser.add_argument("--min-sdk", type=int, default=31)
    args = parser.parse_args(argv)

    summary = patch_unity_library_dir(args.unity_library, compile_sdk=args.compile_sdk, min_sdk=args.min_sdk)
    print(f"[AGP9-Patcher] Patched {args.unity_library}: {summary}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
