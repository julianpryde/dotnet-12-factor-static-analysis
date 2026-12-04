namespace Seeded.Core.Payments;

public sealed class PaymentGateway
{
    // Non-compliant: a credential in source code.
    private const string ApiKey = "Xq7Lm2Pv9Rt4Zc8Wb1Nd"; // SEED: TF0301

    // Compliant: names of things, not secrets.
    public const string ApiKeyHeaderName = "X-Api-Key";
    public const string ApiKeyConfigKey = "Payments:ApiKey";

    public string Authorize(decimal amount) => $"{ApiKeyHeaderName}: {ApiKey.Length} chars, amount {amount}";
}
