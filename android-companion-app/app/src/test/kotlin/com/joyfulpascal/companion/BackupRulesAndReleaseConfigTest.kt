package com.joyfulpascal.companion

import java.io.File
import javax.xml.parsers.DocumentBuilderFactory
import org.junit.Assert.assertTrue
import org.junit.Test
import org.w3c.dom.Element

class BackupRulesAndReleaseConfigTest {

  private fun resolveAppFile(relativePath: String): File {
    val direct = File(relativePath)
    if (direct.exists()) return direct
    return File("app/$relativePath")
  }

  private fun collectExcludePairs(parent: Element): Set<Pair<String, String>> {
    val nodes = parent.getElementsByTagName("exclude")
    val result = HashSet<Pair<String, String>>()
    for (i in 0 until nodes.length) {
      val el = nodes.item(i) as? Element ?: continue
      result.add(el.getAttribute("domain") to el.getAttribute("path"))
    }
    return result
  }

  private val requiredExclusions = setOf(
    "file" to "custom_dances",
    "file" to "custom_models",
    "file" to "custom_splats",
    "file" to "custom_accessories",
    "file" to "creator_packs",
    "file" to "photo_diary",
    "database" to ".",
    "sharedpref" to "miyuki_companion_prefs.xml",
    "sharedpref" to "miyuki_widget_summary_prefs.xml",
    "file" to ".jvm_crypto_key",
    "root" to "app_webview"
  )

  @Test
  fun testBackupRulesXml_excludesSensitiveAndLargeUserDirectories() {
    val file = resolveAppFile("src/main/res/xml/backup_rules.xml")
    assertTrue("backup_rules.xml must exist", file.exists())

    val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(file)
    val excludes = collectExcludePairs(doc.documentElement)

    for (expected in requiredExclusions) {
      assertTrue(
        "backup_rules.xml missing exclude domain=${expected.first} path=${expected.second}",
        excludes.contains(expected)
      )
    }
  }

  @Test
  fun testDataExtractionRulesXml_excludesSensitiveDataInCloudBackupAndDeviceTransfer() {
    val file = resolveAppFile("src/main/res/xml/data_extraction_rules.xml")
    assertTrue("data_extraction_rules.xml must exist", file.exists())

    val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(file)
    for (sectionTag in listOf("cloud-backup", "device-transfer")) {
      val sectionNodes = doc.documentElement.getElementsByTagName(sectionTag)
      assertTrue("data_extraction_rules.xml must contain <$sectionTag>", sectionNodes.length == 1)
      val sectionEl = sectionNodes.item(0) as Element
      val excludes = collectExcludePairs(sectionEl)

      for (expected in requiredExclusions) {
        assertTrue(
          "data_extraction_rules.xml <$sectionTag> missing exclude domain=${expected.first} path=${expected.second}",
          excludes.contains(expected)
        )
      }
    }
  }

  @Test
  fun testReleaseBuildAndProguardRules_hardenR8AndVersioning() {
    val gradleFile = resolveAppFile("build.gradle.kts")
    assertTrue("app/build.gradle.kts must exist", gradleFile.exists())
    val gradleText = gradleFile.readText()
    assertTrue("Release must enable isMinifyEnabled = true", gradleText.contains("isMinifyEnabled = true"))
    assertTrue("Release must enable isShrinkResources = true", gradleText.contains("isShrinkResources = true"))
    assertTrue("versionCode must support miyukiVersionCode property", gradleText.contains("miyukiVersionCode"))
    assertTrue("versionName must support miyukiVersionName property", gradleText.contains("miyukiVersionName"))

    val proguardFile = resolveAppFile("proguard-rules.pro")
    assertTrue("proguard-rules.pro must exist", proguardFile.exists())
    val proguardText = proguardFile.readText()
    assertTrue(
      "Proguard must keep all @Serializable classes under com.joyfulpascal.companion.**",
      proguardText.contains("-keep @kotlinx.serialization.Serializable class com.joyfulpascal.companion.**")
    )
    assertTrue(
      "Proguard must keep MessageRole enum",
      proguardText.contains("-keep enum com.joyfulpascal.companion.data.MessageRole")
    )
    assertTrue(
      "Proguard must keep MemoryCategory enum",
      proguardText.contains("-keep enum com.joyfulpascal.companion.data.MemoryCategory")
    )
    assertTrue(
      "Proguard must keep MiyukiGlanceWidget",
      proguardText.contains("-keep class com.joyfulpascal.companion.widget.MiyukiGlanceWidget")
    )
    assertTrue(
      "Proguard must keep MiyukiGlanceWidgetReceiver",
      proguardText.contains("-keep class com.joyfulpascal.companion.widget.MiyukiGlanceWidgetReceiver")
    )

    val webViewFile = resolveAppFile("src/main/kotlin/com/joyfulpascal/companion/ui/components/VrmWebViewViewport.kt")
    assertTrue("VrmWebViewViewport.kt must exist", webViewFile.exists())
    val webViewText = webViewFile.readText()
    assertTrue(
      "onBridgeReady must declare @JvmOverloads for 0-arg JS calls",
      Regex("""@JavascriptInterface\s+@JvmOverloads\s+fun\s+onBridgeReady\(""").containsMatchIn(webViewText)
    )
  }
}
