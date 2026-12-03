[CmdletBinding()]
param(
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA "JoyfulPascal\MiyukiDesktop\voice_engines"),
    [string]$PythonExe = "C:\Users\super\AppData\Local\Programs\Python\Python311\python.exe",
    [switch]$Force,
    [switch]$SkipSmokeTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

Add-Type -AssemblyName System.Net.Http

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$KokoroSourceScript = Join-Path $ScriptDir "miyuki_kokoro_server.py"
if (-not (Test-Path $KokoroSourceScript)) {
    throw "Missing source script: $KokoroSourceScript"
}

$KokoroDir = Join-Path $InstallRoot "kokoro"
$KokoroVenvDir = Join-Path $KokoroDir "venv"
$KokoroVenvPython = Join-Path $KokoroVenvDir "Scripts\python.exe"
$KokoroDeployedScript = Join-Path $KokoroDir "miyuki_kokoro_server.py"
$VoiceVoxDir = Join-Path $InstallRoot "voicevox"
$ManifestPath = Join-Path $InstallRoot "engine_manifest.json"

New-Item -ItemType Directory -Force -Path $InstallRoot | Out-Null
New-Item -ItemType Directory -Force -Path $KokoroDir | Out-Null
New-Item -ItemType Directory -Force -Path $VoiceVoxDir | Out-Null

function Resolve-Python311 {
    param([string]$PreferredPath)
    if (-not [string]::IsNullOrWhiteSpace($PreferredPath) -and (Test-Path $PreferredPath)) {
        return $PreferredPath
    }

    $pyCmd = Get-Command python -ErrorAction SilentlyContinue
    if ($pyCmd) {
        return $pyCmd.Source
    }

    throw "Python 3.11 executable not found at '$PreferredPath' and 'python' is not on PATH."
}

