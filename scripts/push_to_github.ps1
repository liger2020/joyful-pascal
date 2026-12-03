<#
.SYNOPSIS
    Push Joyful Pascal to GitHub (SSH Deploy Key by default, or HTTPS via GCM if specified).
#>
[CmdletBinding()]
param(
    [string]$RepoUrl = "git@github.com:liger2020/joyful-pascal.git"
)

$ErrorActionPreference = "Continue"
$RepoRoot = Split-Path -Parent $PSScriptRoot

Set-Location $RepoRoot

if ($RepoUrl -like "https://*") {
    $gcm = "C:\Program Files\Git\ucrt64\bin\git-credential-manager.exe"
    if (Test-Path $gcm) {
        $accounts = @(& $gcm github list 2>$null | ForEach-Object { "$_".Trim() } | Where-Object { $_ -ne "" })
        if ($accounts.Count -eq 0) {
            Write-Host "No GitHub credential found. Opening browser sign-in via Git Credential Manager..."
            & $gcm github login --browser --no-ui
            if ($LASTEXITCODE -ne 0) {
                throw "GitHub sign-in did not complete cleanly (exit code $LASTEXITCODE)."
            }
        }
    }
}

$remotes = @(git remote)
if ($remotes -contains "origin") {
    Write-Host "Updating existing 'origin' remote -> $RepoUrl"
    git remote set-url origin $RepoUrl
} else {
    Write-Host "Adding 'origin' remote -> $RepoUrl"
    git remote add origin $RepoUrl
}

Write-Host "Pushing branch 'master' to GitHub..."
git -c http.sslBackend=schannel push -u origin master
if ($LASTEXITCODE -ne 0) {
    throw "git push failed. Verify Deploy Key / repository access for '$RepoUrl'."
}

Write-Host "`nPush complete: $RepoUrl"
