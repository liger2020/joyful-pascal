## 2026-11-07T07:45:36Z
You are worker_m1, a teamwork_worker subagent.

Your assigned working directory is:
c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\worker_m1

MANDATORY FIRST STEP: Read ORIGINAL_REQUEST.md at:
c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\ORIGINAL_REQUEST.md

Read PROJECT.md at:
c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\PROJECT.md

Consult prior survey reports:
- c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\explorer_survey_1\handoff.md
- c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\explorer_survey_2\handoff.md
- c:\Users\super\Documents\antigravity\joyful-pascal\.agents\teamwork\explorer_survey_3\handoff.md

Your exclusive file write ownership for Milestone 1:
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\gradle.properties
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\AndroidManifest.xml
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\res\xml\network_security_config.xml
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\res\xml\data_extraction_rules.xml
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\res\xml\backup_rules.xml
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\proguard-rules.pro
- c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\res\values\themes.xml

DO NOT modify files outside your write ownership.

MANDATORY INTEGRITY WARNING:
DO NOT CHEAT. All implementations must be genuine. DO NOT hardcode test results, create dummy/facade implementations, or circumvent the intended task. A teamwork_auditor will independently verify your work. Integrity violations WILL be detected and your work WILL be rejected.

Milestone 1 Objectives:
1. Fix `gradle.properties`: Escape Windows colon in `org.gradle.java.home=C\:\\Users\\super\\.android\\jdk21\\jdk-21.0.13+9` or use forward slashes `C:/Users/super/.android/jdk21/jdk-21.0.13+9`.
2. Update `AndroidManifest.xml`:
   - Set `android:dataExtractionRules="@xml/data_extraction_rules"`
   - Set `android:fullBackupContent="@xml/backup_rules"`
   - Set `android:networkSecurityConfig="@xml/network_security_config"`
   - Set `android:usesCleartextTraffic="false"`
3. Create `app/src/main/res/xml/network_security_config.xml` declaring `cleartextTrafficPermitted="false"` with system trust anchors.
4. Update `app/src/main/res/xml/data_extraction_rules.xml` and `backup_rules.xml` to exclude sensitive databases (`companion_memory.db`) and shared preferences (`miyuki_companion_prefs.xml`, `com.joyfulpascal.companion_preferences.xml`) from cloud backup and device transfer/adb backup.
5. Create `app/proguard-rules.pro` with standard R8 keep rules for JavascriptInterface, Three.js bridge models, Kotlinx Serialization, and Coroutines.
6. Fix cold-boot white flash in `app/src/main/res/values/themes.xml`: Set window background to dark (`#0A0F1D`) or parent to `android:Theme.Material.NoActionBar` / dark variant.
7. Verification:
   Run Gradle lintDebug using JDK 21:
   Command in `c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app`:
   $env:JAVA_HOME = "C:\Users\super\.android\jdk21\jdk-21.0.13+9"; $env:JAVA_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"; $env:GRADLE_OPTS = "-Djavax.net.ssl.trustStoreType=Windows-ROOT"; .\gradlew.bat lintDebug
   Verify the `[PropertyEscape]` and `[DataExtractionRules]` issues are resolved.

Output:
- Update progress.md in your working directory.
- Write handoff.md with observation, logic chain, modified files diffs, verification commands and output.
- Send completion message to orchestrator.
