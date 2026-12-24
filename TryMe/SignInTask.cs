using System.Security;

namespace TryMe;

/// <summary>
/// The task for Windows' Task Scheduler that opens a program when one user signs in. What Windows
/// would do by itself does not suit a program that stays open: end it after three days, hold it
/// back on battery and run it with a low priority.
/// </summary>
public static class SignInTask
{
    /// <summary>Whether a task made by <see cref="Xml"/> opens this program. Windows gives the text back with other escapes than it got.</summary>
    public static bool Opens(string xml, string program) =>
        xml.Replace("&apos;", "'").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&")
            .Contains($"<Command>{program}</Command>", StringComparison.OrdinalIgnoreCase);

    /// <param name="user">The user's security identifier (S-1-5-21-…).</param>
    public static string Xml(string program, string folder, string user) => $"""
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo>
            <Description>Opens the Menu Bar and the Dock when you sign in. Switch it off in their settings.</Description>
          </RegistrationInfo>
          <Triggers>
            <LogonTrigger>
              <UserId>{SecurityElement.Escape(user)}</UserId>
            </LogonTrigger>
          </Triggers>
          <Principals>
            <Principal id="user">
              <UserId>{SecurityElement.Escape(user)}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>LeastPrivilege</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <AllowHardTerminate>false</AllowHardTerminate>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>4</Priority>
          </Settings>
          <Actions Context="user">
            <Exec>
              <Command>{SecurityElement.Escape(program)}</Command>
              <WorkingDirectory>{SecurityElement.Escape(folder)}</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;
}
