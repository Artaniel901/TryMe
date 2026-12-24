using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TryMe;

/// <summary>Names this start of the PC and this sign-in: it tells "the PC was started again" from "TryMe was opened again".</summary>
public static class PcSession
{
    public static string Current()
    {
        // Windows counts its starts here. Without the number the sign-in alone still tells most of it.
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters");
        int start = key?.GetValue("BootId") is int number ? number : 0;
        const int statistics = 10, query = 8;
        if (!OpenProcessToken(GetCurrentProcess(), query, out nint token)) throw new Win32Exception();
        try
        {
            if (!GetTokenInformation(token, statistics, out TokenStatistics s, Marshal.SizeOf<TokenStatistics>(), out _)) throw new Win32Exception();
            return $"{start:x}-{s.SignIn:x}";
        }
        finally { CloseHandle(token); }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct TokenStatistics
    {
        public long Id, SignIn, Expires;
        public int Type, Level, Charged, Available, Groups, Privileges;
        public long Modified;
    }

    [DllImport("kernel32.dll")] static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(nint process, int access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(nint token, int what, out TokenStatistics value, int size, out int needed);
}
