using System.Xml.Linq;
using TryMe;

namespace TryMe.Tests;

public class SignInTaskTests
{
    static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    const string User = "S-1-5-21-1-2-3-1001";

    static XElement Task(string program = @"D:\Apps\TryMe.exe") => XDocument.Parse(SignInTask.Xml(program, @"C:\Users\me", User)).Root!;

    static string Value(XElement task, string name) => task.Descendants(Ns + name).Single().Value;

    [Fact]
    public void Runs_the_program_at_the_sign_in_of_this_user_only_without_waiting()
    {
        XElement task = Task(), trigger = task.Descendants(Ns + "LogonTrigger").Single();
        Assert.Equal(User, trigger.Element(Ns + "UserId")!.Value);
        Assert.Null(trigger.Element(Ns + "Delay"));
        Assert.Equal(@"D:\Apps\TryMe.exe", Value(task, "Command"));
        Assert.Equal(@"C:\Users\me", Value(task, "WorkingDirectory"));
    }

    [Fact]
    public void Asks_for_no_administrator_and_no_password()
    {
        XElement who = Task().Descendants(Ns + "Principal").Single();
        Assert.Equal(User, who.Element(Ns + "UserId")!.Value);
        Assert.Equal("LeastPrivilege", who.Element(Ns + "RunLevel")!.Value);
        Assert.Equal("InteractiveToken", who.Element(Ns + "LogonType")!.Value);
    }

    [Fact]
    public void Is_never_ended_by_Windows_nor_held_back_on_battery()
    {
        XElement task = Task();
        Assert.Equal("PT0S", Value(task, "ExecutionTimeLimit"));
        Assert.Equal("false", Value(task, "DisallowStartIfOnBatteries"));
        Assert.Equal("false", Value(task, "StopIfGoingOnBatteries"));
        Assert.Equal("4", Value(task, "Priority")); // 7, the default, is below normal
    }

    [Theory]
    [InlineData(@"D:\Q&A <apps>\Try Me.exe")]
    [InlineData(@"D:\Aplikasi 'baru'\TryMe.exe")]
    public void Keeps_unusual_folder_names(string program) => Assert.Equal(program, Value(Task(program), "Command"));

    [Theory]
    [InlineData(@"D:\Apps\TryMeStart.exe")]
    [InlineData(@"D:\Q&A <apps>\Try Me.exe")]
    [InlineData(@"D:\Aplikasi 'baru'\TryMe.exe")]
    public void Knows_its_own_task_again(string program)
    {
        string given = SignInTask.Xml(program, @"C:\Users\me", User), back = XDocument.Parse(given).ToString(); // written anew, as Windows does it
        Assert.True(SignInTask.Opens(given, program));
        Assert.True(SignInTask.Opens(back, program.ToLowerInvariant()));
    }

    [Theory]
    [InlineData(@"D:\Apps\TryMe.exe", @"D:\Apps\TryMeStart.exe")]
    [InlineData(@"D:\Apps\TryMeStart.exe", @"D:\Apps\TryMe.exe")]
    [InlineData(@"D:\Old\TryMeStart.exe", @"D:\Apps\TryMeStart.exe")]
    public void Notices_a_task_for_another_program(string registered, string wanted) =>
        Assert.False(SignInTask.Opens(SignInTask.Xml(registered, @"C:\Users\me", User), wanted));

    [Fact]
    public void No_task_opens_nothing() => Assert.False(SignInTask.Opens("", @"D:\Apps\TryMe.exe"));
}
