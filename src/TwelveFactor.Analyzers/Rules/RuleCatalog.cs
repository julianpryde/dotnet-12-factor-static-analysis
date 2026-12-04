namespace TwelveFactor.Analyzers.Rules;

/// <summary>How firmly a finding should be read.</summary>
public enum RuleLevel
{
    /// <summary>The factor states a firm rule and the match is unambiguous.</summary>
    Violation,

    /// <summary>"Should" guidance, or a heuristic match.</summary>
    Advisory,

    /// <summary>The tool can only point a human at something.</summary>
    Review,
}

/// <summary>Where a rule finds its evidence.</summary>
public enum RuleSourceKind
{
    Code,
    Files,
    CodeAndFiles,
}

public sealed class FactorInfo
{
    public FactorInfo(string numeral, int number, string name, string summary)
    {
        Numeral = numeral;
        Number = number;
        Name = name;
        Summary = summary;
    }

    /// <summary>Roman numeral as 12factor.net writes it, or empty for the tool's own rules.</summary>
    public string Numeral { get; }

    public int Number { get; }

    public string Name { get; }

    public string Summary { get; }

    public string DisplayName => Numeral.Length == 0 ? Name : Numeral + " " + Name;
}

public sealed class RuleInfo
{
    public RuleInfo(string id, FactorInfo factor, string title, string description, RuleSourceKind where, RuleLevel level, bool implemented)
    {
        Id = id;
        Factor = factor;
        Title = title;
        Description = description;
        Where = where;
        Level = level;
        Implemented = implemented;
    }

    public string Id { get; }

    public FactorInfo Factor { get; }

    public string Title { get; }

    public string Description { get; }

    public RuleSourceKind Where { get; }

    /// <summary>The level the rule reports at when its preconditions are met.</summary>
    public RuleLevel Level { get; }

    public bool Implemented { get; }

    public string HelpUri => RuleCatalog.HelpUriBase + Id + ".md";
}

/// <summary>
/// Every rule in the plan, implemented or not, so reports can show how much of each factor is covered.
/// The analyzers and the CLI share this one catalog.
/// </summary>
public static class RuleCatalog
{
    public const string HelpUriBase = "https://github.com/julianpryde/dotnet-12-factor-static-analysis/blob/main/docs/rules/";

    public static readonly FactorInfo Tool = new("", 0, "Configuration", "Problems with twelvefactor.json itself.");
    public static readonly FactorInfo Codebase = new("I", 1, "Codebase", "One codebase tracked in revision control, many deploys.");
    public static readonly FactorInfo Dependencies = new("II", 2, "Dependencies", "Explicitly declare and isolate dependencies.");
    public static readonly FactorInfo Config = new("III", 3, "Config", "Store config in the environment.");
    public static readonly FactorInfo BackingServices = new("IV", 4, "Backing services", "Treat backing services as attached resources.");
    public static readonly FactorInfo BuildReleaseRun = new("V", 5, "Build, release, run", "Strictly separate build and run stages.");
    public static readonly FactorInfo Processes = new("VI", 6, "Processes", "Execute the app as one or more stateless processes.");
    public static readonly FactorInfo PortBinding = new("VII", 7, "Port binding", "Export services via port binding.");
    public static readonly FactorInfo Concurrency = new("VIII", 8, "Concurrency", "Scale out via the process model.");
    public static readonly FactorInfo Disposability = new("IX", 9, "Disposability", "Maximize robustness with fast startup and graceful shutdown.");
    public static readonly FactorInfo DevProdParity = new("X", 10, "Dev/prod parity", "Keep development, staging, and production as similar as possible.");
    public static readonly FactorInfo Logs = new("XI", 11, "Logs", "Treat logs as event streams.");
    public static readonly FactorInfo AdminProcesses = new("XII", 12, "Admin processes", "Run admin/management tasks as one-off processes.");

    public static readonly IReadOnlyList<FactorInfo> Factors = new[]
    {
        Codebase, Dependencies, Config, BackingServices, BuildReleaseRun, Processes,
        PortBinding, Concurrency, Disposability, DevProdParity, Logs, AdminProcesses,
    };

    private const RuleSourceKind Code = RuleSourceKind.Code;
    private const RuleSourceKind Files = RuleSourceKind.Files;
    private const RuleSourceKind Both = RuleSourceKind.CodeAndFiles;
    private const RuleLevel V = RuleLevel.Violation;
    private const RuleLevel A = RuleLevel.Advisory;
    private const RuleLevel R = RuleLevel.Review;

