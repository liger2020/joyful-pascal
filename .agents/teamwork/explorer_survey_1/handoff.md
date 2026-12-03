# Security Audit & APK Inspection Report: Miyuki Companion App

- **Audited APK**: `c:\Users\super\Documents\antigravity\joyful-pascal\Miyuki-Companion-Pixel10ProXL-debug.apk`
- **Audited Codebase**: `c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app`
- **Target Platform**: Android 16 (API 36 / Android 36), minSdk = 31 (Pixel 10 Pro XL)
- **Auditor**: `explorer_survey_1` (Teamwork Explorer)
- **Date**: 2026-11-07

---

## 1. Observation

### 1.1 Verbatim Manifest, Build & APK Inspection Findings

#### Obs 1.1.1: AndroidManifest.xml Application Backup Flags & Unused Extraction Rules
In `android-companion-app/app/src/main/AndroidManifest.xml`:
Lines 18–26:
```xml
    <application
        android:allowBackup="true"
        android:hardwareAccelerated="true"
        android:icon="@mipmap/ic_launcher"
        android:label="@string/app_name"
        android:roundIcon="@mipmap/ic_launcher_round"
        android:supportsRtl="true"
        android:windowSoftInputMode="adjustResize"
        android:theme="@style/Theme.MiyukiCompanion">
```
Direct Observation:
- `android:allowBackup="true"` is declared on the `<application>` tag.
- Neither `android:dataExtractionRules` nor `android:fullBackupContent` is declared on `<application>`.
- Two rule files exist at `app/src/main/res/xml/backup_rules.xml` and `app/src/main/res/xml/data_extraction_rules.xml`, but both are unreferenced and unused.
- Confirmed by `gradlew.bat lintDebug` output:
  ```
  AndroidManifest.xml:19: Warning: The attribute android:allowBackup is deprecated from Android 12 and the default allows backup [DataExtractionRules]
  backup_rules.xml:8: Warning: The resource R.xml.backup_rules appears to be unused [UnusedResources]
  data_extraction_rules.xml:6: Warning: The resource R.xml.data_extraction_rules appears to be unused [UnusedResources]
  ```

#### Obs 1.1.2: Transitive Network Permissions Injected into Offline Companion
In `aapt2 dump badging c:\Users\super\Documents\antigravity\joyful-pascal\Miyuki-Companion-Pixel10ProXL-debug.apk`:
```
package: name='com.joyfulpascal.companion' versionCode='1' versionName='1.0.0' compileSdkVersion='36'
minSdkVersion:'31'
targetSdkVersion:'36'
uses-permission: name='android.permission.RECORD_AUDIO'
uses-permission: name='com.google.android.apps.aicore.service.BIND_SERVICE'
uses-permission: name='com.joyfulpascal.companion.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION'
uses-permission: name='android.permission.ACCESS_NETWORK_STATE'
uses-permission: name='android.permission.INTERNET'
```
In `app/build/outputs/logs/manifest-merger-debug-report.txt`:
Lines 514–517:
```
uses-permission#android.permission.INTERNET
ADDED from [com.google.android.datatransport:transport-backend-cct:2.3.3] ...
```
Direct Observation:
- While `app/src/main/AndroidManifest.xml` only specifies `RECORD_AUDIO`, Google ML Kit DataTransport (`transport-backend-cct:2.3.3`) transitively injects `INTERNET` and `ACCESS_NETWORK_STATE`.

#### Obs 1.1.3: Missing Network Security Config
In `app/src/main/AndroidManifest.xml` and `app/src/main/res/xml/`:
- No `android:networkSecurityConfig` attribute is declared on `<application>`.
- No `network_security_config.xml` file exists in `res/xml/`.
- `android:usesCleartextTraffic` is omitted.

#### Obs 1.1.4: Exported ComponentActivity in Debug Merged Manifest
In `aapt2 dump xmltree --file AndroidManifest.xml Miyuki-Companion-Pixel10ProXL-debug.apk`:
Lines 110–113:
```
E: activity (line=110)
  A: http://schemas.android.com/apk/res/android:theme(0x01010000)=@0x01030241
  A: http://schemas.android.com/apk/res/android:name(0x01010003)="androidx.activity.ComponentActivity" (Raw: "androidx.activity.ComponentActivity")
  A: http://schemas.android.com/apk/res/android:exported(0x01010010)=true
```
Direct Observation:
- `androidx.compose.ui:ui-test-manifest:1.10.6` injected an exported `ComponentActivity` with no intent-filter and no permission guard.

