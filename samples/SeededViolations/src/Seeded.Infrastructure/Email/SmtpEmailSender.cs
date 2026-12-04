using System.Net.Mail;
using Microsoft.Extensions.Configuration;

namespace Seeded.Infrastructure.Email;

public sealed class SmtpEmailSender(IConfiguration configuration)
{
    // Compliant: the SMTP host is attached through configuration.
    public SmtpClient CreateClient() => new(configuration["Smtp:Host"]);

    // Non-compliant: the backing service is hardcoded.
    public SmtpClient CreateFallbackClient() => new("smtp.seeded.example", 25); // SEED: TF0401
}
