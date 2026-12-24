using System.Runtime.CompilerServices;

namespace TryMe;

/// <summary>The entry point. As the video player (<see cref="VideoHost"/>) this program never touches WPF.</summary>
internal static class Program
{
    [STAThread]
    static int Main(string[] args) => args is [VideoHost.Switch, string video] ? VideoHost.Run(video) : RunApp();

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RunApp()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
