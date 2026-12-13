using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.AI;
using JoyfulPascal.Desktop.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace JoyfulPascal.Desktop.Voice
{
    /// <summary>
    /// Local loopback Whisper speech-to-text client supporting OpenAI-compatible /v1/audio/transcriptions
    /// and whisper.cpp /inference multipart endpoints with strict loopback URL enforcement and redirect refusal.
    /// </summary>
    public sealed class LocalWhisperSttClient : ISttProvider
    {
        public const int HealthTimeoutSeconds = 3;
        public const int TranscribeTimeoutSeconds = 30;

#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
        public delegate Task<(bool Ok, long StatusCode, string Body, string Error)> SttHttpOverride(
            string method,
            string url,
            byte[] bodyBytes,
            CancellationToken ct);

        private readonly SttHttpOverride _httpOverrideForTests;
#endif

        private readonly CompanionEventBus _eventBus;

        public WhisperSttStatus Status { get; private set; } = WhisperSttStatus.Stopped;
        public string LastStatusDetail { get; private set; } = "Whisper STT idle.";

        public LocalWhisperSttClient(CompanionEventBus eventBus = null)
        {
            _eventBus = eventBus;
        }

#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
        public LocalWhisperSttClient(CompanionEventBus eventBus, SttHttpOverride httpOverrideForTests)
            : this(eventBus)
        {
            _httpOverrideForTests = httpOverrideForTests;
        }
#endif

        public async Task<bool> ProbeHealthAsync(string baseUrl, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();

            if (!LoopbackUrlValidator.TryValidate(baseUrl, out Uri validatedBase, out string urlError))
            {
                UpdateStatus(WhisperSttStatus.Unavailable, $"Blocked non-loopback Whisper URL: {urlError}");
                return false;
            }

            UpdateStatus(WhisperSttStatus.Probing, "Checking local Whisper STT server...");

            string authority = validatedBase.GetLeftPart(UriPartial.Authority);
            string[] candidatePaths = { "/health", "/v1/models", "/" };

            for (int i = 0; i < candidatePaths.Length; i++)
            {
                if (!LoopbackUrlValidator.TryBuildEndpointUri(authority, candidatePaths[i], out Uri probeUri, out _))
                {
                    continue;
                }

                (bool ok, long statusCode, string _, string err) = await SendGetAsync(probeUri.AbsoluteUri, HealthTimeoutSeconds, ct);
                ct.ThrowIfCancellationRequested();

                if (ok && statusCode >= 200 && statusCode < 300)
                {
                    UpdateStatus(WhisperSttStatus.Ready, $"Whisper STT ready ({authority}).");
                    return true;
                }

                if (statusCode == 0 || statusCode >= 500)
                {
                    UpdateStatus(WhisperSttStatus.Unavailable, $"Whisper STT unreachable ({err}).");
                    return false;
                }
            }

            UpdateStatus(WhisperSttStatus.Unavailable, "Whisper STT health probe failed.");
            return false;
        }

        public async Task<string> TranscribePcmAsync(
            string baseUrl,
            float[] samples,
            int channels,
            int sampleRate,
            string languageHint = null,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();

            if (!LoopbackUrlValidator.TryValidate(baseUrl, out Uri validatedBase, out string urlError))
            {
                UpdateStatus(WhisperSttStatus.Unavailable, $"Blocked non-loopback Whisper URL: {urlError}");
                return string.Empty;
            }

            if (samples == null || samples.Length == 0)
            {
                return string.Empty;
            }

            byte[] wavBytes = WavPcmParser.EncodeWavPcm16(samples, channels, sampleRate);
            byte[] multipartBytes = BuildMultipartPayload(wavBytes, languageHint, out string boundary);

            string existingPath = validatedBase.AbsolutePath.TrimEnd('/');
            string authority = validatedBase.GetLeftPart(UriPartial.Authority);

            Uri primaryUri;
            bool primaryIsInference = existingPath.EndsWith("/inference", StringComparison.OrdinalIgnoreCase);
            bool primaryIsTranscriptions = existingPath.EndsWith("/v1/audio/transcriptions", StringComparison.OrdinalIgnoreCase);

            if (primaryIsInference || primaryIsTranscriptions)
            {
                primaryUri = validatedBase;
            }
            else if (!TryBuildTranscriptionEndpoint(baseUrl, "/v1/audio/transcriptions", out primaryUri, out string epErr))
            {
                UpdateStatus(WhisperSttStatus.Unavailable, $"Invalid Whisper endpoint: {epErr}");
                return string.Empty;
            }

            (bool ok, long statusCode, string body, string err) = await SendMultipartPostAsync(
                primaryUri.AbsoluteUri,
                multipartBytes,
                boundary,
                TranscribeTimeoutSeconds,
                ct);
            ct.ThrowIfCancellationRequested();

            if ((statusCode == 404 || statusCode == 405) &&
                !primaryIsInference &&
                !primaryIsTranscriptions &&
                LoopbackUrlValidator.TryBuildEndpointUri(authority, "/inference", out Uri fallbackUri, out _))
            {
                (ok, statusCode, body, err) = await SendMultipartPostAsync(
                    fallbackUri.AbsoluteUri,
                    multipartBytes,
                    boundary,
                    TranscribeTimeoutSeconds,
                    ct);
                ct.ThrowIfCancellationRequested();
            }

            if (!ok || statusCode < 200 || statusCode >= 300)
            {
                string reason = !string.IsNullOrEmpty(err) ? err : $"HTTP {statusCode}";
                UpdateStatus(WhisperSttStatus.Unavailable, $"Whisper STT error ({reason}).");
                return string.Empty;
            }

            string transcript = ParseTranscriptionResponse(body);
            UpdateStatus(WhisperSttStatus.Ready, $"Whisper STT ready ({authority}).");
            return transcript;
        }

        public static bool TryBuildTranscriptionEndpoint(string baseUrl, string path, out Uri endpointUri, out string error)
        {
            endpointUri = null;
            if (!LoopbackUrlValidator.TryValidate(baseUrl, out Uri validatedBase, out error))
            {
                return false;
            }

            string normalizedPath = path;
            string existingPath = validatedBase.AbsolutePath.TrimEnd('/');
            if (existingPath.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) &&
                path.StartsWith("/v1/", StringComparison.OrdinalIgnoreCase))
            {
                normalizedPath = path.Substring(3);
            }

            return LoopbackUrlValidator.TryBuildEndpointUri(baseUrl, normalizedPath, out endpointUri, out error);
        }

        /// <summary>
        /// Parses OpenAI /v1/audio/transcriptions JSON, whisper.cpp /inference JSON, or plain-text responses.
        /// </summary>
        public static string ParseTranscriptionResponse(string rawBody)
        {
            if (string.IsNullOrWhiteSpace(rawBody))
            {
                return string.Empty;
            }

            string trimmed = rawBody.Trim();
            if (MiniJson.TryDeserialize(trimmed, out object root, out _) &&
                root is Dictionary<string, object> dict)
            {
                if (dict.TryGetValue("text", out object textObj) && textObj is string directText)
                {
                    return directText.Trim();
                }

                if (dict.TryGetValue("data", out object dataObj) &&
                    dataObj is Dictionary<string, object> dataDict &&
                    dataDict.TryGetValue("text", out object nestedText) &&
                    nestedText is string nestedStr)
                {
                    return nestedStr.Trim();
                }

                return string.Empty;
            }

            if (trimmed.StartsWith("<", StringComparison.Ordinal))
            {
                return string.Empty;
            }

            return trimmed;
        }

        public static byte[] BuildMultipartPayload(byte[] wavBytes, string languageHint, out string boundary)
        {
            boundary = "----MiyukiWhisperBoundary" + Guid.NewGuid().ToString("N");
            using var ms = new MemoryStream((wavBytes?.Length ?? 0) + 512);

            void WriteUtf8(string s)
            {
                byte[] b = Encoding.UTF8.GetBytes(s);
                ms.Write(b, 0, b.Length);
            }

            WriteUtf8($"--{boundary}\r\n");
            WriteUtf8("Content-Disposition: form-data; name=\"file\"; filename=\"audio.wav\"\r\n");
            WriteUtf8("Content-Type: audio/wav\r\n\r\n");
            if (wavBytes != null && wavBytes.Length > 0)
            {
                ms.Write(wavBytes, 0, wavBytes.Length);
            }
            WriteUtf8("\r\n");

            WriteUtf8($"--{boundary}\r\n");
            WriteUtf8("Content-Disposition: form-data; name=\"model\"\r\n\r\n");
            WriteUtf8("whisper-1\r\n");

            WriteUtf8($"--{boundary}\r\n");
            WriteUtf8("Content-Disposition: form-data; name=\"response_format\"\r\n\r\n");
            WriteUtf8("json\r\n");

            if (!string.IsNullOrWhiteSpace(languageHint))
            {
                string safeLang = NormalizeLanguageHint(languageHint);
                if (safeLang.Length > 0)
                {
                    WriteUtf8($"--{boundary}\r\n");
                    WriteUtf8("Content-Disposition: form-data; name=\"language\"\r\n\r\n");
                    WriteUtf8($"{safeLang}\r\n");
                }
            }

            WriteUtf8($"--{boundary}--\r\n");
            return ms.ToArray();
        }

        private static string NormalizeLanguageHint(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string t = raw.Trim().ToLowerInvariant();
            if (t.StartsWith("ja", StringComparison.Ordinal) || t.Contains("japanese")) return "ja";
            if (t.StartsWith("en", StringComparison.Ordinal) || t.Contains("english")) return "en";
            return t.Length <= 8 ? t : string.Empty;
        }

        private void UpdateStatus(WhisperSttStatus status, string detail)
        {
            string safeDetail = detail ?? string.Empty;
            if (Status == status && string.Equals(LastStatusDetail, safeDetail, StringComparison.Ordinal))
            {
                return;
            }

            Status = status;
            LastStatusDetail = safeDetail;
            _eventBus?.Publish(new WhisperSttStatusChangedEvent(Status, LastStatusDetail));
        }

        private async Task<(bool Ok, long StatusCode, string Body, string Error)> SendGetAsync(
            string url,
            int timeoutSeconds,
            CancellationToken ct)
        {
#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
            if (_httpOverrideForTests != null)
            {
                return await _httpOverrideForTests("GET", url, null, ct);
            }
#endif
            using (UnityWebRequest request = UnityWebRequest.Get(url))
            {
                request.redirectLimit = 0;
                request.timeout = timeoutSeconds;
                await SendAndWaitAsync(request, ct);
                bool ok = request.result == UnityWebRequest.Result.Success &&
                          request.responseCode >= 200 &&
                          request.responseCode < 300;
                string err = !string.IsNullOrEmpty(request.error) ? request.error : $"HTTP {request.responseCode}";
                return (ok, request.responseCode, request.downloadHandler?.text ?? string.Empty, err);
            }
        }

        private async Task<(bool Ok, long StatusCode, string Body, string Error)> SendMultipartPostAsync(
            string url,
            byte[] bodyBytes,
            string boundary,
            int timeoutSeconds,
            CancellationToken ct)
        {
#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
            if (_httpOverrideForTests != null)
            {
                return await _httpOverrideForTests("POST", url, bodyBytes, ct);
            }
#endif
            using (var upload = new UploadHandlerRaw(bodyBytes))
            using (var download = new DownloadHandlerBuffer())
            using (var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                upload.contentType = $"multipart/form-data; boundary={boundary}";
                request.uploadHandler = upload;
                request.downloadHandler = download;
                request.disposeUploadHandlerOnDispose = false;
                request.disposeDownloadHandlerOnDispose = false;
                request.redirectLimit = 0;
                request.timeout = timeoutSeconds;

                await SendAndWaitAsync(request, ct);
                bool ok = request.result == UnityWebRequest.Result.Success &&
                          request.responseCode >= 200 &&
                          request.responseCode < 300;
                string err = !string.IsNullOrEmpty(request.error) ? request.error : $"HTTP {request.responseCode}";
                return (ok, request.responseCode, download.text ?? string.Empty, err);
            }
        }

        private static async Task SendAndWaitAsync(UnityWebRequest request, CancellationToken ct)
        {
            UnityWebRequestAsyncOperation op = request.SendWebRequest();
            if (op.isDone) return;

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Action<AsyncOperation> onCompleted = _ => tcs.TrySetResult(true);
            op.completed += onCompleted;
            if (op.isDone)
            {
                op.completed -= onCompleted;
                return;
            }

            using (ct.Register(() => tcs.TrySetCanceled(ct)))
            {
                try
                {
                    await tcs.Task;
                }
                finally
                {
                    op.completed -= onCompleted;
                    if (!op.isDone)
                    {
                        request.Abort();
                    }
                }
            }
        }
    }
}
