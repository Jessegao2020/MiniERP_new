namespace MiniERP.Domain;

/// <summary>Centimeters and kilograms per carton; CBM rounded per carton before multiplication.</summary>
public static class PackingAmounts
{
    public static decimal Cbm(decimal length, decimal width, decimal height)
        => decimal.Round(length * width * height / 1_000_000m, 4, MidpointRounding.AwayFromZero);

    public static decimal Total(decimal perCarton, int count) => perCarton * count;
}
