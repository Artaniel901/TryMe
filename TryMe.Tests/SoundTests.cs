using System.Runtime.InteropServices;
using TryMe;
using Xunit;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

public class SoundTests
{
    /// <summary>
    /// Windows has one device list per process, and .NET one object for it: that of the class that asked
    /// first. In TryMe this is the volume in the Menu Bar, on the thread of the windows; the edge light
    /// asks later, on its own thread, and stood still although music played.
    /// </summary>
    [SpeakerFact]
    public void The_edge_light_hears_the_speaker_although_another_part_asked_first()
    {
        object? first = null;
        using ManualResetEventSlim asked = new(), done = new();
        var bar = new Thread(() =>
        {
            first = new DeviceList();
            asked.Set();
            done.Wait();
        });
        bar.SetApartmentState(ApartmentState.STA);
        bar.Start();
        asked.Wait();
        try
        {
            Exception? refused = null;
            using var levels = new AudioLevels(e => refused = e);
            levels.Playing();
            Assert.True(levels.HasMeter);
            levels.Read(0.02f);
            Assert.True(levels.Records);
            Assert.Null(refused);
        }
        finally
        {
            done.Set();
            bar.Join();
            GC.KeepAlive(first);
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] sealed class DeviceList { }

    sealed class SpeakerFact : FactAttribute
    {
        public SpeakerFact() => Skip = waveOutGetNumDevs() == 0 ? "This PC has no speaker" : null;
        [DllImport("winmm.dll")] static extern uint waveOutGetNumDevs();
    }
}
