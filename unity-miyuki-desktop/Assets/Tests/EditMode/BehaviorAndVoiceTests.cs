using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Desktop.Behavior;
using JoyfulPascal.Desktop.Core;
using JoyfulPascal.Desktop.Desktop;
using JoyfulPascal.Desktop.Storage;
using JoyfulPascal.Desktop.Voice;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using JoyfulPascal.Miyuki.Core;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class BehaviorAndVoiceTests
    {
        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs { get; set; } = 1763550000000L;
            public DateTime LocalNow { get; set; } = new DateTime(2026, 11, 19, 15, 0, 0);
            public float RealtimeSinceStartup { get; set; } = 10f;

            public void AdvanceSeconds(float seconds)
            {
                RealtimeSinceStartup += seconds;
                UtcNowMs += (long)(seconds * 1000.0);
            }
        }

        private sealed class MockVoiceProvider : IVoiceProvider
        {
            public bool IsSpeaking { get; set; }
            public string ActiveVoiceName => "Mock Zira";
            public string LastSpokenText { get; private set; }
            public float LastRate { get; private set; }
            public float LastVolume { get; private set; }
            public int SpeakCallCount { get; private set; }
            public int StopCallCount { get; private set; }
            public bool Disposed { get; private set; }

            public void Speak(string text, float rate, float volume)
            {
                SpeakCallCount++;
                LastSpokenText = text;
                LastRate = rate;
                LastVolume = volume;
                IsSpeaking = true;
            }

            public void Stop()
            {
                StopCallCount++;
                IsSpeaking = false;
            }

            public void Dispose()
            {
                Disposed = true;
                IsSpeaking = false;
            }
        }

        private sealed class MockStartupRegistryAdapter : IStartupRegistryAdapter
        {
            private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public int SetCount { get; private set; }
            public int DeleteCount { get; private set; }

            public bool TryGetRunValue(string valueName, out string value)
            {
                return _values.TryGetValue(valueName, out value);
            }

            public bool SetRunValue(string valueName, string value)
            {
                SetCount++;
                _values[valueName] = value;
                return true;
            }

            public bool DeleteRunValue(string valueName)
            {
                DeleteCount++;
                _values.Remove(valueName);
                return true;
            }
        }

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "MiyukiM3Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        // ---------------------------------------------------------------------
        // 1. PomodoroFocusController Tests
        // ---------------------------------------------------------------------
        [Test]
        public void PomodoroFocusController_ProgressesFourCyclesToLongBreak_AndHandlesControls()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus);

            var phaseEvents = new List<PomodoroPhaseChangedEvent>();
            var speechEvents = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<PomodoroPhaseChangedEvent>(e => phaseEvents.Add(e));
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speechEvents.Add(e));

            var pomodoro = new PomodoroFocusController();
            pomodoro.Initialize(context);
            pomodoro.Configure(workMin: 1, shortBreakMin: 1, longBreakMin: 3, cyclesBeforeLongBreak: 4);

            Assert.That(pomodoro.CurrentPhase, Is.EqualTo(PomodoroPhase.Idle));

            // Tray toggle starts focus
            bus.Publish(new TrayFocusTimerRequestedEvent());
            Assert.That(pomodoro.CurrentPhase, Is.EqualTo(PomodoroPhase.FocusWork));
            Assert.That(pomodoro.IsRunning, Is.True);
            Assert.That(pomodoro.RemainingSeconds, Is.EqualTo(60f).Within(0.01f));

            // Tray toggle pauses and resumes
            bus.Publish(new TrayFocusTimerRequestedEvent());
            Assert.That(pomodoro.IsPaused, Is.True);
            Assert.That(pomodoro.IsRunning, Is.False);

            clock.AdvanceSeconds(30f);
            pomodoro.Tick(30f);
            Assert.That(pomodoro.RemainingSeconds, Is.EqualTo(60f).Within(0.01f), "Paused timer must not count down.");

            bus.Publish(new TrayFocusTimerRequestedEvent());
            Assert.That(pomodoro.IsRunning, Is.True);

            // Cycle 1 -> ShortBreak via tick
            clock.AdvanceSeconds(60.1f);
            pomodoro.Tick(60.1f);
            Assert.That(pomodoro.CompletedFocusCycles, Is.EqualTo(1));
            Assert.That(pomodoro.CurrentPhase, Is.EqualTo(PomodoroPhase.ShortBreak));
            Assert.That(speechEvents.Count, Is.EqualTo(1));

            // Cycle 2..3 via SkipPhase
            pomodoro.SkipPhase(); // ShortBreak -> FocusWork
            Assert.That(pomodoro.CurrentPhase, Is.EqualTo(PomodoroPhase.FocusWork));
            pomodoro.SkipPhase(); // Focus 2 -> ShortBreak
            Assert.That(pomodoro.CompletedFocusCycles, Is.EqualTo(2));
            Assert.That(pomodoro.CurrentPhase, Is.EqualTo(PomodoroPhase.ShortBreak));

            pomodoro.SkipPhase(); // ShortBreak -> FocusWork
            pomodoro.SkipPhase(); // Focus 3 -> ShortBreak
            Assert.That(pomodoro.CompletedFocusCycles, Is.EqualTo(3));
            Assert.That(pomodoro.CurrentPhase, Is.EqualTo(PomodoroPhase.ShortBreak));

            // Cycle 4 -> LongBreak
            pomodoro.SkipPhase(); // ShortBreak -> FocusWork
            pomodoro.SkipPhase(); // Focus 4 -> LongBreak
            Assert.That(pomodoro.CompletedFocusCycles, Is.EqualTo(4));
            Assert.That(pomodoro.CurrentPhase, Is.EqualTo(PomodoroPhase.LongBreak));
            Assert.That(pomodoro.RemainingSeconds, Is.EqualTo(180f).Within(0.01f));

            // Reset returns to Idle
            pomodoro.Reset();
            Assert.That(pomodoro.CurrentPhase, Is.EqualTo(PomodoroPhase.Idle));
            Assert.That(pomodoro.CompletedFocusCycles, Is.EqualTo(0));
            Assert.That(pomodoro.RemainingSeconds, Is.EqualTo(0f));

            pomodoro.Shutdown();
        }

        [Test]
        public void PomodoroFocusController_SuppressesBreakSpeechDuringFullscreenDnd()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus);

            var speechEvents = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speechEvents.Add(e));

            var pomodoro = new PomodoroFocusController();
            pomodoro.Initialize(context);
            pomodoro.Configure(workMin: 1, shortBreakMin: 1, longBreakMin: 5, cyclesBeforeLongBreak: 4);

            bus.Publish(new FullscreenDndChangedEvent(true));
            pomodoro.StartFocus();
            clock.AdvanceSeconds(61f);
            pomodoro.Tick(61f);

            Assert.That(pomodoro.CurrentPhase, Is.EqualTo(PomodoroPhase.ShortBreak));
            Assert.That(pomodoro.CompletedFocusCycles, Is.EqualTo(1));
            Assert.That(speechEvents, Is.Empty, "Break voice/nudge event must be suppressed during Fullscreen DND.");

            pomodoro.Shutdown();
        }

        // ---------------------------------------------------------------------
        // 2. IdleAutonomyController Tests
        // ---------------------------------------------------------------------
        [Test]
        public void IdleAutonomyController_EmitsBlinksOnNeutral_AndSuppressesOnHappyAndRelaxed()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus);

            string activeEmotion = "neutral";
            var observedBlinkWeights = new List<float>();

            var autonomy = new IdleAutonomyController(
                emotionReader: () => activeEmotion,
                blinkWriter: w => observedBlinkWeights.Add(w),
                speakingReader: () => false,
                randomSeed: 42);
            autonomy.Initialize(context);

            // Step in 0.03s slices over 7 seconds so we definitely hit the 2.8-6.2s blink window and 0.14s curve
            for (int i = 0; i < 240; i++)
            {
                clock.AdvanceSeconds(0.03f);
                autonomy.Tick(0.03f);
            }

            float maxNeutralBlink = 0f;
            for (int i = 0; i < observedBlinkWeights.Count; i++)
            {
                if (observedBlinkWeights[i] > maxNeutralBlink) maxNeutralBlink = observedBlinkWeights[i];
            }
            Assert.That(maxNeutralBlink, Is.GreaterThan(0.4f), "Expected natural blink peak on neutral emotion.");

            // Happy suppresses blinks
            observedBlinkWeights.Clear();
            activeEmotion = "happy";
            for (int i = 0; i < 240; i++)
            {
                clock.AdvanceSeconds(0.03f);
                autonomy.Tick(0.03f);
            }
            foreach (float w in observedBlinkWeights)
            {
                Assert.That(w, Is.EqualTo(0f), "Blinks must remain suppressed during happy emotion.");
            }

            // Relaxed also suppresses blinks
            observedBlinkWeights.Clear();
            activeEmotion = "relaxed";
            for (int i = 0; i < 240; i++)
            {
                clock.AdvanceSeconds(0.03f);
                autonomy.Tick(0.03f);
            }
            foreach (float w in observedBlinkWeights)
            {
                Assert.That(w, Is.EqualTo(0f), "Blinks must remain suppressed during relaxed emotion.");
            }

            autonomy.Shutdown();
        }

        [Test]
        public void IdleAutonomyController_SuppressesAmbientThoughtsDuringFocusSpeakingTypingAndDnd()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus);

            bool speaking = false;
            var speechEvents = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speechEvents.Add(e));

            var autonomy = new IdleAutonomyController(
                emotionReader: () => "neutral",
                speakingReader: () => speaking,
                randomSeed: 7);
            autonomy.Initialize(context);
            autonomy.Configure(enabled: true, minIntervalSeconds: 5f, maxIntervalSeconds: 5f);

            // Suppressed during FocusWork
            bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.FocusWork, 1500f, 0));
            clock.AdvanceSeconds(12f);
            autonomy.Tick(12f);
            Assert.That(speechEvents, Is.Empty);

            // Suppressed while speaking
            bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.Idle, 0f, 0));
            speaking = true;
            clock.AdvanceSeconds(12f);
            autonomy.Tick(12f);
            Assert.That(speechEvents, Is.Empty);

            // Suppressed while typing
            speaking = false;
            autonomy.SetUserTyping(true);
            clock.AdvanceSeconds(12f);
            autonomy.Tick(12f);
            Assert.That(speechEvents, Is.Empty);

            // Suppressed during Fullscreen DND
            autonomy.SetUserTyping(false);
            bus.Publish(new FullscreenDndChangedEvent(true));
            clock.AdvanceSeconds(12f);
            autonomy.Tick(12f);
            Assert.That(speechEvents, Is.Empty);

            // Fires once all suppressions clear
            bus.Publish(new FullscreenDndChangedEvent(false));
            clock.AdvanceSeconds(6f);
            autonomy.Tick(6f);
            Assert.That(speechEvents.Count, Is.EqualTo(1));
            Assert.That(speechEvents[0].IsAmbient, Is.True);

            autonomy.Shutdown();
        }

        // ---------------------------------------------------------------------
        // 3. ReminderAndTodoController (#3) Tests
        // ---------------------------------------------------------------------
        [Test]
        public void ReminderAndTodoController_EnforcesTodoCrudAndCap30_AndPersists()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var context = new CompanionContext(clock, bus);
            context.RegisterService<ICompanionStorage>(storage);

            var controller = new ReminderAndTodoController(storage);
            controller.Initialize(context);

            Assert.That(controller.AddTodo("   "), Is.Null, "Blank todo title must be rejected.");

            TodoItemDto first = controller.AddTodo("Finish Milestone 3 tests");
            Assert.That(first, Is.Not.Null);
            Assert.That(first.completed, Is.False);
            Assert.That(controller.ToggleTodo(first.id), Is.True);
            Assert.That(controller.Todos[0].completed, Is.True);

            for (int i = 1; i < ReminderAndTodoController.MaxTodos; i++)
            {
                Assert.That(controller.AddTodo($"Task #{i}"), Is.Not.Null);
            }
            Assert.That(controller.Todos.Count, Is.EqualTo(ReminderAndTodoController.MaxTodos));
            Assert.That(controller.AddTodo("Overflow Task"), Is.Null, "Todo list must enforce 30-item cap.");

            Assert.That(controller.DeleteTodo(first.id), Is.True);
            Assert.That(controller.Todos.Count, Is.EqualTo(29));
            controller.Shutdown();

            // Round-trip reload from encrypted storage
            var reloaded = new ReminderAndTodoController(storage);
            reloaded.Initialize(context);
            Assert.That(reloaded.Todos.Count, Is.EqualTo(29));
            reloaded.Shutdown();
        }

        [Test]
        public void ReminderAndTodoController_FiresOneOffAndRecurring_DefersDuringDndAndFocus_AndSnoozes()
        {
            var clock = new FakeClock { UtcNowMs = 1763550000000L };
            var bus = new CompanionEventBus();
            var storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var context = new CompanionContext(clock, bus);

            var triggered = new List<ReminderTriggeredEvent>();
            var speeches = new List<CompanionSpeechRequestedEvent>();
            bus.Subscribe<ReminderTriggeredEvent>(e => triggered.Add(e));
            bus.Subscribe<CompanionSpeechRequestedEvent>(e => speeches.Add(e));

            var controller = new ReminderAndTodoController(storage);
            controller.Initialize(context);

            CompanionReminderDto oneOff = controller.AddOneOffReminder("Check oven", delayMinutes: 2);
            CompanionReminderDto hydration = controller.SetRecurringWellnessReminder("hydration", "Drink water", repeatIntervalMinutes: 30, enabled: true);

            // Defer while FocusWork is active
            bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.FocusWork, 1200f, 0));
            clock.AdvanceSeconds(125f); // 2m 5s -> oneOff is due
            controller.Tick(0.1f);
            Assert.That(triggered, Is.Empty, "Reminders must defer during Pomodoro FocusWork.");

            // Un-defer when break begins -> fires immediately
            bus.Publish(new PomodoroPhaseChangedEvent(PomodoroPhase.ShortBreak, 300f, 1));
            controller.Tick(0.1f);
            Assert.That(triggered.Count, Is.EqualTo(1));
            Assert.That(triggered[0].ReminderId, Is.EqualTo(oneOff.id));
            Assert.That(triggered[0].IsRecurring, Is.False);
            Assert.That(speeches.Count, Is.EqualTo(1));
            Assert.That(speeches[0].Gesture, Is.EqualTo("Wave"));
            Assert.That(speeches[0].Emotion, Is.EqualTo("happy"));

            // One-off is now disabled until snoozed
            CompanionReminderDto persistedOneOff = FindReminder(controller.Reminders, oneOff.id);
            Assert.That(persistedOneOff.enabled, Is.False);

            // Snooze 5 minutes -> re-enables and triggers after 5 minutes
            Assert.That(controller.SnoozeReminder(oneOff.id, 5), Is.True);
            clock.AdvanceSeconds(305f);
            controller.Tick(0.1f);
            Assert.That(triggered.Count, Is.EqualTo(2));

            // Defer recurring reminder during Fullscreen DND, then fire upon exit and advance next dueAtMs
            long dueWhenTriggered = clock.UtcNowMs + 30L * 60_000L;
            clock.UtcNowMs = dueWhenTriggered + 1000L;
            bus.Publish(new FullscreenDndChangedEvent(true));
            controller.Tick(0.1f);
            Assert.That(triggered.Count, Is.EqualTo(2), "Reminders must defer during Fullscreen DND.");

            bus.Publish(new FullscreenDndChangedEvent(false));
            controller.Tick(0.1f);
            Assert.That(triggered.Count, Is.EqualTo(3));
            Assert.That(triggered[2].ReminderId, Is.EqualTo(hydration.id));
            Assert.That(triggered[2].IsRecurring, Is.True);

            CompanionReminderDto updatedHydration = FindReminder(controller.Reminders, hydration.id);
            Assert.That(updatedHydration.enabled, Is.True);
            Assert.That(updatedHydration.dueAtMs, Is.EqualTo(clock.UtcNowMs + 30L * 60_000L));

            controller.Shutdown();
        }

        // ---------------------------------------------------------------------
        // 4. WindowsStartupManager Tests
        // ---------------------------------------------------------------------
        [Test]
        public void WindowsStartupManager_DefaultsOff_QuotesPath_RemovesOnDisable_AndRejectsBlank()
        {
            var mockRegistry = new MockStartupRegistryAdapter();
            var startup = new WindowsStartupManager(mockRegistry);

            Assert.That(startup.IsStartupEnabled(), Is.False);

            Assert.That(startup.SetStartupEnabled(true, "   "), Is.False);
            Assert.That(startup.SetStartupEnabled(true, null), Is.False);
            Assert.That(startup.SetStartupEnabled(true, "C:\\Bad\"Path\\Miyuki.exe"), Is.False);
            Assert.That(mockRegistry.SetCount, Is.EqualTo(0));

            Assert.That(startup.SetStartupEnabled(true, @"C:\Apps\Miyuki\MiyukiCompanion.exe"), Is.True);
            Assert.That(startup.IsStartupEnabled(), Is.True);
            Assert.That(mockRegistry.TryGetRunValue(WindowsStartupManager.RegistryRunValueName, out string regVal), Is.True);
            Assert.That(regVal, Is.EqualTo("\"C:\\Apps\\Miyuki\\MiyukiCompanion.exe\""));

            Assert.That(startup.SetStartupEnabled(false, null), Is.True);
            Assert.That(startup.IsStartupEnabled(), Is.False);
            Assert.That(mockRegistry.DeleteCount, Is.EqualTo(1));
        }

        // ---------------------------------------------------------------------
        // 5. WavPcmParser & Voice Tests
        // ---------------------------------------------------------------------
        [Test]
        public void WavPcmParser_ParsesValid16BitPcmWithExtraChunks_AndRejectsInvalidInputs()
        {
            short[] pcm = { 0, 16384, -16384, 32767, -32768 };
            byte[] validWav = BuildPcm16Wav(pcm, channels: 1, sampleRate: 24000, includeListSubchunk: true);

            bool ok = WavPcmParser.TryParseWavPcm16(validWav, out float[] samples, out int channels, out int sampleRate, out string err);
            Assert.That(ok, Is.True, err);
            Assert.That(channels, Is.EqualTo(1));
            Assert.That(sampleRate, Is.EqualTo(24000));
            Assert.That(samples.Length, Is.EqualTo(pcm.Length));
            Assert.That(samples[0], Is.EqualTo(0f).Within(1e-5f));
            Assert.That(samples[1], Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(samples[2], Is.EqualTo(-0.5f).Within(1e-4f));
            Assert.That(samples[4], Is.EqualTo(-1.0f).Within(1e-5f));

            // Bad RIFF header
            byte[] badHeader = (byte[])validWav.Clone();
            badHeader[0] = (byte)'X';
            Assert.That(WavPcmParser.TryParseWavPcm16(badHeader, out _, out _, out _, out _), Is.False);

            // Non-PCM format (IEEE float = 3)
            byte[] nonPcm = BuildPcm16Wav(pcm, channels: 1, sampleRate: 24000, audioFormat: 3);
            Assert.That(WavPcmParser.TryParseWavPcm16(nonPcm, out _, out _, out _, out _), Is.False);

            // Non-16-bit depth (24-bit)
            byte[] badBits = BuildPcm16Wav(pcm, channels: 1, sampleRate: 24000, bitsPerSample: 24);
            Assert.That(WavPcmParser.TryParseWavPcm16(badBits, out _, out _, out _, out _), Is.False);

            // Truncated buffer
            byte[] truncated = new byte[validWav.Length - 6];
            Buffer.BlockCopy(validWav, 0, truncated, 0, truncated.Length);
            Assert.That(WavPcmParser.TryParseWavPcm16(truncated, out _, out _, out _, out _), Is.False);

            // Oversized > 25MB guard
            byte[] tooBig = new byte[WavPcmParser.MaxWavBytes + 1];
            Assert.That(WavPcmParser.TryParseWavPcm16(tooBig, out _, out _, out _, out _), Is.False);
        }

        [Test]
        public void DesktopVoiceManager_AndWindowsSapiHelpers_HonorDndAndEscapeXml()
        {
            string xml = WindowsSapiVoice.BuildSapiXml("A & B < \"hi\" 'test' >", 2, 85, requireZira: true);
            Assert.That(xml, Does.Contain("Microsoft Zira Desktop"));
            Assert.That(xml, Does.Contain("A &amp; B &lt; &quot;hi&quot; &apos;test&apos; &gt;"));
            Assert.That(WindowsSapiVoice.ConvertRateToSapiSpeed(1.0f), Is.EqualTo(0));
            Assert.That(WindowsSapiVoice.ConvertVolumeToSapiPercent(0.5f), Is.EqualTo(50));

            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus);
            var mockVoice = new MockVoiceProvider();

            var voiceManager = new DesktopVoiceManager(mockVoice);
            voiceManager.Initialize(context);

            // Ambient speech starts
            bus.Publish(new CompanionSpeechRequestedEvent("Gentle check-in", speakVoice: true, isAmbient: true));
            Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(1));
            Assert.That(voiceManager.IsSpeaking, Is.True);

            // DND stops ongoing ambient speech & skips subsequent ambient speech
            bus.Publish(new FullscreenDndChangedEvent(true));
            Assert.That(voiceManager.IsSpeaking, Is.False);
            Assert.That(mockVoice.StopCallCount, Is.GreaterThanOrEqualTo(1));

            bus.Publish(new CompanionSpeechRequestedEvent("Skipped ambient", speakVoice: true, isAmbient: true));
            Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(1));

            // Clearing DND allows speech; TestVoice works even if ttsEnabled toggled off
            bus.Publish(new FullscreenDndChangedEvent(false));
            voiceManager.UpdateSettings(new CompanionSettingsDto { ttsEnabled = false }, new DesktopSettingsDto());
            voiceManager.Speak("Muted when disabled", isAmbient: false);
            Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(1));

            voiceManager.TestVoice(1.2f, 0.7f);
            Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(2));
            Assert.That(mockVoice.LastRate, Is.EqualTo(1.2f).Within(0.001f));
            Assert.That(mockVoice.LastVolume, Is.EqualTo(0.7f).Within(0.001f));

            int stopCountBeforeShutdown = mockVoice.StopCallCount;
            voiceManager.Shutdown();
            Assert.That(mockVoice.IsSpeaking, Is.False);
            Assert.That(mockVoice.StopCallCount, Is.GreaterThan(stopCountBeforeShutdown));
            Assert.That(mockVoice.Disposed, Is.False, "Injected IVoiceProvider ownership belongs to caller.");

            // Default provider lifecycle in Editor must remain non-blocking and safe
            var defaultVoiceManager = new DesktopVoiceManager();
            defaultVoiceManager.Initialize(context);
            defaultVoiceManager.Speak("Editor stub test");
            Assert.That(defaultVoiceManager.IsSpeaking, Is.False);
            defaultVoiceManager.Shutdown();

            // Non-loopback neural TTS URL must be rejected cleanly and fall back to SAPI
            var fallbackVoice = new MockVoiceProvider();
            var neuralFallbackMgr = new DesktopVoiceManager(
                fallbackVoice,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true },
                desktopSettings: new DesktopSettingsDto
                {
                    neuralTtsEnabled = true,
                    neuralTtsUrl = "https://example.com/v1/audio/speech"
                });
            neuralFallbackMgr.Initialize(context);
            LogAssert.Expect(LogType.Warning, new Regex("Rejected non-loopback neural TTS URL"));
            neuralFallbackMgr.Speak("External URL rejected");
            Assert.That(fallbackVoice.SpeakCallCount, Is.EqualTo(1));
            neuralFallbackMgr.Shutdown();
        }

        [Test]
        public void ReminderAndTodoController_ToggleReminder_ReschedulesExpiredOneOffAndRecurringIntoFuture()
        {
            var clock = new FakeClock { UtcNowMs = 1763550000000L };
            var bus = new CompanionEventBus();
            var storage = new DesktopStateRepository(_tempDir, new DpapiCryptoProvider(), clock, bus);
            var context = new CompanionContext(clock, bus);

            var triggered = new List<ReminderTriggeredEvent>();
            bus.Subscribe<ReminderTriggeredEvent>(e => triggered.Add(e));

            var controller = new ReminderAndTodoController(storage);
            controller.Initialize(context);

            // 1. One-off reminder fires and becomes disabled with dueAtMs in the past
            CompanionReminderDto oneOff = controller.AddOneOffReminder("Call mom", delayMinutes: 1);
            clock.AdvanceSeconds(90f); // 30s past original dueAtMs
            controller.Tick(0.1f);
            Assert.That(triggered.Count, Is.EqualTo(1));
            Assert.That(FindReminder(controller.Reminders, oneOff.id).enabled, Is.False);

            clock.AdvanceSeconds(20f);
            long beforeReenable = clock.UtcNowMs;
            Assert.That(controller.ToggleReminder(oneOff.id, true), Is.True);

            CompanionReminderDto reenabledOneOff = FindReminder(controller.Reminders, oneOff.id);
            Assert.That(reenabledOneOff.enabled, Is.True);
            Assert.That(reenabledOneOff.dueAtMs, Is.EqualTo(beforeReenable + 60_000L));

            // Must NOT fire immediately on next Tick
            controller.Tick(0.1f);
            Assert.That(triggered.Count, Is.EqualTo(1));

            // Fires once newly rescheduled minute elapses
            clock.AdvanceSeconds(61f);
            controller.Tick(0.1f);
            Assert.That(triggered.Count, Is.EqualTo(2));

            // 2. Recurring reminder disabled while expired reschedules by repeatIntervalMinutes into the future
            CompanionReminderDto recurring = controller.SetRecurringWellnessReminder("posture", "Stretch", repeatIntervalMinutes: 15, enabled: true);
            Assert.That(controller.ToggleReminder(recurring.id, false), Is.True);
            clock.AdvanceSeconds(20f * 60f); // now past original recurring dueAtMs
            long reenableRecurringAt = clock.UtcNowMs;
            Assert.That(controller.ToggleReminder(recurring.id, true), Is.True);

            CompanionReminderDto reenabledRec = FindReminder(controller.Reminders, recurring.id);
            Assert.That(reenabledRec.dueAtMs, Is.EqualTo(reenableRecurringAt + 15L * 60_000L));
            controller.Tick(0.1f);
            Assert.That(triggered.Count, Is.EqualTo(2));

            controller.Shutdown();
        }

        private static CompanionReminderDto FindReminder(IReadOnlyList<CompanionReminderDto> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].id == id) return list[i];
            }
            return null;
        }

        private static byte[] BuildPcm16Wav(
            short[] samples,
            ushort channels,
            int sampleRate,
            ushort audioFormat = 1,
            ushort bitsPerSample = 16,
            bool includeListSubchunk = false)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms, Encoding.ASCII);

            int dataSize = samples.Length * (bitsPerSample / 8);
            byte[] listPayload = includeListSubchunk ? Encoding.ASCII.GetBytes("INFO!") : Array.Empty<byte>(); // odd length 5 -> tests pad byte

            int fmtChunkTotal = 8 + 16;
            int listChunkTotal = includeListSubchunk ? 8 + listPayload.Length + (listPayload.Length & 1) : 0;
            int dataChunkTotal = 8 + dataSize;
            int riffSize = 4 + fmtChunkTotal + listChunkTotal + dataChunkTotal;

            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(riffSize);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));

            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write(audioFormat);
            bw.Write(channels);
            bw.Write(sampleRate);
            bw.Write(sampleRate * channels * (bitsPerSample / 8));
            bw.Write((ushort)(channels * (bitsPerSample / 8)));
            bw.Write(bitsPerSample);

            if (includeListSubchunk)
            {
                bw.Write(Encoding.ASCII.GetBytes("LIST"));
                bw.Write(listPayload.Length);
                bw.Write(listPayload);
                if ((listPayload.Length & 1) != 0) bw.Write((byte)0);
            }

            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataSize);
            for (int i = 0; i < samples.Length; i++)
            {
                bw.Write(samples[i]);
            }

            bw.Flush();
            return ms.ToArray();
        }

        [Test]
        public void QuaternionSpringDamper_HandlesAntipodalSignNanAndConvergesSmoothly()
        {
            var damper = new QuaternionSpringDamper();
            Quaternion qStart = Quaternion.Euler(10f, 20f, 5f);
            Quaternion qAntipodal = new Quaternion(-qStart.x, -qStart.y, -qStart.z, -qStart.w);

            Quaternion init = damper.Step("head", qStart, 0.08f, 0.016f);
            Assert.That(Quaternion.Angle(init, qStart), Is.LessThan(0.01f));

            // Antipodal equivalent target must not snap or diverge
            Quaternion next = damper.Step("head", qAntipodal, 0.08f, 0.016f);
            Assert.That(Quaternion.Angle(next, qStart), Is.LessThan(0.5f));

            // New rotation target should converge cleanly over steps
            Quaternion goal = Quaternion.Euler(35f, -15f, 8f);
            Quaternion cur = next;
            for (int i = 0; i < 60; i++)
            {
                cur = damper.Step("head", goal, 0.08f, 0.016f);
            }
            Assert.That(Quaternion.Angle(cur, goal), Is.LessThan(1.0f));

            // NaN resilience
            Quaternion invalid = new Quaternion(float.NaN, 0f, 0f, 1f);
            Quaternion safe = damper.Step("neck", invalid, 0.08f, float.NaN);
            Assert.That(float.IsNaN(safe.x) || float.IsNaN(safe.w), Is.False);
        }

        [Test]
        public void VisemeCoarticulationDamper_OpensFasterThanItCloses()
        {
            var damper = new VisemeCoarticulationDamper(new[] { "aa", "ih", "ou", "ee", "oh" });
            var weights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            damper.SetTarget("aa", 1.0f);
            damper.Step(0.040f, weights);
            float openAfter40ms = weights["aa"];
            Assert.That(openAfter40ms, Is.InRange(0.55f, 0.72f), "40ms attack tau should reach ~63% (1-e^-1).");

            damper.SetImmediate("aa", 1.0f);
            damper.SetTarget(null, 0.0f);
            damper.Step(0.040f, weights);
            float remainingAfter40msClose = weights["aa"];
            float dropOnClose = 1.0f - remainingAfter40msClose;
            Assert.That(openAfter40ms, Is.GreaterThan(dropOnClose), "40ms attack must be faster than 85ms release.");
        }

        [Test]
        public void IdleAutonomyController_TriggersRandomizedDoubleBlinksWithoutErrors()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus, null);
            var controller = new IdleAutonomyController(randomSeed: 42);
            controller.Initialize(context);

            int blinkStarts = 0;
            int doubleBlinkGaps = 0;
            bool wasBlinking = false;
            float timeSinceLastBlinkEnd = 99f;

            for (int i = 0; i < 1500; i++) // 30 seconds at 20ms steps
            {
                clock.AdvanceSeconds(0.02f);
                controller.Tick(0.02f);

                if (controller.IsBlinking && !wasBlinking)
                {
                    blinkStarts++;
                    if (timeSinceLastBlinkEnd < 0.25f)
                    {
                        doubleBlinkGaps++;
                    }
                }

                if (!controller.IsBlinking && wasBlinking)
                {
                    timeSinceLastBlinkEnd = 0f;
                }
                else if (!controller.IsBlinking)
                {
                    timeSinceLastBlinkEnd += 0.02f;
                }

                wasBlinking = controller.IsBlinking;
            }

            controller.Shutdown();
            Assert.That(blinkStarts, Is.GreaterThanOrEqualTo(4));
            Assert.That(doubleBlinkGaps, Is.GreaterThanOrEqualTo(1), "Expected at least one double-blink over 30s simulation.");
        }

        [Test]
        public void DesktopVoiceManager_EnqueueSpeechChunk_PlaysChunksSequentiallyAndClearsOnStop()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var context = new CompanionContext(clock, bus, null);
            var mockVoice = new MockVoiceProvider();
            var vm = new DesktopVoiceManager(
                mockVoice,
                companionSettings: new CompanionSettingsDto { ttsEnabled = true },
                desktopSettings: new DesktopSettingsDto { neuralTtsEnabled = false });
            vm.Initialize(context);

            vm.EnqueueSpeechChunk("First sentence.", "happy", flushExisting: true);
            vm.EnqueueSpeechChunk("Second sentence.", "relaxed");
            vm.EnqueueSpeechChunk("Third sentence.", "neutral");

            Assert.That(vm.IsSpeaking, Is.True);
            Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(1));
            Assert.That(mockVoice.LastSpokenText, Is.EqualTo("First sentence."));

            // Finish chunk 1 -> advances automatically to chunk 2
            mockVoice.IsSpeaking = false;
            vm.Tick(0.05f);
            Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(2));
            Assert.That(mockVoice.LastSpokenText, Is.EqualTo("Second sentence."));

            // Stop() must clear chunk 3 so subsequent ticks do not play it
            vm.Stop();
            mockVoice.IsSpeaking = false;
            vm.Tick(0.05f);
            Assert.That(vm.IsSpeaking, Is.False);
            Assert.That(mockVoice.SpeakCallCount, Is.EqualTo(2));

            vm.Shutdown();
        }
    }
}
