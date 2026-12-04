using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Seeded.Core.Pricing;

public sealed class PricingOptions
{
    public decimal TrialDiscount { get; set; }
}

public sealed class PricingService(IHostEnvironment environment, IOptions<PricingOptions> options)
{
    public decimal Discount(bool isTrial)
    {
        // Compliant: the discount is a configuration value.
        decimal discount = isTrial ? options.Value.TrialDiscount : 0m;

        // Non-compliant: business logic that depends on which environment it runs in.
        if (environment.IsProduction()) // SEED: TF0304
        {
            discount = Math.Min(discount, 0.2m);
        }

        return discount;
    }
}
