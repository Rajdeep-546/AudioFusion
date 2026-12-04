# Run in Windows PowerShell 5.1. Ctrl+C releases the receiver.
#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$audioType = [Windows.Media.Audio.AudioPlaybackConnection,Windows.Media.Audio,ContentType=WindowsRuntime]
$deviceType = [Windows.Devices.Enumeration.DeviceInformation,Windows.Devices.Enumeration,ContentType=WindowsRuntime]
$collection = [Windows.Devices.Enumeration.DeviceInformationCollection,Windows.Devices.Enumeration,ContentType=WindowsRuntime]
$resultType = [Windows.Media.Audio.AudioPlaybackConnectionOpenResult,Windows.Media.Audio,ContentType=WindowsRuntime]
$methods = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
function Wait-WinRt($operation, [Type]$type) {
    if ($type) {
        $method = $methods | Where-Object { $_.IsGenericMethodDefinition -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
        $task = $method.MakeGenericMethod($type).Invoke($null, @($operation))
    } else {
        $method = $methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' } | Select-Object -First 1
        $task = $method.Invoke($null, @($operation))
    }
    $task.Wait()
    if ($type) { return $task.Result }
}
$devices = @(Wait-WinRt ($deviceType::FindAllAsync($audioType::GetDeviceSelector())) $collection)
if (!$devices.Count) { Write-Output 'No compatible paired sources found. Pair your phone in Windows Bluetooth settings and run again.'; return }
for ($i = 0; $i -lt $devices.Count; $i++) { Write-Output "[$i] $($devices[$i].Name)" }
[int]$index = Read-Host 'Source number'
if ($index -lt 0 -or $index -ge $devices.Count) { throw 'Invalid source number.' }
$connection = $audioType::TryCreateFromId($devices[$index].Id)
if (!$connection) { throw 'Windows could not create the audio connection.' }
try {
    Wait-WinRt ($connection.StartAsync()) $null
    $opened = Wait-WinRt ($connection.OpenAsync()) $resultType
    if ($opened.Status -ne 'Success') { throw "Windows reported $($opened.Status)" }
    Read-Host 'Play media on your phone. Press Enter to disconnect'
} finally { $connection.Dispose() }
