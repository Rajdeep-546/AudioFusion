using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AudioFusion;

// Each invitation is valid for one sender. Stopping the listener revokes the invitation.
internal sealed class WifiReceiver : IAsyncDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly TcpListener listener;
    private readonly X509Certificate2 identity;
    private readonly byte[] ticket = RandomNumberGenerator.GetBytes(32);
    private readonly Task loop;
    public string Invitation { get; }
    private volatile string? endpoint;
    public void SelectOutput(string? id) => endpoint = id;
    private readonly int targetMs;
    public volatile float Gain = 1;
    public WifiReceiver(IPAddress address, string? endpoint, int targetMs, Action<string> status)
    {
        this.endpoint = endpoint;
        this.targetMs = targetMs;
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=AudioFusion", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddDays(1));
        identity = X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.DefaultKeySet);
        listener = new TcpListener(address, 0);
        listener.Start(2);
        Invitation = $"{address},{((IPEndPoint)listener.LocalEndpoint).Port},{Convert.ToHexString(SHA256.HashData(identity.RawData))},{Convert.ToHexString(ticket)}";
        loop = Task.Run(() => Listen(status));
    }
    private async Task Listen(Action<string> status)
    {
        try {
            while (!stop.IsCancellationRequested) {
                using var client = await listener.AcceptTcpClientAsync(stop.Token);
                try {
                    using var tls = new SslStream(client.GetStream());
                    using var handshake = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    handshake.CancelAfter(TimeSpan.FromSeconds(8));
                    await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ApplicationProtocols = new List<SslApplicationProtocol>{ new("audiofusion-wlan1") }, ServerCertificate = identity }, handshake.Token);
                    byte[] hello = new byte[36];
                    await tls.ReadExactlyAsync(hello, handshake.Token);
                    if (!hello.AsSpan(0,4).SequenceEqual("AF01"u8) || !CryptographicOperations.FixedTimeEquals(ticket, hello.AsSpan(4))) continue;
                    await tls.WriteAsync(new byte[]{1}, stop.Token);
                    status("Streaming • stereo PCM, 48 kHz, 16 bit");
                    if(tls.NegotiatedApplicationProtocol == new SslApplicationProtocol("audiofusion-wlan1")) {
                        var metadata=new byte[4];
                        await tls.ReadExactlyAsync(metadata,handshake.Token);
                        PhoneFrequency=BinaryPrimitives.ReadInt32BigEndian(metadata);
                    }
                    Streaming=true;
                    await Play(tls, status);
                    return;
                } catch (Exception ex) when (!stop.IsCancellationRequested) {
                    status($"Connection ended. {ex.Message}");
                    // A used invitation is revoked even on a broken stream.
                    if (used) return;
                    await Task.Delay(500, stop.Token);
                }
            }
        } catch (Exception) when (stop.IsCancellationRequested) { }
        finally { Streaming=false; listener.Stop(); status("Receiver stopped. Generate a new invitation to stream again."); }
    }
    private long frames;
    private long resets;
    public long FrameCount => Interlocked.Read(ref frames);
    public long BufferResets => Interlocked.Read(ref resets);
    public bool Finished => loop.IsCompleted;
    public volatile bool Streaming;
    public volatile int PhoneFrequency;
    private bool used;
    private async Task Play(SslStream tls, Action<string> status)
    {
        used = true;
        var buffer = new BufferedWaveProvider(new WaveFormat(48000,16,2)) { BufferDuration = TimeSpan.FromMilliseconds(300) };
        using var enumerator = new MMDeviceEnumerator();
        MMDevice? device = null;
        WasapiOut? output = null;
        string? attempted = null;
        bool first = true;
        var volume = new VolumeSampleProvider(buffer.ToSampleProvider());
        try {
        byte[] frame = new byte[1924]; // 10 ms of interleaved PCM16, following a big-endian sequence number.
        uint expected = 0;
        var prefill = targetMs;
        var discard = new byte[1920];
        while (!stop.IsCancellationRequested) {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            await tls.ReadExactlyAsync(frame, deadline.Token);
            if (BinaryPrimitives.ReadUInt32BigEndian(frame) != expected++) throw new InvalidDataException("Unexpected audio frame sequence.");
            if (buffer.BufferedBytes + 1920 > buffer.BufferLength) {
                buffer.Read(discard, 0, discard.Length);
                Interlocked.Increment(ref resets);
            }
            Interlocked.Increment(ref frames);
            var requested = endpoint;
            if (first || attempted != requested) {
                first = false;
                attempted = requested;
                MMDevice? nextDevice = null;
                WasapiOut? nextOutput = null;
                try {
                    nextDevice = requested == null ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : enumerator.GetDevice(requested);
                    nextOutput = new WasapiOut(nextDevice, AudioClientShareMode.Shared, false, Math.Min(40, targetMs));
                    nextOutput.Init(volume.ToWaveProvider());
                    output?.Dispose();
                    device?.Dispose();
                    output = nextOutput;
                    device = nextDevice;
                    nextOutput = null;
                    nextDevice = null;
                    buffer.ClearBuffer();
                    status($"Playing to {device.FriendlyName} · stereo PCM over Wi-Fi");
                } catch (Exception ex) {
                    status($"Output switch failed. {ex.Message}");
                } finally { nextOutput?.Dispose(); nextDevice?.Dispose(); }
            }
            volume.Volume = Gain;
            if (output?.PlaybackState == PlaybackState.Playing && buffer.BufferedBytes == 0) {
                output.Pause();
                prefill = Math.Min(240, prefill + 10);
            }
            buffer.AddSamples(frame,4,1920);
            if (output != null && output.PlaybackState != PlaybackState.Playing && buffer.BufferedDuration.TotalMilliseconds >= prefill) output.Play();
        }
        } finally { output?.Dispose(); device?.Dispose(); }
    }
    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try { await loop; } finally { identity.Dispose(); stop.Dispose(); CryptographicOperations.ZeroMemory(ticket); }
    }
}




