package com.joyfulpascal.companion

import java.io.File

/**
 * Shared test helper for reading the modularized Android 3D WebView viewer
 * (`index.html`, `styles.css`, and `src/` ES modules) in deterministic topological order.
 */
object ViewerTestBundle {

  val MODULE_ORDER = listOf(
    "state.js",
    "expressions.js",
    "lipSyncCoarticulation.js",
    "scene.js",
    "postfx.js",
    "animePolish.js",
    "contactShadow.js",
    "pbrStyle.js",
    "gaussianSplat.js",
    "rooms.js",
    "vrmaPlayer.js",
    "loader.js",
    "groupDance.js",
    "motionMatching.js",
    "arDepthOcclusion.js",
    "arWalk.js",
    "interactivePlay.js",
    "deskPhotoWall.js",
    "wardrobeStudio.js",
    "holoChalkBoard.js",
    "lookDevLab.js",
    "lumenMirrorLight.js",
    "moodWeather.js",
    "cinemaStudio.js",
    "bridge.js",
    "animationLoop.js",
    "main.js"
  )

  fun locateViewerDir(): File {
    val candidates = listOf(
      File("src/main/assets/viewer"),
      File("app/src/main/assets/viewer"),
      File("android-companion-app/app/src/main/assets/viewer")
    )
    return candidates.firstOrNull { it.isDirectory && File(it, "index.html").isFile }
      ?: error("Could not locate assets/viewer directory from ${File(".").absolutePath}")
  }

  fun locateMainUiDir(): File {
    val candidates = listOf(
      File("src/main/kotlin/com/joyfulpascal/companion/ui"),
      File("app/src/main/kotlin/com/joyfulpascal/companion/ui"),
      File("android-companion-app/app/src/main/kotlin/com/joyfulpascal/companion/ui")
    )
    return candidates.firstOrNull { it.isDirectory }
      ?: error("Could not locate ui directory from ${File(".").absolutePath}")
  }

  fun readIndexHtml(): String {
    return File(locateViewerDir(), "index.html").readText(Charsets.UTF_8)
  }

  fun readStylesCss(): String {
    return File(locateViewerDir(), "styles.css").readText(Charsets.UTF_8)
  }

  fun readModule(moduleFileName: String): String {
    val cleanName = moduleFileName.removePrefix("src/")
    val file = File(locateViewerDir(), "src/$cleanName")
    require(file.isFile) { "Missing viewer ES module: ${file.absolutePath}" }
    return file.readText(Charsets.UTF_8)
  }

  fun readAllSourceModules(): Map<String, String> {
    val viewerDir = locateViewerDir()
    val srcDir = File(viewerDir, "src")
    val ordered = linkedMapOf<String, String>()
    for (name in MODULE_ORDER) {
      val file = File(srcDir, name)
      require(file.isFile) { "Missing ordered viewer ES module: ${file.absolutePath}" }
      ordered[name] = file.readText(Charsets.UTF_8)
    }
    return ordered
  }

  fun readCombinedViewerText(): String {
    val sb = StringBuilder()
    sb.append(readIndexHtml()).append('\n')
    sb.append(readStylesCss()).append('\n')
    for ((name, text) in readAllSourceModules()) {
      sb.append("// --- src/").append(name).append(" ---\n")
      sb.append(text).append('\n')
    }
    return sb.toString()
  }

  fun readCombinedMainUiText(): String {
    val uiDir = locateMainUiDir()
    val mainScreen = File(uiDir, "main/MainScreen.kt")
    require(mainScreen.isFile) { "Missing MainScreen.kt: ${mainScreen.absolutePath}" }
    val componentsDir = File(uiDir, "components")
    val sb = StringBuilder(mainScreen.readText(Charsets.UTF_8)).append('\n')
    if (componentsDir.isDirectory) {
      componentsDir.listFiles { f -> f.isFile && f.extension == "kt" }
        ?.sortedBy { it.name }
        ?.forEach { file ->
          sb.append("// --- ").append(file.name).append(" ---\n")
          sb.append(file.readText(Charsets.UTF_8)).append('\n')
        }
    }
    return sb.toString()
  }
}
