using TwelveFactor.Analyzers.Tests.Infrastructure;
using Test = TwelveFactor.Analyzers.Tests.Infrastructure.AnalyzerTest<TwelveFactor.Analyzers.Analyzers.FileLogSinkAnalyzer>;

namespace TwelveFactor.Analyzers.Tests;

public class FileLogSinkAnalyzerTests
{
    [Fact]
    public Task Flags_file_and_event_log_sinks_in_code() => new Test()
        .WithStubs(Stubs.Serilog, Stubs.NLog, Stubs.Log4Net)
        .WithSource("/repo/src/Web/Logging.cs", """
            using System;
            using System.Diagnostics;
            using Microsoft.Extensions.Logging;
            using Serilog;

            class Logging
            {
                void Configure(ILoggingBuilder logging)
                {
                    var config = new LoggerConfiguration();
                    config.WriteTo.Console();
                    config.WriteTo.{|TF1101:File("logs/app.log")|};
                    new LoggerConfiguration()
                        .WriteTo.Console()
                        .WriteTo.{|TF1101:File("logs/chained.log")|};
                    config.AuditTo.{|TF1101:File("logs/audit.log")|};

                    var nlog = {|TF1101:new NLog.Targets.FileTarget("file")|};
                    var log4 = {|TF1101:new log4net.Appender.RollingFileAppender()|};

                    logging.{|TF1101:AddEventLog()|};
                    EventLog.{|TF1101:WriteEntry("app", "started")|};
                    Trace.Listeners.Add({|TF1101:new TextWriterTraceListener("trace.log")|});
                }
            }
            """)
        .RunAsync();

    [Fact]
    public Task Allows_stdout_sinks() => new Test()
        .WithStubs(Stubs.Serilog, Stubs.NLog, Stubs.Log4Net)
        .WithSource("/repo/src/Web/Logging.cs", """
            using System;
            using System.Diagnostics;
            using Microsoft.Extensions.Logging;
            using Serilog;

            class Logging
            {
                void Configure(ILoggingBuilder logging)
                {
                    new LoggerConfiguration().WriteTo.Console();
                    var nlog = new NLog.Targets.ConsoleTarget("console");
                    var log4 = new log4net.Appender.ConsoleAppender();
                    logging.AddConsole();
                    logging.AddJsonConsole();
                    Trace.Listeners.Add(new TextWriterTraceListener(Console.Out));
                    Trace.Listeners.Add(new ConsoleTraceListener());
                }
            }
            """)
        .RunAsync();

    [Fact]
    public Task Skips_tests() => new Test()
        .WithStubs(Stubs.Serilog)
        .WithProjectProperty("IsTestProject", "true")
        .WithSource("/repo/tests/LogTests.cs", """
            using Serilog;
            class LogTests { void Run() => new LoggerConfiguration().WriteTo.File("test.log"); }
            """)
        .RunAsync();
}
