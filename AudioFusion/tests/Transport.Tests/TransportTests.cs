using Xunit;
namespace AudioFusion;
public class TransportTests
{
    [Theory]
    [InlineData(1,2)]
    [InlineData(2,1)]
    [InlineData(1,0)]
    public async Task StopsPreviousOwnerBeforeStarting(int first,int next)
    {
        var coordinator=new AudioTransportCoordinator();
        int owner=0;
        Task Stop(){owner=0;return Task.CompletedTask;}
        Task Select(int mode)=>coordinator.Select((InputMode)mode,Stop,_=>{Assert.Equal(0,owner);owner=mode;return Task.CompletedTask;});
        await Select(first); await Select(next);
        Assert.Equal(next,owner);
        Assert.Equal((InputMode)next,coordinator.Mode);
    }
    [Fact] public async Task FailedStopBlocksNewRenderer()
    {
        var c=new AudioTransportCoordinator();
        bool started=false;
        await Assert.ThrowsAsync<IOException>(()=>c.Select(InputMode.Wifi,()=>throw new IOException(),_=>{started=true;return Task.CompletedTask;}));
        Assert.False(started);
    }
    [Fact] public async Task SupersededStartCannotOwnAudio()
    {
        var c=new AudioTransportCoordinator();
        var first=c.Select(InputMode.Bluetooth,()=>Task.CompletedTask,t=>Task.Delay(Timeout.Infinite,t));
        await c.Select(InputMode.Wifi,()=>Task.CompletedTask,_=>Task.CompletedTask);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>first);
        Assert.Equal(InputMode.Wifi,c.Mode);
    }
    [Fact] public async Task ActivationFailureCleansPartialRenderer()
    {
        int stops=0;
        var c=new AudioTransportCoordinator();
        await Assert.ThrowsAsync<IOException>(()=>c.Select(InputMode.Wifi,()=>{stops++;return Task.CompletedTask;},_=>throw new IOException()));
        Assert.Equal(2,stops); Assert.Equal(InputMode.None,c.Mode);
    }
}
