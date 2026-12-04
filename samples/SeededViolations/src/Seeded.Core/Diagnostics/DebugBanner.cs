using Microsoft.Extensions.Hosting;

namespace Seeded.Core.Diagnostics;

// Branches on the environment name, but twelvefactor.json suppresses TF0304 for this folder
// with a reason and an expiry date, so it must not be reported.
public static class DebugBanner
{
    public static string? Text(IHostEnvironment environment) =>
        environment.IsDevelopment() ? "Development build" : null;
}
