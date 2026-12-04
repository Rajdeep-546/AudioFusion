param([Parameter(Mandatory)][string]$Executable, [switch]$TestAudio)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$process = Start-Process -FilePath (Resolve-Path $Executable) -PassThru -WindowStyle Hidden
try {
    $window = $null
    for ($i = 0; $i -lt 100 -and !$window; $i++) {
        Start-Sleep -Milliseconds 200
        $process.Refresh()
        if ($process.HasExited) { throw "AudioFusion exited during startup with code $($process.ExitCode)." }
        if ($process.MainWindowHandle -ne 0) {
            $window = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    }
    if (!$window) { throw 'Main window did not appear.' }
    $scope = [System.Windows.Automation.TreeScope]::Descendants
    foreach ($tab in 'Overview','Bluetooth','Wi-Fi','Mixer','Diagnostics','Settings') {
        $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,$tab)
        $element = $null
        for ($n=0; $n -lt 30 -and !$element; $n++) {
            $element = $window.FindFirst($scope,$condition)
            if (!$element) { Start-Sleep -Milliseconds 200 }
        }
        if (!$element) { throw "Missing tab $tab." }
        $pattern = $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $pattern.Select()
        if (!$pattern.Current.IsSelected) { throw "Could not select $tab." }
        Write-Output "Passed — $tab"
    }
    if ($TestAudio) {
        function Find-Control([string]$value, [switch]$ByName) {
            $property = if ($ByName) { [System.Windows.Automation.AutomationElement]::NameProperty } else { [System.Windows.Automation.AutomationElement]::AutomationIdProperty }
            $condition = [System.Windows.Automation.PropertyCondition]::new($property, $value)
            $window.FindFirst($scope, $condition)
        }
        function Select-Page([string]$name) {
            (Find-Control $name -ByName).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Milliseconds 400
        }
        Select-Page 'Diagnostics'
        $expander=Find-Control 'Wireless stability' -ByName
        $expander.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        (Find-Control 'Check wireless stability' -ByName).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        for ($sample=0; $sample -lt 150; $sample++) {
            Start-Sleep -Milliseconds 250
            $report=(Find-Control WirelessResult).Current.Name
            if ($report -match 'Estimated coexistence risk:') { break }
        }
        if ($report -notmatch 'Estimated coexistence risk:') { throw "Wireless snapshot failed: $report" }
        Write-Output $report
        Select-Page 'Wi-Fi'
        (Find-Control 'Create invitation' -ByName).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        for ($attempt=0; $attempt -lt 50; $attempt++) {
            Start-Sleep -Milliseconds 200
            $invite = (Find-Control Invite).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
            if ($invite) { break }
        }
        if (!$invite) { throw 'The app could not create an invitation on this host.' }
        $fields = $invite.Split(',')
        Add-Type -TypeDefinition @"
using System;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
public static class TestPcmSender {
    public static void Send(string[] invite) {
        using var client = new TcpClient();
        client.Connect(invite[0], int.Parse(invite[1]));
        using var tls = new SslStream(client.GetStream(), false, (s, cert, chain, errors) =>
            cert != null && Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())) == invite[2]);
        tls.ReadTimeout = 5000;
        tls.AuthenticateAsClient(invite[0]);
        tls.Write(System.Text.Encoding.ASCII.GetBytes("AF01"));
        tls.Write(Convert.FromHexString(invite[3]));
        if (tls.ReadByte() != 1) throw new Exception("Receiver rejected invitation.");
        byte[] frame = new byte[1924];
        for (byte index=0; index<20; index++) {
            frame[3]=index;
            tls.Write(frame);
            System.Threading.Thread.Sleep(10);
        }
    }
}
"@
        [TestPcmSender]::Send($fields)
        Select-Page 'Diagnostics'
        for ($retry=0; $retry -lt 25; $retry++) {
            (Find-Control "Refresh readings" -ByName).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 200
            $reading = (Find-Control Diagnostics).Current.Name
            if ($reading -match "PCM frames received: 20\b") { break }
        }
        if ($reading -notmatch 'PCM frames received: 20\b') { throw "Unexpected diagnostics. $reading" }
        Write-Output 'Passed — pinned TLS, invitation authentication and 20 silent PCM frames'
    } 
} finally {
    if (!$process.HasExited) {
        $null = $process.CloseMainWindow()
        if (!$process.WaitForExit(3000)) { $process.Kill(); $process.WaitForExit() }
    }
    $process.Dispose()
}