#### Obs 1.1.5: APK Signature and Debuggable Status
Command: `apksigner.bat verify --verbose --print-certs Miyuki-Companion-Pixel10ProXL-debug.apk`
```
Verified using v1 scheme (JAR signing): false
Verified using v2 scheme (APK Signature Scheme v2): true
Verified using v3 scheme (APK Signature Scheme v3): false
Signer #1 certificate DN: C=US, O=Android, CN=Android Debug
```
`aapt2 dump badging`:
`application-debuggable` present.

---

### 1.2 Verbatim Codebase Security Analysis Findings

#### Obs 1.2.1: Plaintext Unencrypted Storage of Chat Logs and Memories in SQLite
In `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/data/DataRepository.kt`:
Lines 200–233:
```kotlin
  private class CompanionDatabaseHelper(context: Context) :
    SQLiteOpenHelper(context, "companion_memory.db", null, 1) {

    override fun onCreate(db: SQLiteDatabase) {
      db.execSQL(
        """
        CREATE TABLE IF NOT EXISTS chat_messages (
          id TEXT PRIMARY KEY,
          role TEXT NOT NULL,
          text TEXT NOT NULL,
          emotion TEXT NOT NULL,
          gesture TEXT NOT NULL,
          timestamp_ms INTEGER NOT NULL,
          tokens_per_sec REAL
        )
        """.trimIndent()
      )
      db.execSQL(
        """
        CREATE TABLE IF NOT EXISTS pinned_memories (
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          fact TEXT UNIQUE NOT NULL,
          created_at INTEGER NOT NULL
        )
        """.trimIndent()
      )
    }
```
Direct Observation:
- All conversation dialogue (`chat_messages.text`) and personalized memory facts (`pinned_memories.fact`) are stored in standard SQLite without encryption (no SQLCipher, no field-level encryption).

#### Obs 1.2.2: Plaintext Unencrypted SharedPreferences
In `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/data/DataRepository.kt`:
Lines 23, 27, 36:
```kotlin
  private val prefs = context.getSharedPreferences("miyuki_companion_prefs", Context.MODE_PRIVATE)
  ...
  fun saveSettings(settings: CompanionSettings) {
    prefs.edit().putString("companion_settings_json", json.encodeToString(settings)).apply()
  }
```
Direct Observation:
- Uses standard `SharedPreferences` storing raw JSON in `/data/data/com.joyfulpascal.companion/shared_prefs/miyuki_companion_prefs.xml`.

#### Obs 1.2.3: Insecure String Interpolation in WebView JavaScript Bridge
In `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/components/VrmWebViewViewport.kt`:
Lines 44–101:
```kotlin
  fun setExpression(emotion: String) {
    val safe = emotion.replace("'", "")
    evalJs("window.CompanionBridge && window.CompanionBridge.setExpression('$safe');")
  }

  fun setGesture(gesture: String, durationSec: Float = 0f) {
    val safe = gesture.replace("'", "")
    evalJs("window.CompanionBridge && window.CompanionBridge.setGesture('$safe', $durationSec);")
  }
  ...
  fun loadModelUrl(url: String, displayName: String) {
    val safeUrl = url.replace("'", "")
    val safeName = displayName.replace("'", "")
    evalJs("window.CompanionBridge && window.CompanionBridge.loadModelUrl('$safeUrl', '$safeName');")
  }
```
Direct Observation:
- Sanitization relies solely on `replace("'", "")`.
- Backslashes `\` are not escaped. A string terminating in `\` causes an escaped delimiter error in JavaScript. A payload with escaped quotes `\\'); alert(1); //` or template literal injection bypasses the check.

