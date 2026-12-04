param([string]$Compiler, [version]$Version = "0.5.0")
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (!$Compiler) {
    $Compiler = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (!$Compiler) { throw 'Install Inno Setup 6 or specify -Compiler with the path to ISCC.exe.' }
# A fresh directory prevents removed dependencies from leaking into a later installer.
$stage = Join-Path $env:TEMP ("AudioFusion-publish-" + [guid]::NewGuid().ToString("N"))
try {
    dotnet publish "$root/src/AudioFusion.Desktop" -c Release "-p:Version=$Version" -o $stage
    if ($LASTEXITCODE) { throw 'Desktop publish failed.' }
    $knownFile = Join-Path $PSScriptRoot 'known-payload.txt'
    $known = Get-Content $knownFile
    $current = @(Get-ChildItem $stage -File -Recurse | ForEach-Object { [IO.Path]::GetRelativePath($stage,$_.FullName) })
    $retired = foreach ($name in $known) {
        if ($name -notin $current) {
            if ($name -match '[*?":{};]|(^|[\\/])\.\.([\\/]|$)' -or [IO.Path]::IsPathRooted($name)) { throw "Invalid payload entry $name" }
            'Type: files; Name: "{app}\' + $name + '"'
        }
    }
    [IO.File]::WriteAllLines("$PSScriptRoot/retired-files.iss",[string[]]@($retired | Where-Object { $_ }))
    & $Compiler "/DReleaseVersion=$Version" "/DPayloadDir=$stage" "$PSScriptRoot/AudioFusion.iss"
    if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
    @($known + $current) | Sort-Object -Unique | Set-Content $knownFile
    $hash = Get-FileHash "$root/release/AudioFusion-Setup-x64.exe"
    "$($hash.Hash)  AudioFusion-Setup-x64.exe" | Set-Content "$root/release/SHA256SUMS.txt"
    $hash
} finally {
    $resolved = [IO.Path]::GetFullPath($stage)
    if ([IO.Path]::GetDirectoryName($resolved) -eq [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') -and [IO.Path]::GetFileName($resolved) -match '^AudioFusion-publish-[0-9a-f]{32}$' -and (Test-Path -LiteralPath $resolved)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}

