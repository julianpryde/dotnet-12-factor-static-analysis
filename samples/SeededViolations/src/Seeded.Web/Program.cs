using Seeded.Core.Pricing;
using Seeded.Infrastructure.Email;
using Seeded.Web.Hosting;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .WriteTo.File("logs/seeded.log") // SEED: TF1101
    .CreateLogger();

builder.WebHost.UseUrls("http://0.0.0.0:5080"); // SEED: TF0701

builder.Services.Configure<PricingOptions>(builder.Configuration.GetSection("Pricing"));
builder.Services.AddSingleton<PricingService>();
builder.Services.AddSingleton<SmtpEmailSender>();
builder.Services.AddDataProtection(); // SEED: TF0605

var app = builder.Build();

// Compliant: environment checks are allowed in the host (environmentChecks.allowedIn).
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}

PidFile.Write();

app.MapGet("/price", (PricingService pricing, bool trial) => pricing.Discount(trial));
app.Run();