    public static readonly IReadOnlyList<RuleInfo> All = new[]
    {
        new RuleInfo("TF0001", Tool, "Invalid twelvefactor.json", "twelvefactor.json could not be read or contains a value the tool does not understand. Parts of the file that could be read are still used.", Files, V, true),
        new RuleInfo("TF0002", Tool, "Expired suppression", "A suppression in twelvefactor.json has passed its expiry date, so the findings it covered are reported again. Review the exception and either fix the code or set a new date.", Files, A, true),

        new RuleInfo("TF0101", Codebase, "Shared code by path", "A ProjectReference or linked Compile item points outside the repository root. Shared code should become a library pulled in by the dependency manager.", Files, V, false),
        new RuleInfo("TF0102", Codebase, "Undeclared extra apps", "More than one Web SDK or OutputType Exe project is not listed under apps in the config.", Files, R, false),

        new RuleInfo("TF0201", Dependencies, "Floating versions", "A PackageReference uses * or a range, with no packages.lock.json or Central Package Management.", Files, A, false),
        new RuleInfo("TF0202", Dependencies, "Assemblies from the machine", "A Reference uses a HintPath outside the repository, or the GAC.", Files, V, false),
        new RuleInfo("TF0203", Dependencies, "Shelling out to system tools", "Process.Start runs a system tool such as ffmpeg, curl or sqlcmd. Such tools should be vendored into the app.", Code, V, false),
        new RuleInfo("TF0204", Dependencies, "Unpinned toolchain", "There is no global.json SDK pin, or CLI tools are installed globally instead of in a dotnet-tools.json manifest.", Files, A, false),
        new RuleInfo("TF0205", Dependencies, "Native libraries", "DllImport or LibraryImport of a library not shipped in the package.", Code, R, false),

        new RuleInfo("TF0301", Config, "Secrets in code", "A string literal in code looks like a credential: a connection string with a password, a known token format, or a high-entropy value passed to a credential parameter. Credentials are config and belong in the environment, not in source.", Code, V, true),
        new RuleInfo("TF0302", Config, "Secrets in checked-in files", "A settings file that is checked in (appsettings*.json, launchSettings.json, local.settings.json) holds a password, key or token. Supply secrets through environment variables or a secret store instead.", Files, V, true),
        new RuleInfo("TF0303", Config, "Per-deploy values as constants", "Hostnames, external URLs, ports and email addresses appear as literals or const fields in core or adapter code.", Code, V, false),
        new RuleInfo("TF0304", Config, "Branching on environment name", "Code outside the roles allowed by environmentChecks calls IsDevelopment, IsProduction, IsStaging or IsEnvironment, compares EnvironmentName, or reads ASPNETCORE_ENVIRONMENT or DOTNET_ENVIRONMENT. Named environments do not scale; express each difference as its own configuration value.", Code, V, true),
        new RuleInfo("TF0305", Config, "Grouped environment files", "appsettings.{Name}.json files hold backing-service locators or feature switches.", Files, A, false),
        new RuleInfo("TF0306", Config, "Build-time config", "#if DEBUG, #if RELEASE or custom DefineConstants change runtime behaviour.", Code, A, false),
        new RuleInfo("TF0307", Config, "Config outside IConfiguration", "ConfigurationManager.AppSettings, reading config files by hand, or a host built without the environment variable provider.", Code, A, false),

        new RuleInfo("TF0401", BackingServices, "Hardcoded locators", "A literal connection string, host or URL is passed to a backing-service client such as SqlConnection, UseSqlServer, ConnectionMultiplexer.Connect, SmtpClient or HttpClient.BaseAddress. A deploy should be able to swap the resource by changing config alone.", Code, V, true),
        new RuleInfo("TF0402", BackingServices, "Local vs third-party branching", "Conditions on localhost, 127.0.0.1 or host names pick a different code path.", Code, V, false),
        new RuleInfo("TF0403", BackingServices, "Vendor SDK in core", "Core code references vendor SDK types instead of the abstraction listed in coreMayUse.", Code, V, false),
        new RuleInfo("TF0404", BackingServices, "Local disk as a store", "File and Directory writes in core keep data that outlives the request.", Code, A, false),

        new RuleInfo("TF0501", BuildReleaseRun, "Code changes at runtime", "CSharpScript.EvaluateAsync, runtime Roslyn compilation, loading downloaded assemblies, or NuGet restore at startup.", Code, V, false),
        new RuleInfo("TF0502", BuildReleaseRun, "Runtime asset compilation", "AddRazorRuntimeCompilation or SPA dev-server middleware is reachable outside the host's dev path.", Code, A, false),
        new RuleInfo("TF0503", BuildReleaseRun, "Writes into the app folder", "File writes under AppContext.BaseDirectory, ContentRootPath or WebRootPath.", Code, V, false),
        new RuleInfo("TF0504", BuildReleaseRun, "Mutable image tags", "A Dockerfile FROM or compose image uses :latest or no tag.", Files, A, false),

        new RuleInfo("TF0601", Processes, "Cross-request static state", "Mutable static fields, or singletons holding collections written from request code.", Code, A, false),
        new RuleInfo("TF0602", Processes, "In-memory sessions", "AddSession with AddDistributedMemoryCache and no distributed cache in non-dev paths.", Code, V, false),
        new RuleInfo("TF0603", Processes, "Uploads and files kept locally", "IFormFile.CopyTo a FileStream, or file writes outside the temp folder.", Code, A, false),
        new RuleInfo("TF0604", Processes, "Sticky sessions", "Session affinity is enabled, or SignalR has no backplane while more than one web instance is declared.", Files, V, false),
        new RuleInfo("TF0605", Processes, "Data Protection keys not shared", "ASP.NET Core Data Protection is used without PersistKeysTo*, so each instance generates its own key ring and cookies, antiforgery tokens and protected payloads from one process fail in another. This is sticky state in disguise.", Code, V, true),
        new RuleInfo("TF0606", Processes, "Every instance runs the schedule", "Timers or BackgroundService scheduled work in the web process with no distributed lock or separate worker.", Code, R, false),

        new RuleInfo("TF0701", PortBinding, "Hardcoded listen address", "UseUrls, Kestrel Listen, ListenLocalhost, ListenAnyIP, WebApplication.Run or Urls.Add with a literal port or host. Take the address from ASPNETCORE_URLS, ASPNETCORE_HTTP_PORTS or a PORT variable so the platform can assign it.", Code, V, true),
        new RuleInfo("TF0702", PortBinding, "Loopback only", "Binding to localhost or 127.0.0.1 in code paths that run in containers.", Code, A, false),
        new RuleInfo("TF0703", PortBinding, "Injected web server", "In-process IIS hosting, UseIIS or HttpSys.", Files, A, false),
        new RuleInfo("TF0704", PortBinding, "Co-located IPC", "Named pipes, named memory-mapped files, named mutexes, drop folders, MSMQ or COM, unless listed under ipc.allowed.", Code, A, false),

        new RuleInfo("TF0801", Concurrency, "PID files and daemonizing", "The app writes its process ID to a file, uses a *.pid path, relaunches itself detached, or calls fork, setsid or daemon. Twelve-factor processes never daemonize or write PID files; a process manager owns their lifecycle.", Code, V, true),
        new RuleInfo("TF0802", Concurrency, "Self-supervision", "Catch-all restart loops or watchdog code that respawns the app.", Code, A, false),
        new RuleInfo("TF0803", Concurrency, "One process does everything", "Heavy BackgroundService registrations in the web process when no worker type is declared.", Code, R, false),
        new RuleInfo("TF0804", Concurrency, "Unbounded per-request work", "Task.Run, new Thread, ThreadPool.QueueUserWorkItem or uncapped Parallel.ForEach inside request handlers.", Code, A, false),

        new RuleInfo("TF0901", Disposability, "Ignoring the stop signal", "BackgroundService loops that never read stoppingToken.", Code, V, false),
        new RuleInfo("TF0902", Disposability, "Exit from library code", "Environment.Exit or Environment.FailFast outside the host role.", Code, A, false),
        new RuleInfo("TF0903", Disposability, "Ack before work", "Messages are acknowledged before the handler finishes, so sudden death loses jobs.", Code, V, false),
        new RuleInfo("TF0904", Disposability, "Locks without a lease", "Locks held outside the process with no expiry: Redis keys, lock files, flag columns, session-owned SQL app locks.", Code, A, false),
        new RuleInfo("TF0905", Disposability, "Slow startup", "Blocking calls, cache warm-up or migrations before app.Run.", Code, R, false),

        new RuleInfo("TF1001", DevProdParity, "Provider switch by environment", "One provider in one branch of an environment check and a different provider in the other.", Code, V, false),
        new RuleInfo("TF1002", DevProdParity, "Dev-only providers shipped", "EF Core InMemory or Sqlite packages referenced by a deployable project.", Files, A, false),
        new RuleInfo("TF1003", DevProdParity, "Version drift", "Compose or Aspire images whose type or version differs from backingServices.version.", Files, V, false),
        new RuleInfo("TF1004", DevProdParity, "Dev config points elsewhere", "appsettings.Development.json points at a different kind of service than production.", Files, V, false),

        new RuleInfo("TF1101", Logs, "File log sinks", "The app writes or routes its own log files: Serilog File sinks, NLog file targets, log4net file appenders, the Windows Event Log or file trace listeners, in code or in logging config files. A twelve-factor app writes its event stream, unbuffered, to stdout and leaves routing and storage to the environment.", Both, V, true),
        new RuleInfo("TF1102", Logs, "Log rotation and cleanup", "Code that deletes, compresses or rolls log files.", Code, V, false),
        new RuleInfo("TF1103", Logs, "Routing inside the app", "Sinks that ship to Seq, Elastic or vendor endpoints, unless listed in logging.allowedExporters.", Both, A, false),
        new RuleInfo("TF1104", Logs, "Buffered console", "Async or buffered console sinks, or Console.SetOut with AutoFlush off.", Code, A, false),

        new RuleInfo("TF1201", AdminProcesses, "Admin code with its own config", "Admin projects that build configuration without environment variables, or pin different package versions from the app.", Both, A, false),
        new RuleInfo("TF1202", AdminProcesses, "Loose scripts with credentials", "*.ps1, *.sh or *.sql files with literal connection strings or server names.", Files, V, false),
        new RuleInfo("TF1203", AdminProcesses, "Migrations at web startup", "Database.Migrate or EnsureCreated in the web host.", Code, A, false),
    };

    private static readonly Dictionary<string, RuleInfo> ById = All.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);

    public static RuleInfo? Find(string id) => ById.TryGetValue(id, out var rule) ? rule : null;

    public static RuleInfo Get(string id) => ById[id];
}