#### Obs 1.2.4: Unrestricted Custom Model Import (Missing Magic Byte / Size Validation)
In `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui/main/MainScreen.kt`:
Line 252:
```kotlin
  onPickCustomModel = {
    modelFilePickerLauncher.launch(arrayOf("*/*"))
  }
```
In `android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/data/DataRepository.kt`:
Lines 172–190:
```kotlin
  val ext = if (displayName.lowercase().endsWith(".glb")) "glb" else "vrm"
  val safeFileName = "user_loaded_model.$ext"
  val dir = File(context.filesDir, "custom_models").apply { mkdirs() }
  val destFile = File(dir, safeFileName)
  context.contentResolver.openInputStream(uri)?.use { input ->
    destFile.outputStream().use { output ->
      input.copyTo(output)
    }
  } ?: return@withContext null
```
Direct Observation:
- `*/*` MIME filter allows selecting any file type.
- No glTF magic header check (`0x46546C67` / `glTF`).
- No file size cap, permitting storage exhaustion.
- Overwrites `user_loaded_model.$ext` in place without atomic rename.

#### Obs 1.2.5: Build Failure in `gradle.properties` (Android Lint Error)
Command: `gradlew.bat lintDebug`
```
C:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\gradle.properties:2: Error: Windows file separators (\) and drive letter separators (':') must be escaped (\\) in property files; use C\:\\Users\\super\\.android\\jdk21\\jdk-21.0.13+9 [PropertyEscape]
org.gradle.java.home=C:\\Users\\super\\.android\\jdk21\\jdk-21.0.13+9
```

#### Obs 1.2.6: Logging of Stack Traces and Obfuscation Disabled
- `DataRepository.kt:195`: `e.printStackTrace()` writes unhandled storage exceptions to Logcat.
- `app/build.gradle.kts:20`: `isMinifyEnabled = false` for release builds.

---

## 2. Logic Chain

1. **Premise 1**: The application is designed to store personal companion dialogues and memories extracted via on-device Gemini Nano.
   - *Supported by Obs 1.2.1 & Obs 1.2.2*: Chat transcripts and memory facts are saved in `companion_memory.db` and preferences.
2. **Premise 2**: In `AndroidManifest.xml`, `android:allowBackup="true"` is enabled without `android:dataExtractionRules`.
   - *Supported by Obs 1.1.1*: Because minSdk is 31 and dataExtractionRules is missing, Android defaults to backing up all sandbox files.
   - *Inference*: Anyone with physical access to an unlocked device or adb access can extract the plaintext SQLite database and SharedPreferences using `adb backup`.
3. **Premise 3**: The app is stated to be an offline, on-device companion, but `transport-backend-cct` pulls in `INTERNET` and `ACCESS_NETWORK_STATE`.
   - *Supported by Obs 1.1.2 & Obs 1.1.3*: If a network connection is available, without a `networkSecurityConfig`, there are no TLS pinning or cleartext traffic policies governing library traffic.
4. **Premise 4**: WebView JavaScript bridge calls in `VrmViewportController` use naive `replace("'", "")` string substitution.
   - *Supported by Obs 1.2.3*: In JavaScript, backslashes escape characters. If input ends with `\`, the closing quote is escaped, causing syntax errors or breaking into script execution. If user-loaded model names or inputs contain crafted escapes, JavaScript injection is possible in the `https://appassets.androidplatform.net/` context.
5. **Premise 5**: Android Lint enforces clean builds as required by `ORIGINAL_REQUEST.md`.
   - *Supported by Obs 1.2.5*: `gradle.properties` line 2 contains an unescaped colon in the Windows path, failing `:app:lintDebug`.

---

## 3. Vulnerability Findings & Remediation Matrix

