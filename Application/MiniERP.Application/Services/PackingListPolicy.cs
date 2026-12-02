namespace MiniERP.ApplicationLayer.Services;

public sealed record PackingListPolicy
{
    public string NumberPrefix { get; init; } = "PL";
    public string DeliveryTerm { get; init; } = "FCA Baoding";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(NumberPrefix) || NumberPrefix.Length > 20 || !NumberPrefix.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException("Packing list prefix must contain 1-20 ASCII letters or digits.");
    }
}
