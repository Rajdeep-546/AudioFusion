using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;

namespace AudioFusion;

internal record WirelessSnapshot(string Adapter, string Band, string Channel, string Signal, int? Frequency, string Drivers, string Events, DateTimeOffset Time, bool Connected);

internal static class WirelessDiagnosticsService
{
    static async Task<string> Query(string exe,string args)
    {
        using var process = new Process { StartInfo = new(Path.Combine(Environment.SystemDirectory,exe),args) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true } };
        process.Start();
        var output=process.StandardOutput.ReadToEndAsync();
        var error=process.StandardError.ReadToEndAsync();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try { await process.WaitForExitAsync(deadline.Token); }
        catch(OperationCanceledException) { process.Kill(true); return "Unavailable (query timed out)"; }
        return process.ExitCode==0 ? (await output).Trim() : "Unavailable: "+(await error).Trim();
    }
    public static async Task<WirelessSnapshot> Read()
    {
        var profiles=Windows.Networking.Connectivity.NetworkInformation.GetConnectionProfiles();
        var profile=profiles.FirstOrDefault(p=>p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel()!=NetworkConnectivityLevel.None);
        var adapter=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>Guid.TryParse(n.Id,out var id) && id==profile?.NetworkAdapter?.NetworkAdapterId);
        var wlan=await Query("netsh.exe","wlan show interfaces");
        var block=Regex.Split(wlan,@"(?im)(?=^\s*Name\s*:)").FirstOrDefault(b=>adapter!=null && b.Contains(adapter.Id.Trim('{','}'),StringComparison.OrdinalIgnoreCase)) ?? "";
        string Field(string key) { var match=Regex.Match(block,@"(?im)^\s*"+key+@"\s*:\s*(.+)$"); return match.Success?match.Groups[1].Value.Trim():"Unknown"; }
        int? frequency=adapter!=null && Guid.TryParse(adapter.Id,out var wlanId) ? ConnectedBss.FrequencyMHz(wlanId) : null;
        var drivers=await Query(@"WindowsPowerShell\v1.0\powershell.exe","-NoProfile -NonInteractive -Command \"Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceClass -in 'NET','BLUETOOTH' -and $_.DeviceID -match '^(PCI|USB)' } | ForEach-Object { $_.DeviceName + ' | ' + $_.Manufacturer + ' | ' + $_.DriverVersion }\"");
        var events=await Query("wevtutil.exe","qe Microsoft-Windows-WLAN-AutoConfig/Operational /q:\"*[System[(EventID=8003 or EventID=8002) and TimeCreated[timediff(@SystemTime) <= 900000]]]\" /rd:true /c:5 /f:xml");
        var timestamps=Regex.Matches(events,"SystemTime=['\"]([^'\"]+)").Select(m=>m.Groups[1].Value).ToArray();
        var eventText=events.StartsWith("Unavailable")?events:timestamps.Length==0?"None recorded in last 15 min":string.Join(", ",timestamps);
        return new(adapter?.Description??"Unknown",frequency switch { >=2400 and <2500=>"2.4 GHz",>=4900 and <5925=>"5 GHz",>=5925 and <=7125=>"6 GHz",_=>Field("Band") },Field("Channel"),Field("Signal"),frequency,drivers,eventText,DateTimeOffset.Now,profile!=null);
    }
}


