"""
Unit tests for tools/android/patch_unity_library_agp9.py verifying all 12 AGP 9.0.1 +
compileSdk 36 + RepositoriesMode.FAIL_ON_PROJECT_REPOS + Manifest sanitization rules.
"""

from __future__ import annotations

import sys
import xml.etree.ElementTree as ET
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
ANDROID_TOOLS_DIR = REPO_ROOT / "tools" / "android"
if str(ANDROID_TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(ANDROID_TOOLS_DIR))

import patch_unity_library_agp9 as patcher  # noqa: E402


SYNTHETIC_UNITY6_BUILD_GRADLE = """
buildscript {
    repositories {
        google()
        mavenCentral()
    }
    dependencies {
        classpath 'com.android.tools.build:gradle:8.3.0'
    }
}

apply plugin: 'com.android.library'
apply from: '../shared/keepUnitySymbols.gradle'
apply from: '../shared/common.gradle'

repositories {
    flatDir {
        dirs "${project(':unityLibrary').projectDir}/libs"
    }
}

dependencies {
    implementation fileTree(dir: 'libs', include: ['*.jar'])
    implementation(name: 'unity-classes', ext:'jar')
}

android {
    ndkPath "C:/Program Files/Unity/Hub/Editor/6000.6.11f1/Editor/Data/PlaybackEngines/AndroidPlayer/NDK"
    compileSdkVersion 35
    buildToolsVersion '34.0.0'

    compileOptions {
        sourceCompatibility JavaVersion.VERSION_11
        targetCompatibility JavaVersion.VERSION_11
    }

    defaultConfig {
        minSdkVersion 26
        targetSdkVersion 35
        ndk {
            abiFilters 'armeabi-v7a', 'arm64-v8a'
        }
        versionCode 1
        versionName '0.1.0'
    }

    lintOptions {
        abortOnError false
    }

    aaptOptions {
        noCompress = ['.unity3d', '.ress', '.resource', '.obb'] + unityStreamingAssets.tokenize(', ')
        ignoreAssetsPattern = "!.svn:!.git"
    }

    packagingOptions {
        doNotStrip '*/arm64-v8a/*.so'
    }
}

allprojects {
    repositories {
        google()
    }
}
"""

SYNTHETIC_UNITY6_MANIFEST = """<?xml version="1.0" encoding="utf-8"?>
<manifest xmlns:android="http://schemas.android.com/apk/res/android"
    package="com.unity3d.player">
    <uses-permission android:name="android.permission.INTERNET" />
    <uses-permission android:name="android.permission.CAMERA" />
    <uses-permission android:name="android.permission.RECORD_AUDIO" />
    <uses-permission android:name="android.permission.WRITE_EXTERNAL_STORAGE" />
    <application android:usesCleartextTraffic="true" android:extractNativeLibs="true">
        <activity android:name="com.unity3d.player.UnityPlayerActivity" android:exported="true">
            <intent-filter>
                <action android:name="android.intent.action.MAIN" />
                <category android:name="android.intent.category.LAUNCHER" />
            </intent-filter>
            <meta-data android:name="unityplayer.UnityActivity" android:value="true" />
        </activity>
    </application>
</manifest>
"""


def test_patch_unity_library_dir_enforces_all_12_agp9_rules(tmp_path: Path) -> None:
    ulib = tmp_path / "unityLibrary"
    (ulib / "src" / "main").mkdir(parents=True)
    (ulib / "build.gradle").write_text(SYNTHETIC_UNITY6_BUILD_GRADLE, encoding="utf-8")
    (ulib / "src" / "main" / "AndroidManifest.xml").write_text(SYNTHETIC_UNITY6_MANIFEST, encoding="utf-8")
    (ulib / "settings.gradle").write_text("rootProject.name = 'unityLibrary'\n", encoding="utf-8")

    summary = patcher.patch_unity_library_dir(ulib, compile_sdk=36, min_sdk=31)
    assert summary["stripped_forbidden_blocks"] >= 3
    assert summary["stripped_package_attr"] == 1
    assert summary["stripped_launcher_filters"] == 1
    assert summary["stripped_cleartext_attr"] == 1
    assert summary["stripped_permissions"] == 3

    gradle_out = (ulib / "build.gradle").read_text(encoding="utf-8")
    assert "buildscript" not in gradle_out
    assert "repositories {" not in gradle_out
    assert "allprojects {" not in gradle_out
    assert "flatDir" not in gradle_out
    assert "implementation(name:" not in gradle_out
    assert "api fileTree(dir: 'libs', include: ['*.jar', '*.aar'])" in gradle_out
    assert "namespace = 'com.unity3d.player'" in gradle_out
    assert "compileSdk = 36" in gradle_out
    assert "minSdk = 31" in gradle_out
    assert "targetSdkVersion" not in gradle_out
    assert "buildToolsVersion" not in gradle_out
    assert "JavaVersion.VERSION_17" in gradle_out
    assert "JavaVersion.VERSION_11" not in gradle_out
    assert "abiFilters 'arm64-v8a'" in gradle_out
    assert "armeabi-v7a" not in gradle_out
    assert "androidResources {" in gradle_out
    assert "aaptOptions" not in gradle_out
    assert "packaging {" in gradle_out
    assert "packagingOptions" not in gradle_out
    assert "lint {" in gradle_out
    assert "lintOptions" not in gradle_out
    assert "buildFeatures {" in gradle_out
    assert "consumerProguardFiles 'proguard-unity.txt'" in gradle_out
    assert "project.findProperty('unityStreamingAssets')" in gradle_out
    assert "System.getenv('ANDROID_NDK_HOME')" in gradle_out
    assert "../shared/keepUnitySymbols.gradle" not in gradle_out
    assert "../shared/common.gradle" not in gradle_out
    assert "libil2cpp.usym.so" in gradle_out
    assert (ulib / "proguard-unity.txt").is_file()
    assert not (ulib / "settings.gradle").exists()

    manifest_out = (ulib / "src" / "main" / "AndroidManifest.xml").read_text(encoding="utf-8")
    root = ET.fromstring(manifest_out)
    assert "package" not in root.attrib
    assert "usesCleartextTraffic" not in manifest_out
    assert "extractNativeLibs" not in manifest_out
    assert 'exported="false"' in manifest_out
    assert "android.intent.action.MAIN" not in manifest_out
    assert "android.intent.category.LAUNCHER" not in manifest_out
    assert "android.permission.CAMERA" not in manifest_out
    assert "android.permission.RECORD_AUDIO" not in manifest_out
    assert "android.permission.WRITE_EXTERNAL_STORAGE" not in manifest_out
    assert "android.permission.INTERNET" in manifest_out