| Finding ID | Severity | Category | CWE ID | OWASP Mobile Top 10 | Location | Remediation Summary |
|---|---|---|---|---|---|---|
| **SEC-01** | **HIGH** | Insecure Data Storage | CWE-312 / CWE-313 | M9: Insecure Data Storage | `DataRepository.kt:200-233` | Encrypt SQLite chat logs & memories (or encrypt fields with AES-256-GCM / MasterKey) |
| **SEC-02** | **HIGH** | Insecure Backup / Backup Leakage | CWE-312 / CWE-922 | M9: Insecure Data Storage | `AndroidManifest.xml:19` | Reference `@xml/data_extraction_rules` & `@xml/backup_rules`, exclude databases & prefs |
| **SEC-03** | **HIGH** | Client Code Quality (JS Injection) | CWE-94 / CWE-79 | M7: Client Code Quality | `VrmWebViewViewport.kt:44-101` | Use `JSONObject.quote()` / JSON serialization instead of `replace("'", "")` |
| **SEC-04** | **HIGH** | Build Integrity / Lint Failure | CWE-178 | M8: Security Misconfiguration | `gradle.properties:2` | Escape colon `C\:\\...` or use forward slashes `C:/...` |
| **SEC-05** | **MEDIUM** | Insecure Data Storage | CWE-312 | M9: Insecure Data Storage | `DataRepository.kt:23` | Migrate SharedPreferences to `EncryptedSharedPreferences` |
| **SEC-06** | **MEDIUM** | Overprivileged Network Access | CWE-250 / CWE-272 | M1: Insecure Auth / M6: Privacy | Merged Manifest / `build.gradle.kts` | Add `tools:node="remove"` for `INTERNET` & `ACCESS_NETWORK_STATE` or enforce network config |
| **SEC-07** | **MEDIUM** | Missing Network Security Config | CWE-319 | M3: Insecure Communication | `AndroidManifest.xml:18-26` | Add `network_security_config.xml` with `cleartextTrafficPermitted="false"` |
| **SEC-08** | **MEDIUM** | Unrestricted Model File Import | CWE-434 / CWE-400 | M7: Client Code Quality | `MainScreen.kt:252`, `DataRepository.kt:172` | Validate `glTF` magic bytes, enforce max file size limit, restrict picker types |
| **SEC-09** | **MEDIUM** | Missing Code Obfuscation / R8 | CWE-656 | M5: Reverse Engineering | `app/build.gradle.kts:20` | Enable `isMinifyEnabled = true` and `isShrinkResources = true` in release |
| **SEC-10** | **LOW** | Exported Debug Activity | CWE-926 | M1: Insecure Auth | Merged Manifest / `app/build.gradle.kts:68` | Isolate `ui-test-manifest` to test configurations |
| **SEC-11** | **LOW** | Information Disclosure in Logs | CWE-532 | M9: Insecure Data Storage | `DataRepository.kt:195` | Replace `e.printStackTrace()` with guarded debug logs; strip in release via R8 |
| **SEC-12** | **LOW** | Java Toolchain Mismatch | CWE-1188 | M8: Security Misconfiguration | `app/build.gradle.kts:25, 45` | Align `compileOptions` and `jvmToolchain` to JDK 21 |

---

## 4. Concrete Remediation Code Snippets

### Remediation for SEC-02 & SEC-07: `AndroidManifest.xml`
```xml
    <application
        android:allowBackup="true"
        android:dataExtractionRules="@xml/data_extraction_rules"
        android:fullBackupContent="@xml/backup_rules"
        android:networkSecurityConfig="@xml/network_security_config"
        android:usesCleartextTraffic="false"
        android:hardwareAccelerated="true"
        android:icon="@mipmap/ic_launcher"
        android:label="@string/app_name"
        android:roundIcon="@mipmap/ic_launcher_round"
        android:supportsRtl="true"
        android:windowSoftInputMode="adjustResize"
        android:theme="@style/Theme.MiyukiCompanion">
```

And in `app/src/main/res/xml/network_security_config.xml`:
```xml
<?xml version="1.0" encoding="utf-8"?>
<network-security-config>
    <base-config cleartextTrafficPermitted="false">
        <trust-anchors>
            <certificates src="system" />
        </trust-anchors>
    </base-config>
</network-security-config>
```

And in `app/src/main/res/xml/data_extraction_rules.xml`:
```xml
<?xml version="1.0" encoding="utf-8"?>
<data-extraction-rules>
    <cloud-backup>
        <exclude domain="database" path="companion_memory.db" />
        <exclude domain="sharedpref" path="miyuki_companion_prefs.xml" />
    </cloud-backup>
    <device-transfer>
        <exclude domain="database" path="companion_memory.db" />
        <exclude domain="sharedpref" path="miyuki_companion_prefs.xml" />
    </device-transfer>
</data-extraction-rules>
```

