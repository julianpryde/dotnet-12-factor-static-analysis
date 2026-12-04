using TwelveFactor.Analyzers.Files;

namespace TwelveFactor.Analyzers.Tests.Core;

public class SecretDetectorTests
{
    [Theory]
    [InlineData("Server=db;User Id=sa;Password=Hunter2!x", "contains a 'Password' value")]
    [InlineData("DefaultEndpointsProtocol=https;AccountName=x;AccountKey=abcDEF123+/xyz==;EndpointSuffix=core.windows.net", "contains a 'AccountKey' value")]
    [InlineData("Endpoint=sb://bus.servicebus.windows.net/;SharedAccessKeyName=root;SharedAccessKey=Zm9vYmFyYmF6", "contains a 'SharedAccessKey' value")]
    [InlineData("postgres://app:s3cret@db.internal:5432/app", "embeds a password in a URL")]
    public void Describes_secrets(string value, string reason) => Assert.Equal(reason, SecretDetector.DescribeSecret(value));

    [Theory]
    [InlineData("Server=db;Password=")]
    [InlineData("Server=db;Password={0}")]
    [InlineData("Server=db;Password=%DB_PASSWORD%")]
    [InlineData("Server=db;Password=********")]
    [InlineData("Server=db;Password=#{DbPassword}#")]
    [InlineData("Server=db;Password=your_password_here")]
    [InlineData("Server=db;Integrated Security=true")]
    [InlineData("https://user@example.com/path")]
    [InlineData("http://localhost:5000")]
    public void Ignores_non_secrets(string value) => Assert.Null(SecretDetector.DescribeSecret(value));

    [Fact]
    public void Ignores_published_aws_example_key()
    {
        string example = "AKIA" + "IOSFODNN7" + "EXAMPLE";
        Assert.Null(SecretDetector.DescribeSecret(example));
    }

    [Theory]
    [InlineData("Password", true, true)]
    [InlineData("DbPassword", true, true)]
    [InlineData("ConnectionStrings__AdminPwd", true, true)]
    [InlineData("Stripe:SecretKey", true, false)]
    [InlineData("STRIPE_API_KEY", true, false)]
    [InlineData("GitHubToken", true, false)]
    [InlineData("PasswordLabel", false, false)]
    [InlineData("ApiKeyHeaderName", false, false)]
    [InlineData("TokenEndpoint", false, false)]
    [InlineData("CacheKey", false, false)]
    public void Recognises_credential_names(string name, bool isCredential, bool passwordLike)
    {
        Assert.Equal(isCredential, SecretDetector.IsCredentialName(name, out bool actualPasswordLike));
        Assert.Equal(passwordLike, actualPasswordLike);
    }

    [Theory]
    [InlineData("q8Zr2LmP0xVb7NcT4kWe", false, true)]
    [InlineData("short", false, false)]
    [InlineData("aaaaaaaaaaaaaaaaaaaa", false, false)]
    [InlineData("Stripe:SecretKey", false, false)]
    [InlineData("STRIPE_SECRET_KEY", false, false)]
    [InlineData("hunter22", true, true)]
    [InlineData("two words", true, false)]
    [InlineData("<from-key-vault>", true, false)]
    [InlineData("@Microsoft.KeyVault(SecretUri=https://kv.vault.azure.net/secrets/x)", false, false)]
    public void Judges_values(string value, bool passwordLike, bool expected) =>
        Assert.Equal(expected, SecretDetector.LooksLikeCredentialValue(value, passwordLike));
}

public class FileScannerTests
{
    [Fact]
    public void Secret_scanner_reports_key_path_and_span()
    {
        const string text = """{ "Payments": { "ClientSecret": "q8Zr2LmP0xVb7NcT4kWe" } }""";
        var finding = Assert.Single(SecretFileScanner.Scan("/repo/appsettings.json", text));
        Assert.Equal("TF0302", finding.RuleId);
        Assert.Equal("Payments:ClientSecret", finding.MessageArguments[0]);
        Assert.Equal("\"q8Zr2LmP0xVb7NcT4kWe\"", text.Substring(finding.Start, finding.Length));
    }

    [Fact]
    public void Secret_scanner_only_reads_settings_files() =>
        Assert.Empty(SecretFileScanner.Scan("/repo/package.json", """{ "password": "Hunter2!x" }"""));

    [Fact]
    public void Secret_scanner_tolerates_invalid_json() =>
        Assert.Empty(SecretFileScanner.Scan("/repo/appsettings.json", "{ not json"));

    [Fact]
    public void Logging_scanner_finds_nested_serilog_async_file_sink()
    {
        const string text = """
            { "Serilog": { "WriteTo": [ { "Name": "Async", "Args": { "configure": [ { "Name": "File", "Args": { "path": "a.log" } } ] } } ] } }
            """;
        var finding = Assert.Single(LoggingConfigScanner.Scan("/repo/appsettings.Production.json", text));
        Assert.Equal("The Serilog 'File' sink writes log files", finding.MessageArguments[0]);
    }

    [Fact]
    public void Logging_scanner_finds_nlog_section_in_appsettings()
    {
        const string text = """{ "NLog": { "targets": { "logfile": { "type": "File", "fileName": "a.log" }, "console": { "type": "Console" } } } }""";
        Assert.Single(LoggingConfigScanner.Scan("/repo/appsettings.json", text));
    }

    [Fact]
    public void Logging_scanner_tolerates_invalid_xml() =>
        Assert.Empty(LoggingConfigScanner.Scan("/repo/nlog.config", "<nlog><targets>"));
}
