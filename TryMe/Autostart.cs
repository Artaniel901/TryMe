using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace TryMe;

/// <summary>
/// Opens TryMe with the user's sign-in. Windows holds the programs in the Run key back until the
/// PC has calmed down, 79 to 140 seconds on the four starts measured in December 2026. A task that
/// belongs to the sign-in runs at once, even before Explorer, and needs no administrator. The Run
/// key stays the way out where Windows refuses the task.
/// </summary>
internal static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "TryMe",
        Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const int CreateOrUpdate = 6, OnlyWhileSignedIn = 3;

    static string TaskName => "TryMe " + Environment.UserName; // one for each user of the PC

    /// <summary>What <see cref="On"/> said last. For the end of a session, when there is no time to ask Windows.</summary>
    public static bool Known { get; private set; }

    public static bool On
    {
        get => Known = InRunKey && !TurnedOff || TaskIsOn;
        set
        {
            int refused = value ? Register() : 0;
            if (refused != 0) Log.Write("No task for the sign-in, the Run key does it: " + new Win32Exception(refused).Message);
            if (!value) Folder()?.DeleteTask(TaskName, 0);
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (refused != 0) key.SetValue(RunName, "\"" + Environment.ProcessPath + "\"");
                else key.DeleteValue(RunName, false);
            }
            Known = value;
        }
    }

    /// <summary>An earlier TryMe opens some other way, or stood in another folder: take the way of now.</summary>
    public static void Renew()
    {
        if (On && (InRunKey || !SignInTask.Opens(TaskXml, Program))) On = true;
    }

    /// <summary>TryMeStart shows the picture of last time at once and opens TryMe behind it (<see cref="StartPicture"/>). Without it TryMe opens itself.</summary>
    static string Program
    {
        get
        {
            string starter = Path.Combine(AppContext.BaseDirectory, "TryMeStart.exe");
            return File.Exists(starter) ? starter : Environment.ProcessPath!;
        }
    }

    static string TaskXml
    {
        get
        {
            string? xml = null;
            return Folder()?.GetTask(TaskName, out IRegisteredTask? task) == 0 && task?.Xml(out xml) == 0 ? xml ?? "" : "";
        }
    }

    static bool TaskIsOn
    {
        get
        {
            const int disabled = 1;
            return Folder()?.GetTask(TaskName, out IRegisteredTask? task) == 0 && task?.State(out int state) == 0 && state != disabled;
        }
    }

    static bool InRunKey
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is string;
        }
    }

    /// <summary>The user switched it off in Task Manager; that stays so.</summary>
    static bool TurnedOff
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Approved);
            return key?.GetValue(RunName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
        }
    }

    static int Register()
    {
        using WindowsIdentity user = WindowsIdentity.GetCurrent();
        string task = SignInTask.Xml(Program, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), user.User!.Value);
        return Folder() is { } folder ? folder.RegisterTask(TaskName, task, CreateOrUpdate, null, null, OnlyWhileSignedIn, null, out _) : -1;
    }

    static ITaskFolder? Folder()
    {
        try
        {
            var service = (ITaskService)(object)new TaskScheduler();
            return service.Connect(null, null, null, null) == 0 && service.GetFolder("\\", out ITaskFolder? root) == 0 ? root : null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            Log.Write(e);
            return null;
        }
    }

    // ---- Task Scheduler (only the methods up to the ones used) ----

    [ComImport, Guid("0F87369F-A4E5-4CFC-BD3E-73E6154572DD")]
    sealed class TaskScheduler { }

    [ComImport, Guid("2FABA4C7-4DA9-4013-9697-20CC3FD40F85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface ITaskService
    {
        [PreserveSig] int GetFolder([MarshalAs(UnmanagedType.BStr)] string path, out ITaskFolder? folder);
        void GetRunningTasks();
        void NewTask();
        [PreserveSig] int Connect(object? server, object? user, object? domain, object? password);
    }

    [ComImport, Guid("8CFAC062-A080-4C15-9A88-AA7C2AF80DFC"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface ITaskFolder
    {
        void Name();
        void Path();
        void GetFolder();
        void GetFolders();
        void CreateFolder();
        void DeleteFolder();
        [PreserveSig] int GetTask([MarshalAs(UnmanagedType.BStr)] string name, out IRegisteredTask? task);
        void GetTasks();
        [PreserveSig] int DeleteTask([MarshalAs(UnmanagedType.BStr)] string name, int flags);
        [PreserveSig] int RegisterTask([MarshalAs(UnmanagedType.BStr)] string name, [MarshalAs(UnmanagedType.BStr)] string xml, int flags,
            object? user, object? password, int logon, object? rights, out IRegisteredTask? task);
    }

    [ComImport, Guid("9C86F320-DEE3-4DD1-B972-A303F26B061E"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IRegisteredTask
    {
        void Name();
        void Path();
        [PreserveSig] int State(out int state);
        void Enabled();
        void Enable();
        void Run();
        void RunEx();
        void GetInstances();
        void LastRunTime();
        void LastTaskResult();
        void NumberOfMissedRuns();
        void NextRunTime();
        void Definition();
        [PreserveSig] int Xml([MarshalAs(UnmanagedType.BStr)] out string? xml);
    }
}