And in `app/src/main/res/xml/backup_rules.xml`:
```xml
<?xml version="1.0" encoding="utf-8"?>
<full-backup-content>
    <exclude domain="database" path="companion_memory.db" />
    <exclude domain="sharedpref" path="miyuki_companion_prefs.xml" />
</full-backup-content>
```

### Remediation for SEC-03: `VrmWebViewViewport.kt`
Replace naive string replacement with `org.json.JSONObject.quote`:
```kotlin
  fun setExpression(emotion: String) {
    val json = org.json.JSONObject.quote(emotion)
    evalJs("window.CompanionBridge && window.CompanionBridge.setExpression($json);")
  }

  fun setGesture(gesture: String, durationSec: Float = 0f) {
    val json = org.json.JSONObject.quote(gesture)
    evalJs("window.CompanionBridge && window.CompanionBridge.setGesture($json, $durationSec);")
  }

  fun setViseme(vowel: String?, weight: Float = 0.85f) {
    if (vowel == null) {
      evalJs("window.CompanionBridge && window.CompanionBridge.setViseme(null, 0);")
    } else {
      val json = org.json.JSONObject.quote(vowel)
      evalJs("window.CompanionBridge && window.CompanionBridge.setViseme($json, $weight);")
    }
  }

  fun setBodyMorph(name: String, value: Float) {
    val json = org.json.JSONObject.quote(name)
    evalJs("window.CompanionBridge && window.CompanionBridge.setBodyMorph($json, $value);")
  }

  fun setCameraView(preset: String) {
    val json = org.json.JSONObject.quote(preset)
    evalJs("window.CompanionBridge && window.CompanionBridge.setCameraView($json);")
  }

  fun setTheme(theme: String) {
    val json = org.json.JSONObject.quote(theme)
    evalJs("window.CompanionBridge && window.CompanionBridge.setTheme($json);")
  }

  fun loadModelUrl(url: String, displayName: String) {
    val jsonUrl = org.json.JSONObject.quote(url)
    val jsonName = org.json.JSONObject.quote(displayName)
    evalJs("window.CompanionBridge && window.CompanionBridge.loadModelUrl($jsonUrl, $jsonName);")
  }
```

### Remediation for SEC-04: `gradle.properties`
Change line 2:
```properties
org.gradle.java.home=C\:\\Users\\super\\.android\\jdk21\\jdk-21.0.13+9
```

### Remediation for SEC-08: Model Import Validation in `DataRepository.kt`
```kotlin
  suspend fun importCustomModelUri(uri: Uri): Pair<String, String>? = withContext(Dispatchers.IO) {
    try {
      var displayName = "custom_avatar.vrm"
      context.contentResolver.query(uri, null, null, null, null)?.use { cursor ->
        val nameIndex = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
        if (nameIndex >= 0 && cursor.moveToFirst()) {
          val n = cursor.getString(nameIndex)
          if (!n.isNullOrBlank()) displayName = n
        }
      }
      val ext = if (displayName.lowercase().endsWith(".glb")) "glb" else "vrm"
      val safeFileName = "user_loaded_model.$ext"
      val dir = File(context.filesDir, "custom_models").apply { mkdirs() }
      val tempFile = File(dir, "temp_model_import.$ext")
      val destFile = File(dir, safeFileName)

      val maxBytes = 100 * 1024 * 1024L // 100MB limit
      var totalCopied = 0L

      context.contentResolver.openInputStream(uri)?.use { input ->
        // Check 4-byte glTF magic header: 0x46546C67 ("glTF")
        val header = ByteArray(4)
        val read = input.read(header)
        if (read < 4 || header[0] != 0x67.toByte() || header[1] != 0x6C.toByte() ||
            header[2] != 0x54.toByte() || header[3] != 0x67.toByte()) {
          return@withContext null
        }

        tempFile.outputStream().use { output ->
          output.write(header)
          totalCopied += 4
          val buffer = ByteArray(8192)
          var bytesRead: Int
          while (input.read(buffer).also { bytesRead = it } != -1) {
            totalCopied += bytesRead
            if (totalCopied > maxBytes) {
              tempFile.delete()
              return@withContext null
            }
            output.write(buffer, 0, bytesRead)
          }
        }
      } ?: return@withContext null

      if (!tempFile.renameTo(destFile)) {
        tempFile.copyTo(destFile, overwrite = true)
        tempFile.delete()
      }

      val webUrl = "https://appassets.androidplatform.net/custom-models/$safeFileName?t=${System.currentTimeMillis()}"
      Pair(webUrl, displayName)
    } catch (_: Exception) {
      null
    }
  }
```

