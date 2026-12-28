# Miyuki Companion Proguard / R8 Configuration

# 1. WebView JavascriptInterface Keep Rules
-keepclassmembers class * {
    @android.webkit.JavascriptInterface <methods>;
}

# 2. Companion Three.js Bridge, Sync Envelope & Persistence Data Models
-keep @kotlinx.serialization.Serializable class com.joyfulpascal.companion.** { *; }
-keep enum com.joyfulpascal.companion.data.MessageRole { *; }
-keep enum com.joyfulpascal.companion.data.MemoryCategory { *; }
-keep enum com.joyfulpascal.companion.ai.AssistantActionKind { *; }

# 3. Kotlinx Serialization
-keepattributes *Annotation*, InnerClasses
-dontnote kotlinx.serialization.SerializationKt

-if @kotlinx.serialization.Serializable class **
-keepclassmembers class <1> {
    *** Companion;
}

-keepclasseswithmembers class * {
    kotlinx.serialization.KSerializer serializer(...);
}

-keepclassmembers class * {
    @kotlinx.serialization.Serializable <fields>;
}

-keepclassmembers class * {
    @kotlinx.serialization.SerialName <fields>;
}

-keepnames class * implements kotlinx.serialization.KSerializer
-keepclassmembers class * implements kotlinx.serialization.KSerializer {
    static ** INSTANCE;
    <fields>;
}

# 4. Kotlinx Coroutines
-dontwarn kotlinx.coroutines.**
-keepnames class kotlinx.coroutines.internal.MainDispatcherFactory {}
-keepnames class kotlinx.coroutines.CoroutineExceptionHandler {}
-keepclassmembers class kotlinx.coroutines.** {
    volatile <fields>;
}

# 5. Google ML Kit GenAI Prompt API / AICore
-keep class com.google.mlkit.genai.** { *; }
-dontwarn com.google.mlkit.genai.**

# 6. Dependency Injection ViewModel & Factory
-keep class com.joyfulpascal.companion.ui.main.MainScreenViewModelFactory { *; }
-keepclassmembers class com.joyfulpascal.companion.ui.main.MainScreenViewModel {
    public <init>(android.app.Application);
}

# 7. Home-Screen Quick Companion AppWidget Receiver & U18 Jetpack Glance + WorkManager
-keep class com.joyfulpascal.companion.widget.MiyukiQuickWidgetProvider { *; }
-keep class com.joyfulpascal.companion.widget.MiyukiGlanceWidget { *; }
-keep class com.joyfulpascal.companion.widget.MiyukiGlanceWidgetReceiver { *; }
-keep class com.joyfulpascal.companion.widget.** implements androidx.glance.appwidget.action.ActionCallback { *; }
-keep class com.joyfulpascal.companion.sync.LanMeshSyncWorker { *; }

# 8. Opt-In Unity 6 Unity-as-a-Library (UaaL) Bridge
-keep class com.joyfulpascal.companion.ui.components.MiyukiUnityReceiver { *; }
-keep class com.unity3d.player.** { *; }
-dontwarn com.unity3d.player.**
