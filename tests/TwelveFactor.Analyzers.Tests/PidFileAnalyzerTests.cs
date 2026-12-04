using Test = TwelveFactor.Analyzers.Tests.Infrastructure.AnalyzerTest<TwelveFactor.Analyzers.Analyzers.PidFileAnalyzer>;

namespace TwelveFactor.Analyzers.Tests;

public class PidFileAnalyzerTests
{
    [Fact]
    public Task Flags_pid_files() => Test.VerifyAsync("""
        using System;
        using System.Diagnostics;
        using System.IO;

        class Daemon
        {
            void WritePid(string path)
            {
                File.{|TF0801:WriteAllText("/var/run/app.pid", Environment.ProcessId.ToString())|};

                var pid = Process.GetCurrentProcess().Id;
                var text = pid.ToString();
                File.{|TF0801:WriteAllText(path, text)|};

                using var stream = {|TF0801:new FileStream("app.pid", FileMode.Create)|};
                File.{|TF0801:Delete(Path.Combine("/var/run", "app.pid"))|};
                var pidPath = "/tmp/app.pid";
                File.{|TF0801:Create(pidPath)|}.Dispose();
                using var writer = new StreamWriter(stream);
                writer.{|TF0801:WriteLine(Environment.ProcessId)|};
            }
        }
        """);

    [Fact]
    public Task Flags_daemonizing() => Test.VerifyAsync("""
        using System;
        using System.Diagnostics;
        using System.Runtime.InteropServices;

        class Daemon
        {
            [DllImport("libc")]
            private static extern int {|TF0801:fork|}();

            [DllImport("libc", EntryPoint = "setsid")]
            private static extern int {|TF0801:NewSession|}();

            void Detach()
            {
                Process.{|TF0801:Start(Environment.ProcessPath!, "--background")|};
                var info = new ProcessStartInfo { {|TF0801:FileName = "nohup"|}, Arguments = "dotnet app.dll" };
            }
        }
        """);

    [Fact]
    public Task Allows_ordinary_process_and_file_use() => Test.VerifyAsync("""
        using System;
        using System.Diagnostics;
        using System.IO;

        class Fine
        {
            void Run()
            {
                Console.WriteLine($"Started as {Environment.ProcessId}");
                File.WriteAllText("status.txt", "ok");
                Process.Start("dotnet", "--info");
                Console.Out.WriteLine(Environment.ProcessId);
            }
        }
        """);
}
