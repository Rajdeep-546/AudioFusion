using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;
using Windows.Devices.Bluetooth;
using NAudio.CoreAudioApi;

namespace AudioFusion;
public sealed partial class MainWindow : Window
{
    private readonly ObservableCollection<DeviceInformation> devices = new();
    private readonly Dictionary<string, AudioPlaybackConnection> connections = new();
    private DeviceWatcher? watcher;
    private System.Windows.Forms.NotifyIcon? tray;
    private bool exiting;
    private void ConfigureTray()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open AudioFusion", null, (_, _) => DispatcherQueue.TryEnqueue(() => { AppWindow.Show(); Activate(); }));
        menu.Items.Add("Exit AudioFusion", null, (_, _) => DispatcherQueue.TryEnqueue(() => { exiting = true; Close(); }));
        tray = new System.Windows.Forms.NotifyIcon {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "AudioFusion",
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += (_, _) => DispatcherQueue.TryEnqueue(() => { AppWindow.Show(); Activate(); });
        AppWindow.Closing += (_, args) => {
            if (exiting || KeepRunning.IsOn == false) return;
            args.Cancel = true;
            AppWindow.Hide();
        };
    }
    private bool closed;
    public sealed class SourceSlot(int number)
    {
        public string Label => $"Wi-Fi source {number}";
        internal WifiReceiver? Engine;
        public double Volume = 100;
        public bool Muted;
        public string Status = "Waiting for Android. Share this invitation privately.";
    }
    private readonly ObservableCollection<SourceSlot> slots = new();
    private int nextNumber;
    private bool selecting;
    private SourceSlot? SelectedSlot => Receivers.SelectedItem as SourceSlot;
    private WifiReceiver? receiver => SelectedSlot?.Engine;
    private async void ChooseReceiver(object sender, SelectionChangedEventArgs args)
    {
        selecting = true;
        var slot = SelectedSlot;
        try {
            Gain.Value = slot?.Volume ?? 100;
            Mute.IsOn = slot?.Muted ?? false;
            Gain.IsEnabled = Mute.IsEnabled = slot != null;
            Invite.Text = slot?.Engine?.Invitation ?? "";
            InvitationCode.Visibility = Visibility.Collapsed;
            WifiStatus.Text = slot?.Status ?? "Create an invitation to add an Android source.";
            if (slot?.Engine != null) await ShowInvitation(slot.Engine);
        } catch (Exception ex) { WifiStatus.Text = ex.Message; }
        finally { selecting = false; }
    }
    readonly AudioTransportCoordinator transport = new();
    InputMode preference;
    int switchingGeneration;
    DateTimeOffset fallbackAfter;
    private async Task StopInputs()
    {
        foreach(var pair in connections.ToArray()) {
            pair.Value.Dispose();
            connections.Remove(pair.Key);
        }
        foreach(var slot in slots.ToArray()) {
            if(slot.Engine!=null) await slot.Engine.DisposeAsync();
            slots.Remove(slot);
        }
        Status.Text="Bluetooth phone audio inactive.";
        WifiStatus.Text="Wi-Fi receiver stopped.";
    }
    private async Task Switch(InputMode mode, bool fallback=false)
    {
        var device=Sources.SelectedItem as DeviceInformation;
        if(mode==InputMode.Bluetooth && device==null) {
            Pages.SelectedIndex=1;
            Status.Text="Select a paired phone and press Connect.";
            TransportStatus.Text=Status.Text;
            return;
        }
        if(!transport.Switching && mode==InputMode.Bluetooth && device!=null && connections.TryGetValue(device.Id,out var existing) && existing.State==AudioPlaybackConnectionState.Opened) return;
        if(!transport.Switching && mode==InputMode.Wifi && slots.Any(s=>s.Engine?.Finished==false)) {
            Pages.SelectedIndex=2;
            return;
        }
        int generation=++switchingGeneration;
        TransportStatus.Text=$"Switching phone audio to {mode}…";
        try {
            await transport.Select(mode,StopInputs,async token=>{
                if(closed) throw new OperationCanceledException();
                if(mode==InputMode.Bluetooth) await OpenBluetooth(device!,token);
                if(mode==InputMode.Wifi) OpenWifi();
            });
            if(generation!=switchingGeneration) return;
            preference=mode;
            Preferred.SelectedIndex=(int)mode;
            SavePreferences();
            TransportStatus.Text=mode switch {InputMode.None=>"Phone audio stopped.",InputMode.Wifi=>"Wi-Fi ready. Accept the invitation on the phone to start audio.",_=>"Bluetooth receiver open. Play media on the phone."};
            codec.Record(TransportStatus.Text);
        } catch(OperationCanceledException) { }
        catch(Exception ex) {
            if(generation!=switchingGeneration) return;
            Status.Text=WifiStatus.Text=TransportStatus.Text=$"Phone audio switch failed: {ex.Message}";
            codec.Record(TransportStatus.Text);
            if(!fallback && AutoFallback.IsChecked==true && mode!=InputMode.None && DateTimeOffset.UtcNow>=fallbackAfter) {
                fallbackAfter=DateTimeOffset.UtcNow.AddMinutes(1);
                var alternate=mode==InputMode.Bluetooth?InputMode.Wifi:InputMode.Bluetooth;
                codec.Record($"Attempting enabled fallback to {alternate}.");
                await Switch(alternate,true);
                TransportStatus.Text="Fallback: "+TransportStatus.Text;
            }
        }
    }
    private void OverviewDiagnostics(object sender,RoutedEventArgs args) => Pages.SelectedIndex=4;
    private async void QuickStop(object sender,RoutedEventArgs args)
    {
        await Switch(InputMode.None);
        Pages.SelectedIndex=0;
    }
    private void QuickMute(object sender,RoutedEventArgs args)
    {
        try {
            if(selectedEndpoint==null) { QuickFeedback.Text="Choose an output device in Mixer."; return; }
            var endpoint=selectedEndpoint.AudioEndpointVolume;
            endpoint.Mute=!endpoint.Mute;
            QuickFeedback.Text=$"{selectedEndpoint.FriendlyName} · {(endpoint.Mute?"Muted":"Unmuted")}";
        } catch(Exception ex) { QuickFeedback.Text=ex.Message; }
    }
    private void CopyInvitation(object sender,RoutedEventArgs args)
    {
        if(string.IsNullOrWhiteSpace(Invite.Text)) { WifiStatus.Text="Create an invitation first."; return; }
        try {
            var package=new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(Invite.Text);
            var options=new Windows.ApplicationModel.DataTransfer.ClipboardContentOptions { IsAllowedInHistory=false, IsRoamable=false };
            WifiStatus.Text=Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(package,options)?"Private invitation copied.":"Clipboard unavailable.";
        } catch(Exception ex) { WifiStatus.Text=ex.Message; }
    }
    private void OverviewMixer(object sender,RoutedEventArgs args) => Pages.SelectedIndex=3;
    private async void ApplyTransport(object sender,RoutedEventArgs args) {
        var mode=(InputMode)Preferred.SelectedIndex;
        await Switch(mode);
        if(mode==InputMode.Wifi && transport.Mode==mode) Pages.SelectedIndex=2;
    }
    private async void StopWifi(object sender,RoutedEventArgs args) { if(slots.Count>0) await Switch(InputMode.None); }
    private async void StartWifi(object sender,RoutedEventArgs args) => await Switch(InputMode.Wifi);
    private void OpenWifi()
    {
            if(Interfaces.SelectedItem is not System.Net.IPAddress address) throw new InvalidOperationException("Select a private local network address.");
            var slot = new SourceSlot(++nextNumber);
            int targetMs = Profile.SelectedIndex switch { 0 => 30, 2 => 150, _ => 60 };
            slot.Engine = new WifiReceiver(address, (Output.SelectedItem as OutputChoice)?.Id, targetMs, message => DispatcherQueue.TryEnqueue(() => {
                if (!slots.Contains(slot)) return;
                slot.Status = message;
                TransportStatus.Text=message;
                if (slot == SelectedSlot) WifiStatus.Text = message;
            }));
            slots.Add(slot);
            Receivers.SelectedItem = slot;
    } 
    private async Task ShowInvitation(WifiReceiver active)
    {
        using var code = QRCoder.QRCodeGenerator.GenerateQrCode(active.Invitation, QRCoder.QRCodeGenerator.ECCLevel.M);
        using var renderer = new QRCoder.PngByteQRCode(code);
        using var stream = new MemoryStream(renderer.GetGraphic(5));
        using var input = stream.AsRandomAccessStream();
        var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
        await bitmap.SetSourceAsync(input);
        if (receiver == active) {
            InvitationCode.Source = bitmap;
            InvitationCode.Visibility = Visibility.Visible;
        }
    }
    private void PageChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Pages?.SelectedItem is PivotItem shown && Equals(shown.Header,"Mixer") && selectedEndpoint!=null) meterTimer.Start();
        else meterTimer.Stop();
        if (Pages?.SelectedItem is PivotItem mixer && Equals(mixer.Header,"Mixer") && MixerStatus!=null && transport.Mode==InputMode.Bluetooth) MixerStatus.Text="Bluetooth phone volume is managed by Windows.";
        if (Pages?.SelectedItem is PivotItem overview && Equals(overview.Header,"Overview") && OverviewInfo!=null) {
            try { OverviewInfo.Text=$"{selectedEndpoint?.FriendlyName??"Output unavailable"} · {selectedEndpoint?.AudioClient.MixFormat.SampleRate} Hz · volume {selectedEndpoint?.AudioEndpointVolume.MasterVolumeLevelScalar:P0} · {devices.Count} available phone sources"; } catch(Exception ex) { OverviewInfo.Text=ex.Message; }
        }
        if (sender is Pivot pivot && pivot.SelectedItem is PivotItem page && Diagnostics != null && Equals(page.Header, "Diagnostics"))
            RefreshDiagnostics(sender, args);
    }
    private void RefreshDiagnostics(object sender, RoutedEventArgs args)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var lines = new List<string> {
            $"Bluetooth receiver connections: {connections.Values.Count(c => c.State == AudioPlaybackConnectionState.Opened)}",
            $"Exclusive phone transport: {transport.Mode}",
            $"Working memory: {process.WorkingSet64 / 1048576.0:F1} MiB",
            $"Wi-Fi PCM frames received: {receiver?.FrameCount ?? 0}",
            $"Wi-Fi buffer resets: {receiver?.BufferResets ?? 0}"
        };
        try {
            if (selectedEndpoint != null) {
                var format = selectedEndpoint.AudioClient.MixFormat;
                lines.Add($"Windows mix format: {format.SampleRate} Hz · {format.Channels} channels · {format.BitsPerSample} bit");
            }
        } catch (Exception ex) { lines.Add(ex.Message); }
        lines.Add($"Outgoing Bluetooth codec (last trace): {codec.Outgoing}");
        lines.Add($"Incoming Bluetooth codec: {BluetoothCodecDiagnosticsService.Unknown}");
        lines.Add("Windows PCM mix format describes the output endpoint. Wireless codec details require a negotiation event.");
        Diagnostics.Text = string.Join(Environment.NewLine, lines);
    }
    private async void InspectAdapter(object sender,RoutedEventArgs args)
    {
        var button=(Button)sender;
        button.IsEnabled=false;
        TraceFeedback.Text="Reading Bluetooth adapter properties…";
        try { var inventory=await BluetoothCodecDiagnosticsService.AdapterInventory(); codec.Record(inventory); TraceFeedback.Text=inventory; }
        catch(Exception ex) {TraceFeedback.Text=ex.Message;}
        finally {button.IsEnabled=true;}
    }
    readonly BluetoothCodecDiagnosticsService codec = new();
    private async void TraceToggle(object sender, RoutedEventArgs args)
    {
        TraceAction.IsEnabled=false;
        try {
            TraceFeedback.Text=codec.Active ? "Stopping and reading trace…" : "Starting Windows trace…";
            if(codec.Active) await codec.Stop(); else await codec.Start();
            TraceFeedback.Text=codec.Active ? "Recording. Start music or reconnect headphones, then stop to inspect." : codec.Report.Split(Environment.NewLine).Last();
        } catch(Exception ex) { TraceFeedback.Text=ex.Message; }
        finally {
            TraceAction.Content=codec.Active ? "Stop diagnostic trace" : "Start diagnostic trace";
            TraceAction.IsEnabled=true;
            RefreshDiagnostics(sender,args);
        }
    }
    private void MarkQuality(object sender,RoutedEventArgs args)
    {
        RefreshDiagnostics(sender,args);
        codec.Record("User heard a quality change. " + Diagnostics.Text.Replace(Environment.NewLine," | "));
        TraceFeedback.Text="Quality change marked at " + DateTime.Now.ToLongTimeString();
    }
    private async void ExportReport(object sender,RoutedEventArgs args)
    {
        try {
            RefreshDiagnostics(sender,args);
            using var dialog=new System.Windows.Forms.SaveFileDialog { Filter="Text report (*.txt)|*.txt",FileName="AudioFusion diagnostics.txt" };
            if(dialog.ShowDialog()!=System.Windows.Forms.DialogResult.OK) return;
            await File.WriteAllTextAsync(dialog.FileName,Diagnostics.Text+Environment.NewLine+codec.Report);
            TraceFeedback.Text="Saved report to "+dialog.FileName;
        } catch(Exception ex) { TraceFeedback.Text=ex.Message; }
    }
    private bool scanning;
    private async void NetworkSettings(object sender,RoutedEventArgs args)
    {
        try { if(!await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:network-wifi"))) WirelessResult.Text="Open Network & internet in Windows Settings."; }
        catch(Exception ex) { WirelessResult.Text=ex.Message; }
    }
    private async void CheckWireless(object sender,RoutedEventArgs args)
    {
        var button=(Button)sender;
        button.IsEnabled=false;
        WirelessResult.Text="Reading current connection and recent WLAN events…";
        try {
            var w=await Task.Run(WirelessDiagnosticsService.Read);
            int count=connections.Values.Count(c=>c.State==AudioPlaybackConnectionState.Opened);
            var active=slots.Where(s=>s.Engine?.Streaming==true).ToList();
            var phone=string.Join(", ",active.Select(s=>s.Engine!.PhoneFrequency).Where(f=>f>0).Select(f=>$"{f} MHz"));
            var text=$"{w.Time:T} · Wi-Fi {(w.Connected?"connected":"inactive")} · {w.Adapter}\nLaptop: {w.Band}, channel {w.Channel}, signal {w.Signal}, BSS frequency {w.Frequency?.ToString()??"unknown"} MHz\nPhone Wi-Fi: {(phone.Length>0?phone:"Unknown · check the connected network details on your phone")}\nOpen Bluetooth inputs: {count} · Streaming Wi-Fi PCM sources: {active.Count}\nPlayback endpoint selected in Mixer: {selectedEndpoint?.FriendlyName??"Unknown"} · Bluetooth output link unverified\nDiscovery: {(scanning?"user scan active":"paired-source watcher only")}\nPhysical drivers:\n{w.Drivers}\nRecent WLAN disconnect/failure events (UTC): {w.Events}\nEstimated coexistence risk: {WirelessCoexistenceService.Assess(w.Band,count,scanning)}";
            if(HideWirelessAdvice.IsChecked!=true && w.Band=="2.4 GHz" && count>0) text+="\nKeep internet connected and try 5 or 6 GHz Wi-Fi on both devices, or Ethernet on the PC. For Wi-Fi PCM, disconnect the phone Bluetooth input before starting the companion.";
            WirelessResult.Text=text;
            codec.Record(text);
        } catch(Exception ex) { WirelessResult.Text="Wireless details unavailable. "+ex.Message; }
        finally { button.IsEnabled=true; }
    }
    private bool settingsReady;
    private sealed record Preferences(int Theme, bool Background, int Profile, bool HideAdvice=false, InputMode PreferredMode=InputMode.None,bool Fallback=false);
    private static readonly string SettingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioFusion", "appearance.json");

    public MainWindow()
    {
        InitializeComponent();
        meterTimer.Tick += (_, _) => ReadEndpoint();
        SystemBackdrop = new MicaBackdrop();
        ConfigureTray();
        Sources.ItemsSource = devices;
        Receivers.ItemsSource = slots;
        Gain.IsEnabled = Mute.IsEnabled = false;
        var addresses = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
            .Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            .Where(a => a.GetAddressBytes() is [10, ..] or [192, 168, ..] or [172, >= 16 and <= 31, ..]).Distinct().ToList();
        Interfaces.ItemsSource = addresses;
        if (addresses.Count > 0) Interfaces.SelectedIndex = 0;
        var prefs = new Preferences(0, false, 1);
        try {
            if (File.Exists(SettingsFile)) {
                var json = File.ReadAllText(SettingsFile);
                prefs = int.TryParse(json, out int oldTheme) ? prefs with { Theme = oldTheme } :
                    JsonSerializer.Deserialize<Preferences>(json) ?? prefs;
            }
        } catch (Exception ex) { Status.Text = ex.Message; }
        Theme.SelectedIndex = Math.Clamp(prefs.Theme, 0, 2);
        Profile.SelectedIndex = Math.Clamp(prefs.Profile, 0, 2);
        KeepRunning.IsOn = prefs.Background;
        HideWirelessAdvice.IsChecked=prefs.HideAdvice;
        HideWirelessAdvice.Click += (_,_)=>SavePreferences();
        preference=prefs.PreferredMode;
        Preferred.SelectedIndex=(int)preference;
        AutoFallback.IsChecked=prefs.Fallback;
        AutoFallback.Click+=(_,_)=>SavePreferences();
        settingsReady = true;
        Profile.SelectionChanged += (_, _) => SavePreferences();
        KeepRunning.Toggled += (_, _) => SavePreferences(); 
        Closed += async (_, _) => {
            closed = true;
            await transport.Select(InputMode.None,StopInputs,_=>Task.CompletedTask);
            if (codec.Active) { try { await codec.Stop(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); } }
            if (tray != null) { tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); }
            meterTimer.Stop();
            ClearSessions();
            selectedEndpoint?.Dispose();
            if (watcher?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop();

            connections.Clear();

        };
    }

    private void Start(object sender, RoutedEventArgs args)
    {
        if (watcher != null) return;
        RefreshOutputs(sender, args);
        RefreshDiagnostics(sender, args);
        try {
            watcher = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector());
            watcher.Added += (_, device) => DispatcherQueue.TryEnqueue(() => { if (!closed) devices.Add(device); });
            watcher.Removed += (_, update) => DispatcherQueue.TryEnqueue(() => {
                var item = devices.FirstOrDefault(d => d.Id == update.Id);
                if (item != null) devices.Remove(item);
                if (connections.Remove(update.Id, out var connection)) {
                    connection.Dispose();
                    Status.Text=TransportStatus.Text="Bluetooth phone disconnected.";
                    codec.Record(Status.Text);
                }
            });
            watcher.EnumerationCompleted += (_, _) => DispatcherQueue.TryEnqueue(() =>
                Status.Text = devices.Count == 0 ? "No compatible paired phones found." : "Select a phone to connect.");
            watcher.Start();
        } catch (Exception ex) { Status.Text = ex.Message; }
    }

    private async void Connect(object sender,RoutedEventArgs args) => await Switch(InputMode.Bluetooth);
    private async Task OpenBluetooth(DeviceInformation device,CancellationToken token)
    {
        var connection=AudioPlaybackConnection.TryCreateFromId(device.Id) ?? throw new InvalidOperationException("Windows could not open this phone.");
        connections.Add(device.Id,connection);
        Status.Text=$"Connecting to {device.Name}…";
        await connection.StartAsync().AsTask(token);
        var result=await connection.OpenAsync().AsTask(token);
        if(result.Status!=AudioPlaybackConnectionOpenResultStatus.Success || connections.GetValueOrDefault(device.Id)!=connection)
            throw new InvalidOperationException($"Bluetooth connection ended: {result.Status}");
        Status.Text=$"Connected to {device.Name}.";
    }
    private async void Disconnect(object sender,RoutedEventArgs args) { if(connections.Count>0) await Switch(InputMode.None); }
    private readonly DispatcherTimer meterTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private MMDevice? selectedEndpoint;
    private bool readingEndpoint;
    public sealed record SessionChoice(string Name, AudioSessionControl Control);
    private readonly List<SessionChoice> sessionChoices = new();
    private bool readingSession;
    private void ClearSessions()
    {
        Sessions.ItemsSource = null;
        foreach (var item in sessionChoices) item.Control.Dispose();
        sessionChoices.Clear();
    }
    private void LoadSessions(object sender, RoutedEventArgs args)
    {
        ClearSessions();
        if (selectedEndpoint == null) return;
        try {
            var sessions = selectedEndpoint.AudioSessionManager.Sessions;
            for (int index = 0; index < sessions.Count; index++) {
                var control = sessions[index];
                string name = control.DisplayName;
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith('@')) {
                    try {
                        using var process = System.Diagnostics.Process.GetProcessById((int)control.GetProcessID);
                        name = process.ProcessName;
                    } catch (ArgumentException) { name = $"Audio session {index + 1}"; }
                }
                sessionChoices.Add(new(name, control));
            }
            Sessions.ItemsSource = sessionChoices.ToArray();
            Sessions.SelectedIndex = sessionChoices.Count > 0 ? 0 : -1;
            MixerStatus.Text = $"{sessionChoices.Count} audio sessions found.";
        } catch (Exception ex) { MixerStatus.Text = ex.Message; }
    }
    private void SelectSession(object sender, SelectionChangedEventArgs args)
    {
        readingSession = true;
        try {
            bool available = Sessions.SelectedItem is SessionChoice;
            SessionGain.IsEnabled = SessionMute.IsEnabled = available;
            if (Sessions.SelectedItem is SessionChoice item) {
                SessionGain.Value = item.Control.SimpleAudioVolume.Volume * 100;
                SessionMute.IsOn = item.Control.SimpleAudioVolume.Mute;
            }
        } catch (Exception ex) { MixerStatus.Text = ex.Message; }
        finally { readingSession = false; }
    }
    private void ChangeSessionGain(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs args)
    {
        if (readingSession || Sessions.SelectedItem is not SessionChoice item) return;
        try { item.Control.SimpleAudioVolume.Volume = (float)(args.NewValue / 100); }
        catch (Exception ex) { MixerStatus.Text = ex.Message; }
    }
    private void ChangeSessionMute(object sender, RoutedEventArgs args)
    {
        if (readingSession || Sessions.SelectedItem is not SessionChoice item) return;
        try { item.Control.SimpleAudioVolume.Mute = SessionMute.IsOn; }
        catch (Exception ex) { MixerStatus.Text = ex.Message; }
    }
    private void SelectEndpoint(object sender, SelectionChangedEventArgs args)
    {
        meterTimer.Stop();
        ClearSessions();
        selectedEndpoint?.Dispose();
        selectedEndpoint = null;
        if (Output.SelectedItem is not OutputChoice choice) return;
        try {
            using var enumerator = new MMDeviceEnumerator();
            selectedEndpoint = choice.Id == null ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : enumerator.GetDevice(choice.Id);
            foreach (var slot in slots) slot.Engine?.SelectOutput(choice.Id);
            var mix = selectedEndpoint.AudioClient.MixFormat;
            codec.Record($"Selected render endpoint: {selectedEndpoint.FriendlyName}, {mix.Channels} channels, {mix.SampleRate} Hz");
            RouteInfo.Text = $"{selectedEndpoint.FriendlyName} · {mix.Channels} channels · {mix.SampleRate / 1000.0:g} kHz" + (mix.Channels == 1 ? " · Mono output. Choose stereo headphones for music." : "");
            OverviewInfo.Text=RouteInfo.Text;
            ReadEndpoint();
            if (Pages.SelectedItem is PivotItem current && Equals(current.Header,"Mixer")) meterTimer.Start();
        } catch (Exception ex) { MixerStatus.Text = ex.Message; }
    }
    private void ReadEndpoint()
    {
        if (selectedEndpoint == null) return;
        readingEndpoint = true;
        try {
            Master.Value = selectedEndpoint.AudioEndpointVolume.MasterVolumeLevelScalar * 100;
            MasterMute.IsOn = selectedEndpoint.AudioEndpointVolume.Mute;
            Meter.Value = selectedEndpoint.AudioMeterInformation.MasterPeakValue * 100;
        } catch (Exception ex) {
            meterTimer.Stop();
            MixerStatus.Text = $"Output unavailable. Refresh outputs. {ex.Message}";
        } finally { readingEndpoint = false; }
    }
    private void SetMasterVolume(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs args)
    {
        if (readingEndpoint || selectedEndpoint == null) return;
        try { selectedEndpoint.AudioEndpointVolume.MasterVolumeLevelScalar = (float)(args.NewValue / 100); }
        catch (Exception ex) { MixerStatus.Text = ex.Message; }
    }
    private void SetMasterMute(object sender, RoutedEventArgs args)
    {
        if (readingEndpoint || selectedEndpoint == null) return;
        try { selectedEndpoint.AudioEndpointVolume.Mute = MasterMute.IsOn; }
        catch (Exception ex) { MixerStatus.Text = ex.Message; }
    }
    public sealed record OutputChoice(string Name, string? Id);
    private void RefreshOutputs(object sender, RoutedEventArgs args)
    {
        try {
            using var enumerator = new MMDeviceEnumerator();
            var choices = new List<OutputChoice> { new("Windows default", null) };
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) {
                using (device) choices.Add(new(device.FriendlyName, device.ID));
            }
            var previous = (Output.SelectedItem as OutputChoice)?.Id;
            Output.ItemsSource = choices;
            Output.SelectedItem = choices.FirstOrDefault(c => c.Id == previous) ?? choices[0];
        } catch (Exception ex) { MixerStatus.Text = ex.Message; }
    }
    private void AdjustGain(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs args)
        => ApplyGain();
    private void AdjustMute(object sender, RoutedEventArgs args) => ApplyGain();
    private void ApplyGain()
    {
        var slot = SelectedSlot;
        if (selecting || slot?.Engine == null) return;
        var engine = slot.Engine;
        slot.Volume = Gain.Value;
        slot.Muted = Mute.IsOn;
        engine.Gain = slot.Muted ? 0 : (float)(slot.Volume / 100);
    }
    private async void Scan(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        try {
            scanning=true;
            PairStatus.Text = "Searching for discoverable devices…";
            var found = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(false));
            Nearby.ItemsSource = found.Where(d => d.Pairing.CanPair).ToList();
            Nearby.SelectedIndex = 0;
            PairStatus.Text = Nearby.SelectedItem == null ? "No devices found. Enable pairing on the phone and scan again." : "Choose the device you want to pair.";
        } catch (Exception ex) { PairStatus.Text = ex.Message; }
        finally { scanning=false; button.IsEnabled = true; }
    }
    private async void Pair(object sender, RoutedEventArgs args)
    {
        if (Nearby.SelectedItem is not DeviceInformation device) { PairStatus.Text = "Select a nearby device first."; return; }
        var button = (Button)sender;
        button.IsEnabled = false;
        var ceremony = device.Pairing.Custom;
        ceremony.PairingRequested += ConfirmPairing;
        try {
            var result = await ceremony.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ConfirmPinMatch | DevicePairingKinds.DisplayPin);
            PairStatus.Text = $"{device.Name} · {result.Status}";
        }
        catch (Exception ex) { PairStatus.Text = ex.Message; }
        finally { ceremony.PairingRequested -= ConfirmPairing; button.IsEnabled = true; }
    }
    private void ConfirmPairing(DeviceInformationCustomPairing sender, DevicePairingRequestedEventArgs args)
    {
        var defer = args.GetDeferral();
        if (!DispatcherQueue.TryEnqueue(async () => {
            try {
                var dialog = new ContentDialog {
                    XamlRoot = Root.XamlRoot,
                    Title = $"Pair {args.DeviceInformation.Name}?",
                    Content = args.PairingKind switch {
                        DevicePairingKinds.ConfirmPinMatch => $"Confirm that the phone shows {args.Pin}.",
                        DevicePairingKinds.DisplayPin => $"Enter {args.Pin} on the phone.",
                        _ => "Allow this device to pair with your PC?"
                    },
                    PrimaryButtonText = "Pair", CloseButtonText = "Cancel"
                };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary) args.Accept();
            } catch (Exception ex) { PairStatus.Text = ex.Message; }
            finally { defer.Complete(); }
        })) defer.Complete();
    }
    private void ThemeChanged(object sender, SelectionChangedEventArgs args)
    {
        Root.RequestedTheme = Theme.SelectedIndex switch { 1 => ElementTheme.Light, 2 => ElementTheme.Dark, _ => ElementTheme.Default };
        SavePreferences();
    }
    private void SavePreferences()
    {
        if (!settingsReady) return;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new Preferences(Theme.SelectedIndex, KeepRunning.IsOn, Profile.SelectedIndex, HideWirelessAdvice.IsChecked==true,preference,AutoFallback.IsChecked==true)));
        } catch (Exception ex) { Status.Text = $"Appearance could not be saved. {ex.Message}"; }
    }
}