function Export-WindowsRootCaBundle {
    param([string]$OutputPemPath)
    $sb = New-Object System.Text.StringBuilder
    foreach ($loc in @([System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser, [System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine)) {
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store([System.Security.Cryptography.X509Certificates.StoreName]::Root, $loc)
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
        try {
            foreach ($cert in $store.Certificates) {
                $b64 = [Convert]::ToBase64String($cert.RawData, [Base64FormattingOptions]::InsertLineBreaks)
                [void]$sb.AppendLine("-----BEGIN CERTIFICATE-----")
                [void]$sb.AppendLine($b64)
                [void]$sb.AppendLine("-----END CERTIFICATE-----")
            }
        }
        finally {
            $store.Close()
        }
    }
    [System.IO.File]::WriteAllText($OutputPemPath, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
}

function Invoke-GitHubJson {
    param([string]$Url)
    $headers = @{
        "User-Agent" = "JoyfulPascal-MiyukiDesktop-Setup"
        "Accept"     = "application/vnd.github+json"
    }
    return Invoke-RestMethod -Uri $Url -Headers $headers -Method Get
}

function Download-FileAtomic {
    param(
        [string]$Url,
        [string]$DestPath,
        [long]$ExpectedMinBytes = 1024,
        [switch]$ForceDownload
    )

    if (-not $ForceDownload -and (Test-Path $DestPath)) {
        $existingLen = (Get-Item $DestPath).Length
        if ($existingLen -ge $ExpectedMinBytes) {
            Write-Host "[Setup] Already present ($existingLen bytes): $DestPath"
            return
        }
    }

    $tmpPath = "$DestPath.tmp"
    if (Test-Path $tmpPath) {
        Remove-Item $tmpPath -Force
    }

    Write-Host "[Setup] Downloading $Url -> $DestPath"
    $curlExe = Get-Command curl.exe -ErrorAction SilentlyContinue
    if ($curlExe) {
        & $curlExe.Source -fL --retry 3 --retry-delay 2 -sS -o $tmpPath $Url
        if ($LASTEXITCODE -ne 0) {
            if (Test-Path $tmpPath) { Remove-Item $tmpPath -Force }
            throw "curl.exe failed with exit code $LASTEXITCODE downloading $Url"
        }
    }
    else {
        Invoke-WebRequest -Uri $Url -OutFile $tmpPath -UseBasicParsing
    }

    if (-not (Test-Path $tmpPath)) {
        throw "Download did not produce temporary file: $tmpPath"
    }

    $downloadedLen = (Get-Item $tmpPath).Length
    if ($downloadedLen -lt $ExpectedMinBytes) {
        Remove-Item $tmpPath -Force
        throw "Downloaded file too small ($downloadedLen bytes < $ExpectedMinBytes): $Url"
    }

    if (Test-Path $DestPath) {
        Remove-Item $DestPath -Force
    }
    Move-Item -Path $tmpPath -Destination $DestPath -Force
    Write-Host "[Setup] Downloaded ($downloadedLen bytes): $DestPath"
}

function Get-ReleaseAssetsAllPages {
    param($ReleaseObj)
    $assets = @()
    if ($ReleaseObj.assets) {
        $assets += $ReleaseObj.assets
    }

    if ($assets.Count -ge 30 -and $ReleaseObj.id) {
        $all = @()
        $page = 1
        while ($true) {
            $pageAssets = Invoke-GitHubJson -Url "https://api.github.com/repos/VOICEVOX/voicevox_engine/releases/$($ReleaseObj.id)/assets?per_page=100&page=$page"
            if (-not $pageAssets -or $pageAssets.Count -eq 0) {
                break
            }
            $all += $pageAssets
            if ($pageAssets.Count -lt 100) {
                break
            }
            $page++
        }
        if ($all.Count -gt 0) {
            return $all
        }
    }

    return $assets
}

function Merge-SplitArchive {
    param(
        [string[]]$PartPaths,
        [string]$OutputArchivePath
    )

    if (Test-Path $OutputArchivePath) {
        Remove-Item $OutputArchivePath -Force
    }

    if ($PartPaths.Count -eq 1) {
        Move-Item -Path $PartPaths[0] -Destination $OutputArchivePath -Force
        return
    }

    $buffer = New-Object byte[] (4 * 1024 * 1024)
    $outStream = [System.IO.File]::Open($OutputArchivePath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
    try {
        foreach ($part in $PartPaths) {
            Write-Host "[Setup] Concatenating archive part: $part"
            $inStream = [System.IO.File]::OpenRead($part)
            try {
                while ($true) {
                    $read = $inStream.Read($buffer, 0, $buffer.Length)
                    if ($read -le 0) { break }
                    $outStream.Write($buffer, 0, $read)
                }
            }
            finally {
                $inStream.Dispose()
            }
        }
    }
    finally {
        $outStream.Dispose()
    }
}

function Test-WavPcm16Bytes {
    param([byte[]]$Bytes, [string]$Label)
    if ($null -eq $Bytes -or $Bytes.Length -le 10240) {
        throw "[$Label] Synthesized WAV too small ($($Bytes.Length) bytes; expected > 10240)."
    }

    $riff = [System.Text.Encoding]::ASCII.GetString($Bytes, 0, 4)
    $wave = [System.Text.Encoding]::ASCII.GetString($Bytes, 8, 4)
    if ($riff -ne "RIFF" -or $wave -ne "WAVE") {
        throw "[$Label] Invalid WAV signature: RIFF='$riff', WAVE='$wave'."
    }

    $audioFmt = [BitConverter]::ToUInt16($Bytes, 20)
    $channels = [BitConverter]::ToUInt16($Bytes, 22)
    $sampleRate = [BitConverter]::ToInt32($Bytes, 24)
    $bitsPerSample = [BitConverter]::ToUInt16($Bytes, 34)

    if ($audioFmt -ne 1 -or $bitsPerSample -ne 16) {
        throw "[$Label] Expected 16-bit PCM WAV (fmt=1, bits=16); got fmt=$audioFmt, bits=$bitsPerSample."
    }

    Write-Host "[$Label] Verified 16-bit PCM WAV: bytes=$($Bytes.Length), channels=$channels, sampleRate=$sampleRate Hz"
}

function Stop-EngineProcessTree {
    param([System.Diagnostics.Process]$Process)
    if ($null -eq $Process) { return }
    try {
        if (-not $Process.HasExited) {
            & taskkill.exe /PID $Process.Id /T /F *> $null
            Start-Sleep -Milliseconds 300
            if (-not $Process.HasExited) {
                $Process.Kill()
            }
            $Process.WaitForExit(3000) | Out-Null
        }
    }
    catch {
        # Best-effort kill cleanup
    }
    finally {
        $Process.Dispose()
    }
}

# =====================================================================
# 1. Setup Kokoro Python 3.11 Venv + Models + Server Script
# =====================================================================
$resolvedBasePython = Resolve-Python311 -PreferredPath $PythonExe
if ($Force -or -not (Test-Path $KokoroVenvPython)) {
    Write-Host "[Setup] Creating Kokoro venv with $resolvedBasePython"
    & $resolvedBasePython -m venv $KokoroVenvDir
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $KokoroVenvPython)) {
        throw "Failed to create Python 3.11 venv at $KokoroVenvDir"
    }
}

$needPipInstall = $Force
if (-not $needPipInstall) {
    & $KokoroVenvPython -c "import kokoro_onnx, soundfile, numpy, onnxruntime" 2>$null
    if ($LASTEXITCODE -ne 0) {
        $needPipInstall = $true
    }
}

if ($needPipInstall) {
    $caBundle = Join-Path $env:TEMP ("miyuki_win_ca_" + [Guid]::NewGuid().ToString("N") + ".pem")
    try {
        Export-WindowsRootCaBundle -OutputPemPath $caBundle
        Write-Host "[Setup] Installing kokoro-onnx, soundfile, numpy, onnxruntime into Kokoro venv..."
        & $KokoroVenvPython -m pip --cert $caBundle install --upgrade pip
        & $KokoroVenvPython -m pip --cert $caBundle install kokoro-onnx soundfile numpy onnxruntime
        if ($LASTEXITCODE -ne 0) {
            throw "pip install failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        if (Test-Path $caBundle) {
            Remove-Item $caBundle -Force -ErrorAction SilentlyContinue
        }
    }
}
else {
    Write-Host "[Setup] Kokoro Python dependencies already installed."
}

Write-Host "[Setup] Checking Kokoro model files..."
$kokoroRelease = Invoke-GitHubJson -Url "https://api.github.com/repos/thewh1teagle/kokoro-onnx/releases/tags/model-files-v1.0"
$onnxAsset = $kokoroRelease.assets | Where-Object { $_.name -eq "kokoro-v1.0.onnx" } | Select-Object -First 1
$voicesAsset = $kokoroRelease.assets | Where-Object { $_.name -eq "voices-v1.0.bin" } | Select-Object -First 1
if (-not $onnxAsset -or -not $voicesAsset) {
    throw "Failed to locate kokoro-v1.0.onnx or voices-v1.0.bin in model-files-v1.0 release."
}

$kokoroOnnxPath = Join-Path $KokoroDir "kokoro-v1.0.onnx"
$kokoroVoicesPath = Join-Path $KokoroDir "voices-v1.0.bin"
Download-FileAtomic -Url $onnxAsset.browser_download_url -DestPath $kokoroOnnxPath -ExpectedMinBytes ([long]$onnxAsset.size) -ForceDownload:$Force
Download-FileAtomic -Url $voicesAsset.browser_download_url -DestPath $kokoroVoicesPath -ExpectedMinBytes ([long]$voicesAsset.size) -ForceDownload:$Force

Copy-Item -Path $KokoroSourceScript -Destination $KokoroDeployedScript -Force
Write-Host "[Setup] Deployed miyuki_kokoro_server.py -> $KokoroDeployedScript"

# =====================================================================
# 2. Setup VOICEVOX Engine (Windows CPU x64)
# =====================================================================
$existingRunExe = Get-ChildItem -Path $VoiceVoxDir -Recurse -Filter "run.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
if ($Force -or -not $existingRunExe) {
    Write-Host "[Setup] Querying latest VOICEVOX Engine release..."
    $vvRelease = Invoke-GitHubJson -Url "https://api.github.com/repos/VOICEVOX/voicevox_engine/releases/latest"
    $vvAssets = Get-ReleaseAssetsAllPages -ReleaseObj $vvRelease
    $archiveAssets = @(
        $vvAssets |
        Where-Object { $_.name -match '^voicevox_engine-windows-cpu-.*\.7z(\.\d+)?$' } |
        Sort-Object {
            if ($_.name -match '\.(\d+)$') { [int]$Matches[1] } else { 0 }
        }
    )

    if ($archiveAssets.Count -eq 0) {
        throw "Could not find Windows CPU .7z release assets in VOICEVOX release $($vvRelease.tag_name)."
    }

    $downloadedParts = New-Object System.Collections.Generic.List[string]
    $combinedArchive = Join-Path $VoiceVoxDir "voicevox_engine_archive.7z"
    try {
        foreach ($asset in $archiveAssets) {
            $partPath = Join-Path $VoiceVoxDir $asset.name
            Download-FileAtomic -Url $asset.browser_download_url -DestPath $partPath -ExpectedMinBytes ([long]$asset.size) -ForceDownload:$Force
            $downloadedParts.Add($partPath)
        }

        if ($downloadedParts.Count -eq 1 -and $downloadedParts[0].EndsWith(".7z", [StringComparison]::OrdinalIgnoreCase)) {
            $combinedArchive = $downloadedParts[0]
        }
        else {
            Merge-SplitArchive -PartPaths $downloadedParts.ToArray() -OutputArchivePath $combinedArchive
        }

        Write-Host "[Setup] Extracting VOICEVOX archive via tar -xf -> $VoiceVoxDir"
        & tar.exe -xf $combinedArchive -C $VoiceVoxDir
        if ($LASTEXITCODE -ne 0) {
            throw "tar.exe extraction failed with exit code $LASTEXITCODE"
        }

        $existingRunExe = Get-ChildItem -Path $VoiceVoxDir -Recurse -Filter "run.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $existingRunExe) {
            throw "VOICEVOX extraction succeeded but run.exe was not found under $VoiceVoxDir"
        }
    }
    finally {
        foreach ($p in $downloadedParts) {
            if (Test-Path $p) { Remove-Item $p -Force -ErrorAction SilentlyContinue }
        }
        if (Test-Path $combinedArchive) {
            Remove-Item $combinedArchive -Force -ErrorAction SilentlyContinue
        }
    }
}
else {
    Write-Host "[Setup] VOICEVOX Engine already present: $($existingRunExe.FullName)"
}

$voiceVoxExePath = $existingRunExe.FullName
$voiceVoxBinDir = Split-Path -Parent $voiceVoxExePath

# =====================================================================
# 3. Write Engine Manifest
# =====================================================================
$manifestObj = [ordered]@{
    kokoroPythonExe    = $KokoroVenvPython
    kokoroServerScript = $KokoroDeployedScript
    kokoroModelsDir    = $KokoroDir
    voiceVoxExe        = $voiceVoxExePath
    voiceVoxDir        = $voiceVoxBinDir
    installedAtUtc     = [DateTime]::UtcNow.ToString("o")
}
$manifestJson = $manifestObj | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($ManifestPath, $manifestJson, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "[Setup] Wrote manifest: $ManifestPath"

# =====================================================================
# 4. Live Synthesis Smoke Verification + Guaranteed Clean Shutdown
# =====================================================================
if (-not $SkipSmokeTest) {
    $httpClient = New-Object System.Net.Http.HttpClient
    $httpClient.Timeout = [TimeSpan]::FromSeconds(30)
    try {
        # --- 4a. Kokoro Smoke Test ---
        Write-Host "[Smoke] Starting Kokoro server on 127.0.0.1:5002..."
        $kokoroPsi = New-Object System.Diagnostics.ProcessStartInfo
        $kokoroPsi.FileName = $KokoroVenvPython
        $kokoroPsi.Arguments = "`"$KokoroDeployedScript`" --host 127.0.0.1 --port 5002 --models-dir `"$KokoroDir`""
        $kokoroPsi.WorkingDirectory = $KokoroDir
        $kokoroPsi.UseShellExecute = $false
        $kokoroPsi.CreateNoWindow = $true
        $kokoroProc = [System.Diagnostics.Process]::Start($kokoroPsi)
        try {
            $deadline = [DateTime]::UtcNow.AddSeconds(45)
            $healthy = $false
            while ([DateTime]::UtcNow -lt $deadline) {
                if ($kokoroProc.HasExited) {
                    throw "Kokoro process exited prematurely with code $($kokoroProc.ExitCode)."
                }
                try {
                    $resp = $httpClient.GetAsync("http://127.0.0.1:5002/health").GetAwaiter().GetResult()
                    if ($resp.IsSuccessStatusCode) {
                        $healthJson = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                        if ($healthJson -match '"status"\s*:\s*"ok"' -and $healthJson -match 'miyuki_graceful') {
                            $healthy = $true
                            Write-Host "[Smoke] Kokoro /health OK: $healthJson"
                            break
                        }
                    }
                }
                catch { }
                Start-Sleep -Milliseconds 400
            }
            if (-not $healthy) {
                throw "Timed out waiting for Kokoro /health on 127.0.0.1:5002."
            }

            $kokoroBody = (@{
                input           = "Good morning! I am Shiba Miyuki."
                voice           = "miyuki_graceful"
                speed           = 1.0
                emotion         = "happy"
                response_format = "wav"
            } | ConvertTo-Json -Compress)
            $content = New-Object System.Net.Http.StringContent($kokoroBody, [System.Text.Encoding]::UTF8, "application/json")
            $speechResp = $httpClient.PostAsync("http://127.0.0.1:5002/v1/audio/speech", $content).GetAwaiter().GetResult()
            if (-not $speechResp.IsSuccessStatusCode) {
                throw "Kokoro /v1/audio/speech failed with HTTP $([int]$speechResp.StatusCode)."
            }
            $kokoroWav = $speechResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
            Test-WavPcm16Bytes -Bytes $kokoroWav -Label "Kokoro"
        }
        finally {
            Stop-EngineProcessTree -Process $kokoroProc
            Write-Host "[Smoke] Kokoro process stopped."
        }

        # --- 4b. VOICEVOX Smoke Test ---
        Write-Host "[Smoke] Starting VOICEVOX run.exe on 127.0.0.1:50021..."
        $vvPsi = New-Object System.Diagnostics.ProcessStartInfo
        $vvPsi.FileName = $voiceVoxExePath
        $vvPsi.Arguments = "--host 127.0.0.1 --port 50021"
        $vvPsi.WorkingDirectory = $voiceVoxBinDir
        $vvPsi.UseShellExecute = $false
        $vvPsi.CreateNoWindow = $true
        $vvProc = [System.Diagnostics.Process]::Start($vvPsi)
        try {
            $deadline = [DateTime]::UtcNow.AddSeconds(90)
            $vvReady = $false
            $speakersJson = $null
            while ([DateTime]::UtcNow -lt $deadline) {
                if ($vvProc.HasExited) {
                    throw "VOICEVOX process exited prematurely with code $($vvProc.ExitCode)."
                }
                try {
                    $verResp = $httpClient.GetAsync("http://127.0.0.1:50021/version").GetAwaiter().GetResult()
                    if ($verResp.IsSuccessStatusCode) {
                        $spkResp = $httpClient.GetAsync("http://127.0.0.1:50021/speakers").GetAwaiter().GetResult()
                        if ($spkResp.IsSuccessStatusCode) {
                            $spkBytes = $spkResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
                            $speakersJson = [System.Text.Encoding]::UTF8.GetString($spkBytes)
                            $vvReady = $true
                            Write-Host "[Smoke] VOICEVOX /version & /speakers OK."
                            break
                        }
                    }
                }
                catch { }
                Start-Sleep -Milliseconds 600
            }
            if (-not $vvReady) {
                throw "Timed out waiting for VOICEVOX on 127.0.0.1:50021."
            }

            $speakers = $speakersJson | ConvertFrom-Json
            $speakerNames = @($speakers | ForEach-Object { $_.name })
            foreach ($expectedName in @("WhiteCUL", "九州そら", "四国めたん")) {
                if ($speakerNames -contains $expectedName) {
                    Write-Host "[Smoke] Found VOICEVOX speaker: $expectedName"
                }
                else {
                    Write-Warning "[Smoke] Expected speaker '$expectedName' not found in /speakers."
                }
            }

            $whiteCul = $speakers | Where-Object { $_.name -eq "WhiteCUL" } | Select-Object -First 1
            if (-not $whiteCul) {
                $whiteCul = $speakers | Select-Object -First 1
            }
            $speakerId = [int]$whiteCul.styles[0].id
            Write-Host "[Smoke] Selected speaker '$($whiteCul.name)' styleId=$speakerId ($($whiteCul.styles[0].name))"

            $jpText = [System.Uri]::EscapeDataString("おはようございます。司波深雪です。")
            $aqResp = $httpClient.PostAsync("http://127.0.0.1:50021/audio_query?text=$jpText&speaker=$speakerId", $null).GetAwaiter().GetResult()
            if (-not $aqResp.IsSuccessStatusCode) {
                throw "VOICEVOX /audio_query failed with HTTP $([int]$aqResp.StatusCode)."
            }
            $aqBytes = $aqResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
            $aqJson = [System.Text.Encoding]::UTF8.GetString($aqBytes)
            $aqObj = $aqJson | ConvertFrom-Json
            $moraCount = 0
            foreach ($phrase in $aqObj.accent_phrases) {
                if ($phrase.moras) { $moraCount += $phrase.moras.Count }
            }
            if ($moraCount -le 0) {
                throw "VOICEVOX /audio_query returned 0 moras in accent_phrases."
            }
            Write-Host "[Smoke] VOICEVOX /audio_query OK: accent_phrases=$($aqObj.accent_phrases.Count), moras=$moraCount"

            $aqContent = New-Object System.Net.Http.StringContent($aqJson, [System.Text.Encoding]::UTF8, "application/json")
            $synResp = $httpClient.PostAsync("http://127.0.0.1:50021/synthesis?speaker=$speakerId", $aqContent).GetAwaiter().GetResult()
            if (-not $synResp.IsSuccessStatusCode) {
                throw "VOICEVOX /synthesis failed with HTTP $([int]$synResp.StatusCode)."
            }
            $vvWav = $synResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
            Test-WavPcm16Bytes -Bytes $vvWav -Label "VOICEVOX"
        }
        finally {
            Stop-EngineProcessTree -Process $vvProc
            Write-Host "[Smoke] VOICEVOX process stopped."
        }
    }
    finally {
        $httpClient.Dispose()
    }
}

$lingering = Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object {
    ($_.CommandLine -and $_.CommandLine -like "*miyuki_kokoro_server*") -or
    ($_.ExecutablePath -and $_.ExecutablePath -like "*JoyfulPascal*voice_engines*")
}
if ($lingering) {
    throw "Lingering voice engine process detected after setup: $($lingering | Select-Object ProcessId, Name)"
}

Write-Host "[Setup] Complete! Zero lingering Kokoro or VOICEVOX processes remain."
