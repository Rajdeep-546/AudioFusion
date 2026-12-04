using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;

namespace AudioFusion;

internal sealed class BluetoothCodecDiagnosticsService
{
    public const string Unknown = "Unknown — managed by Windows";
    const string Provider = "{8776ad1e-5022-4451-a566-f47e708b9075}";
    readonly string session = $"AudioFusion-{Environment.ProcessId}";
    readonly List<string> history = new();
    string file = "";
    public string Outgoing { get; private set; } = Unknown;
    public bool Active { get; private set; }
    public void Record(string message) => history.Add($"{DateTimeOffset.Now:O}  {message}");
    public string Report => string.Join(Environment.NewLine, history);

    async Task Command(string arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"logman.exe"),arguments)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        using var first = Process.Start(info)!;
        var output = first.StandardOutput.ReadToEndAsync();
        var error = first.StandardError.ReadToEndAsync();
        await first.WaitForExitAsync();
        if (first.ExitCode == 0) return;
        var detail = (await output) + (await error);
        if (first.ExitCode != 5 && first.ExitCode != unchecked((int)0x80070005) && !detail.Contains("Access is denied",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(detail.Trim());
        using var elevated = Process.Start(new ProcessStartInfo(info.FileName,arguments) { UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden })!;
        await elevated.WaitForExitAsync();
        if (elevated.ExitCode != 0) throw new InvalidOperationException($"Windows trace command returned {elevated.ExitCode}.");
    }

    public static async Task<string> AdapterInventory()
    {
        var adapter = await Windows.Devices.Bluetooth.BluetoothAdapter.GetDefaultAsync();
        if(adapter == null) return "No default Windows Bluetooth adapter.";
        var info = await Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync(adapter.DeviceId,
            new[]{"System.Devices.DeviceInstanceId"});
        string driver = "Driver metadata unavailable";
        if(info.Properties.TryGetValue("System.Devices.DeviceInstanceId",out var id) && id is string instance) {
            var node=await Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync(instance,
                new[]{"System.Devices.Manufacturer","System.Devices.DriverVersion"},Windows.Devices.Enumeration.DeviceInformationKind.Device);
            driver=string.Join(" · ",node.Properties.Where(p=>p.Value!=null).Select(p=>$"{p.Key}={p.Value}"));
        }
        return $"{info.Name} · Classic supported: {adapter.IsClassicSupported} · LE supported: {adapter.IsLowEnergySupported} · {driver}";
    }
    // AudioFusion names raw trace captures with a 32-digit GUID. Exported reports are user files.
    internal static void PruneExpiredTraces()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioFusion", "Traces");
        try {
            if (!Directory.Exists(directory) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return;
            var cutoff = DateTime.UtcNow.AddDays(-30);
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.etl")) {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out _) || file.LastWriteTimeUtc >= cutoff || (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                try {
                    using var expired = new FileStream(file.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    public async Task Start()
    {
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AudioFusion","Traces");
        await Task.Run(PruneExpiredTraces);
        Directory.CreateDirectory(folder);
        file=Path.Combine(folder,$"{Guid.NewGuid():N}.etl");
        await Command($"start {session} -p {Provider} 0xffffffffffffffff 5 -o \"{file}\" -f bincirc -max 16 -ets");
        Active=true;
        Outgoing=Unknown;
        Record("Started Bluetooth ETW trace.");
    }
    public async Task Stop()
    {
        await Command($"stop {session} -ets");
        Active=false;
        Record($"Stopped trace. ETL: {file}");
        var observations=await Task.Run(() => Read(file));
        foreach(var item in observations) {
            Outgoing=item.Codec;
            history.Add($"{item.Time:O}  Outgoing A2DP streaming observed: {Outgoing}");
        }
        if(observations.Count==0) Record("No decodable A2dpStreaming codec event in this capture.");
    }
    static List<(DateTime? Time,string Codec)> Read(string path)
    {
        var result=new List<(DateTime?,string)>();
        using var source=new Microsoft.Diagnostics.Tracing.ETWTraceEventSource(path);
        source.Dynamic.All += e => {
            if(e.ProviderGuid != Guid.Parse(Provider) || e.EventName != "A2dpStreaming") return;
            string? Field(string key) {
                var index=Array.FindIndex(e.PayloadNames,n=>string.Equals(n,key,StringComparison.OrdinalIgnoreCase));
                return index<0 ? null : e.PayloadValue(index)?.ToString();
            }
            var raw=Field("A2dpStandardCodecId");
            if(!int.TryParse(raw,out var id)) return;
            string codec=id switch {0=>"SBC",1=>"MPEG-1/2 Audio",2=>"AAC",4=>"ATRAC",255=>$"Vendor-specific (vendor {Field("A2dpVendorId") ?? "unavailable"}, codec {Field("A2dpVendorCodecId") ?? "unavailable"})",_=>$"Codec ID {id}"};
            var parameters=e.PayloadNames.Where(n=>new[]{"SampleRate","ChannelMode","Bitrate","BitPool","A2dpSampleRate","A2dpChannelMode","A2dpBitrate"}.Contains(n,StringComparer.OrdinalIgnoreCase)).Select(n=>$"{n}={Field(n)}");
            result.Add((e.TimeStamp,string.Join(" · ",new[]{codec}.Concat(parameters))));
        };
        source.Process();
        return result;
    }
}