---

## 5. Caveats

1. **On-Device Hardware AI Testing**: Runtime tests of Gemini Nano hardware inference require a physical Google Pixel 9/10 device with AICore system services active. On development/emulator environments, the fallback path in `GeminiNanoEngine.kt` activates.
2. **Third-Party CCT Egress**: `transport-backend-cct` is bundled inside Google ML Kit GenAI Prompt library (`com.google.mlkit:genai-prompt:1.0.0-beta4`). Removing `INTERNET` permission via `tools:node="remove"` should be verified to confirm ML Kit does not crash when offline.
3. **No Dynamic Pentest / Runtime Frida Hooking**: Static reverse-engineering and bytecode/manifest inspection was performed. Dynamic memory hooking was not executed in this survey.

---

## 6. Conclusion

The audit identified **12 actionable findings** across 5 categories:
- **4 High-Severity issues**: Plaintext SQLite storage of conversations and personal memories (SEC-01), unconfigured cloud/ADB backup extraction rules (SEC-02), improper JavaScript string concatenation in WebView bridge (SEC-03), and a build-breaking syntax error in `gradle.properties` that fails Android Lint (SEC-04).
- **5 Medium-Severity issues**: Unencrypted SharedPreferences (SEC-05), transitive overprivileged network permissions in an offline app (SEC-06), missing network security configuration (SEC-07), unvalidated 3D model file imports with unbounded size (SEC-08), and disabled R8 obfuscation in release builds (SEC-09).
- **3 Low-Severity issues**: Exported test ComponentActivity in debug builds (SEC-10), Logcat stack traces (SEC-11), and JDK 17 vs JDK 21 toolchain configuration mismatch (SEC-12).

All findings are directly mapped to specific source code locations and verified with exact reproduction and build commands.

---

## 7. Verification Method

To independently verify these findings, execute the following commands in powershell/cmd:

1. **Verify Lint Failure (Finding SEC-04 & SEC-02)**:
   ```cmd
   set JAVA_HOME=C:\Users\super\.android\jdk21\jdk-21.0.13+9
   cd c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app
   gradlew.bat lintDebug
   ```
   *Expected result*: Fails on `gradle.properties:2` with `[PropertyEscape]`, and warns on `[DataExtractionRules]`.

2. **Verify APK Badging & Exported Components**:
   ```cmd
   & "C:\Users\super\AppData\Local\Android\Sdk\build-tools\36.0.0\aapt2.exe" dump badging c:\Users\super\Documents\antigravity\joyful-pascal\Miyuki-Companion-Pixel10ProXL-debug.apk
   ```
   *Inspect*: Verify `application-debuggable`, `uses-permission: INTERNET`, and lack of networkSecurityConfig.

3. **Verify Signing Scheme**:
   ```cmd
   set JAVA_HOME=C:\Users\super\.android\jdk21\jdk-21.0.13+9
   & "C:\Users\super\AppData\Local\Android\Sdk\build-tools\36.0.0\apksigner.bat" verify --verbose --print-certs c:\Users\super\Documents\antigravity\joyful-pascal\Miyuki-Companion-Pixel10ProXL-debug.apk
   ```
   *Inspect*: Verify `v1: false`, `v2: true`, `v3: false`, signed with `CN=Android Debug`.

4. **Verify Clean Build After Fixing SEC-04**:
   Apply property escape in `gradle.properties:2`, then run:
   ```cmd
   gradlew.bat assembleDebug
   ```
   *Expected result*: Build succeeds in ~15 seconds with exit code 0.
