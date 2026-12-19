pluginManagement {
  repositories {
    google {
      content {
        includeGroupByRegex("androidx.*")
        includeGroupByRegex("com\\.android.*")
        includeGroupByRegex("com\\.google.*")
      }
    }
    mavenCentral()
    gradlePluginPortal()
  }
}

dependencyResolutionManagement {
  repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
  repositories {
    google {
      content {
        includeGroupByRegex("androidx.*")
        includeGroupByRegex("com\\.android.*")
        includeGroupByRegex("com\\.google.*")
      }
    }
    mavenCentral()
  }
}

plugins {
  id("org.gradle.toolchains.foojay-resolver-convention") version "1.0.0"
}

rootProject.name = "Miyuki Companion"

include(":app")

val miyukiEnableUnityRequested = providers.gradleProperty("miyukiEnableUnity")
  .map { it.equals("true", ignoreCase = true) }
  .orElse(false)
  .get()
val unityLibraryDir = file("unityLibrary")
if (miyukiEnableUnityRequested && unityLibraryDir.isDirectory && File(unityLibraryDir, "build.gradle").isFile) {
  include(":unityLibrary")
  project(":unityLibrary").projectDir = unityLibraryDir
}
