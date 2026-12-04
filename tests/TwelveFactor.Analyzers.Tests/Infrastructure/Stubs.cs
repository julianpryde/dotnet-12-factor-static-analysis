namespace TwelveFactor.Analyzers.Tests.Infrastructure;

/// <summary>
/// Minimal source stand-ins for third-party libraries. The analyzers match symbols by namespace and
/// name, so these behave like the real packages without downloading them.
/// </summary>
public static class Stubs
{
    public const string Serilog = """
        namespace Serilog.Configuration
        {
            public class LoggerSinkConfiguration { }
            public class LoggerAuditSinkConfiguration { }
        }

        namespace Serilog
        {
            public class LoggerConfiguration
            {
                public Serilog.Configuration.LoggerSinkConfiguration WriteTo => new Serilog.Configuration.LoggerSinkConfiguration();
                public Serilog.Configuration.LoggerAuditSinkConfiguration AuditTo => new Serilog.Configuration.LoggerAuditSinkConfiguration();
            }

            public static class FileLoggerConfigurationExtensions
            {
                public static LoggerConfiguration File(this Serilog.Configuration.LoggerSinkConfiguration sinkConfiguration, string path) => null!;
                public static LoggerConfiguration File(this Serilog.Configuration.LoggerAuditSinkConfiguration sinkConfiguration, string path) => null!;
            }

            public static class ConsoleLoggerConfigurationExtensions
            {
                public static LoggerConfiguration Console(this Serilog.Configuration.LoggerSinkConfiguration sinkConfiguration) => null!;
            }
        }
        """;

    public const string NLog = """
        namespace NLog.Targets
        {
            public abstract class Target { }
            public class FileTarget : Target { public FileTarget(string name) { } }
            public class ConsoleTarget : Target { public ConsoleTarget(string name) { } }
        }
        """;

    public const string Log4Net = """
        namespace log4net.Appender
        {
            public abstract class AppenderSkeleton { }
            public class FileAppender : AppenderSkeleton { }
            public class RollingFileAppender : FileAppender { }
            public class ConsoleAppender : AppenderSkeleton { }
        }
        """;

    public const string StackExchangeRedis = """
        namespace StackExchange.Redis
        {
            public sealed class ConnectionMultiplexer
            {
                public static ConnectionMultiplexer Connect(string configuration) => null!;
            }
        }
        """;

    public const string SqlClient = """
        namespace Microsoft.Data.SqlClient
        {
            public sealed class SqlConnection
            {
                public SqlConnection() { }
                public SqlConnection(string connectionString) { }
                public string ConnectionString { get; set; } = "";
            }
        }
        """;

    public const string EntityFrameworkSqlServer = """
        namespace Microsoft.EntityFrameworkCore
        {
            public class DbContextOptionsBuilder { }

            public static class SqlServerDbContextOptionsExtensions
            {
                public static DbContextOptionsBuilder UseSqlServer(this DbContextOptionsBuilder optionsBuilder, string connectionString) => optionsBuilder;
            }
        }
        """;
}
