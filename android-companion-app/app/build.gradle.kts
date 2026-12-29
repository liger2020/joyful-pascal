plugins {
  alias(libs.plugins.android.application)
  alias(libs.plugins.compose.compiler)
  alias(libs.plugins.kotlin.serialization)
}

val unityLibraryDir = rootProject.file("unityLibrary")
val miyukiUnityEnabled =
  (project.findProperty("miyukiEnableUnity")?.toString()?.equals("true", ignoreCase = true) == true) &&
    unityLibraryDir.isDirectory &&
    File(unityLibraryDir, "build.gradle").isFile

android {
  namespace = "com.joyfulpascal.companion"
  compileSdk = 36
  defaultConfig {
    applicationId = "com.joyfulpascal.companion"
    minSdk = 31
    targetSdk = 36
    versionCode = (project.findProperty("miyukiVersionCode")?.toString()?.toIntOrNull() ?: 30000)
    versionName = (project.findProperty("miyukiVersionName")?.toString() ?: "3.0.0")
    testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    if (miyukiUnityEnabled) {
      ndk {
        abiFilters += listOf("arm64-v8a")
      }
    }
  }

  sourceSets {
    getByName("main") {
      kotlin.directories.add(if (miyukiUnityEnabled) "src/unityEnabled/kotlin" else "src/unityDisabled/kotlin")
    }
  }

  lint {
    abortOnError = true
    lintConfig = file("lint.xml")
    disable += setOf(
      "AndroidGradlePluginVersion",
      "GradleDependency",
      "NewerVersionAvailable"
    )
  }

  buildTypes {
    release {
      isMinifyEnabled = true
      isShrinkResources = true
      proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
    }
  }
  compileOptions {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
  }
  testOptions {
    unitTests.isReturnDefaultValues = true
  }
  buildFeatures {
    compose = true
    aidl = false
    buildConfig = false
    shaders = false
  }
  androidResources {
    noCompress += listOf("vrm", "glb", "gltf", "ktx2", "hdr", "wasm", "vrma", "unity3d", "ress", "resource", "obb")
  }
  packaging {
    resources {
      excludes += "/META-INF/{AL2.0,LGPL2.1}"
    }
  }
}

kotlin {
  jvmToolchain(17)
}

dependencies {
  val composeBom = platform(libs.androidx.compose.bom)
  implementation(composeBom)
  androidTestImplementation(composeBom)

  // Core Android & Lifecycle
  implementation(libs.androidx.core.ktx)
  implementation(libs.androidx.lifecycle.runtime.ktx)
  implementation(libs.androidx.activity.compose)
  implementation(libs.androidx.lifecycle.runtime.compose)
  implementation(libs.androidx.lifecycle.viewmodel.compose)
  implementation(libs.kotlinx.coroutines.android)
  implementation(libs.kotlinx.serialization.json)

  // Jetpack Compose UI & Material 3
  implementation(libs.androidx.compose.ui)
  implementation(libs.androidx.compose.ui.tooling.preview)
  implementation(libs.androidx.compose.material3)
  implementation(libs.androidx.compose.material.icons.extended)
  debugImplementation(libs.androidx.compose.ui.tooling)
  debugImplementation(libs.androidx.compose.ui.test.manifest)

  // WebViewAssetLoader for offline 60-120Hz Three.js + @pixiv/three-vrm 3D Viewport
  implementation(libs.androidx.webkit)

  // U18: Wi-Fi-only Background LAN CRDT Mesh Sync & Interactive Jetpack Glance Home-Screen Widgets
  implementation(libs.androidx.work.runtime.ktx)
  implementation(libs.androidx.glance.appwidget)
  implementation(libs.androidx.glance.material3)

  // Opt-In Unity 6 ARM64 Vulkan URP Unity-as-a-Library module (enabled only via -PmiyukiEnableUnity=true)
  if (miyukiUnityEnabled) {
    implementation(project(":unityLibrary"))
  }

  // Built-in On-Device Gemini Nano via Google AICore (ML Kit GenAI Prompt API)
  implementation(libs.mlkit.genai.prompt)

  // U7: Strictly Optional Google ARCore Depth API (graceful fallback to Camera2 when unsupported)
  implementation(libs.google.ar.core)

  // Tests
  testImplementation(libs.junit)
  testImplementation(libs.kotlinx.coroutines.test)
  testImplementation(libs.androidx.work.testing)
  androidTestImplementation(libs.androidx.compose.ui.test.junit4)
  androidTestImplementation(libs.androidx.test.core)
  androidTestImplementation(libs.androidx.test.ext.junit)
  androidTestImplementation(libs.androidx.test.runner)
  androidTestImplementation(libs.androidx.test.espresso.core)
}