def test_patcher_is_idempotent(tmp_path: Path) -> None:
    ulib = tmp_path / "unityLibrary"
    (ulib / "src" / "main").mkdir(parents=True)
    (ulib / "build.gradle").write_text(SYNTHETIC_UNITY6_BUILD_GRADLE, encoding="utf-8")
    (ulib / "src" / "main" / "AndroidManifest.xml").write_text(SYNTHETIC_UNITY6_MANIFEST, encoding="utf-8")

    patcher.patch_unity_library_dir(ulib)
    first_gradle = (ulib / "build.gradle").read_text(encoding="utf-8")
    first_manifest = (ulib / "src" / "main" / "AndroidManifest.xml").read_text(encoding="utf-8")

    patcher.patch_unity_library_dir(ulib)
    second_gradle = (ulib / "build.gradle").read_text(encoding="utf-8")
    second_manifest = (ulib / "src" / "main" / "AndroidManifest.xml").read_text(encoding="utf-8")

    assert second_gradle == first_gradle
    assert second_manifest == first_manifest
    assert first_gradle.count("api fileTree(dir: 'libs', include: ['*.jar', '*.aar'])") == 1
    assert 'keepDebugSymbols.add("**/libil2cpp.usym.so")' in first_gradle


def test_patcher_handles_comments_escapes_missing_packaging_and_game_activity() -> None:
    tricky_gradle = """
buildscript {
    // comment with unmatched brace } and apostrophe don't
    /* block comment with { and } */
    ext.path = "C:\\\\Unity\\\\"
    repositories { google() }
}
apply plugin: 'com.android.library'
dependencies {
    implementation fileTree(dir: 'libs', include: ['*.jar'])
    implementation(name: 'unity-classes', ext: 'jar')
}
android {
    compileSdkVersion 35
    defaultConfig {
        minSdkVersion 26
        ndk {
            abiFilters("armeabi-v7a", "arm64-v8a")
        }
    }
}
"""
    patched, stats = patcher.patch_unity_build_gradle(tricky_gradle, compile_sdk=36, min_sdk=31)
    assert stats["stripped_forbidden_blocks"] >= 1
    assert "buildscript" not in patched
    assert "abiFilters 'arm64-v8a'" in patched
    assert "armeabi-v7a" not in patched
    assert patched.count("api fileTree(dir: 'libs', include: ['*.jar', '*.aar'])") == 1
    assert 'keepDebugSymbols.add("**/libil2cpp.usym.so")' in patched

    game_act_manifest = """<?xml version="1.0" encoding="utf-8"?>
<manifest xmlns:android="http://schemas.android.com/apk/res/android"
    xmlns:tools="http://schemas.android.com/tools"
    package="com.unity3d.player">
    <application tools:replace="android:label">
        <activity android:name="com.unity3d.player.UnityPlayerGameActivity" android:exported="true">
            <intent-filter>
                <action android:name="android.intent.action.MAIN" />
                <category android:name="android.intent.category.LAUNCHER" />
            </intent-filter>
        </activity>
    </application>
</manifest>
"""
    sanitized, _ = patcher.sanitize_unity_manifest(game_act_manifest)
    assert 'xmlns:tools="http://schemas.android.com/tools"' in sanitized
    assert 'tools:replace="android:label"' in sanitized
    assert 'exported="false"' in sanitized
    assert "android.intent.action.MAIN" not in sanitized


def test_patcher_raises_on_unclosed_groovy_block() -> None:
    import pytest

    with pytest.raises(ValueError, match="Unclosed Groovy block"):
        patcher.patch_unity_build_gradle("buildscript {\n    repositories {\n")
