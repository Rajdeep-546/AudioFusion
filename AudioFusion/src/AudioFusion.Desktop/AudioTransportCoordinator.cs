namespace AudioFusion;

internal enum InputMode { None, Bluetooth, Wifi }

internal sealed class AudioTransportCoordinator
{
    readonly SemaphoreSlim gate = new(1);
    CancellationTokenSource? pending;
    public bool Switching => pending != null;
    public InputMode Mode { get; private set; }
    public async Task Select(InputMode requested, Func<Task> stop, Func<CancellationToken,Task> start)
    {
        var request = new CancellationTokenSource();
        Interlocked.Exchange(ref pending,request)?.Cancel();
        await gate.WaitAsync();
        try {
            request.Token.ThrowIfCancellationRequested();
            await stop();
            Mode = InputMode.None;
            request.Token.ThrowIfCancellationRequested();
            try {
                await start(request.Token);
                request.Token.ThrowIfCancellationRequested();
                Mode = requested;
            } catch {
                await stop();
                throw;
            }
        } finally {
            Interlocked.CompareExchange(ref pending,null,request);
            gate.Release();
            request.Dispose();
        }
    }
}

