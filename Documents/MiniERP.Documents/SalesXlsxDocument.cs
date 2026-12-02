using MiniERP.Domain;

namespace MiniERP.Documents;

internal sealed record SalesXlsxLine(string ArticleName, string? Description,
    decimal Quantity, string Unit, decimal UnitPrice, decimal DiscountPercent);

internal sealed record XlsxMeta(string LeftLabel, string LeftValue, string RightLabel, string RightValue);

/// <summary>Read-only print snapshot, independent of document persistence.</summary>
internal sealed record SalesXlsxDocument(string Title, string Number, string Currency,
    string? CustomerName, string? CustomerContact, string? CustomerAddress,
    IReadOnlyList<XlsxMeta> Metadata, IReadOnlyList<SalesXlsxLine> Items,
    IReadOnlyList<string> Terms, bool HasSignatures)
{
    private static string Value(string? value) => value ?? string.Empty;
    private static string Date(DateTime? date) => date?.ToString("MM.dd.yyyy") ?? string.Empty;

    private static IReadOnlyList<string> Notes(params (string Label, string? Value)[] fields)
        => fields.Where(f => !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => string.IsNullOrEmpty(f.Label) ? f.Value!.Trim() : $"{f.Label}: {f.Value}").ToArray();

    public static SalesXlsxDocument From(Contract c) => new(
        "Sales Contract", c.ContractNumber, c.Currency, c.CustomerNameSnapshot, c.CustomerContactSnapshot, c.CustomerAddressSnapshot,
        new XlsxMeta[]
        {
            new("Contract No.", c.ContractNumber, "Date", Date(c.ContractDate)),
            new("Customer PO", Value(c.CustomerPoNumber), "PO Date", Date(c.CustomerPoDate)),
            new("Payment Term", Value(c.PaymentTerm), "Delivery Term", Value(c.DeliveryTerm)),
            new("Lead Time", Value(c.LeadTime), "Contact", Value(c.SalesContactNameSnapshot)),
            new("Phone", Value(c.SalesContactPhoneSnapshot), "Email", Value(c.SalesContactEmailSnapshot))
        },
        c.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i =>
            new SalesXlsxLine(i.ArticleName, i.Description, i.Quantity, i.Unit, i.UnitPrice, i.DiscountPercent)).ToArray(),
        Notes(("Payment Term", c.PaymentTerm), ("Delivery Term", c.DeliveryTerm), ("Lead Time", c.LeadTime),
            ("Bank Information", c.BankInformation), ("Remarks", c.Remarks), ("", c.TermsAndConditions)), true);

    public static SalesXlsxDocument From(Quotation q) => new(
        "Quotation", q.QuotationNumber, q.Currency, q.CustomerNameSnapshot, q.CustomerContactSnapshot, q.CustomerAddressSnapshot,
        new XlsxMeta[]
        {
            new("Quotation No.", q.QuotationNumber, "Date", Date(q.QuotationDate)),
            new("Valid Until", Date(q.ValidUntil), "Contact", Value(q.SalesContactNameSnapshot)),
            new("Payment Term", Value(q.PaymentTerm), "Delivery Term", Value(q.DeliveryTerm)),
            new("Lead Time", Value(q.LeadTime), "Phone", Value(q.SalesContactPhoneSnapshot)),
            new("Email", Value(q.SalesContactEmailSnapshot), "", "")
        },
        q.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i =>
            new SalesXlsxLine(i.ArticleName, i.Description, i.Quantity, i.Unit, i.UnitPrice, i.DiscountPercent)).ToArray(),
        Notes(("Remarks", q.Remarks)), false);

    public static SalesXlsxDocument From(Invoice i) => new(
        i.DocumentTitle, i.InvoiceNumber, i.Currency, i.CustomerNameSnapshot, i.CustomerContactSnapshot, i.CustomerAddressSnapshot,
        new XlsxMeta[]
        {
            new("Invoice No.", i.InvoiceNumber, "Date", Date(i.InvoiceDate)),
            new("Customer PO", Value(i.CustomerPoNumber), "PO Date", Date(i.CustomerPoDate)),
            new("Payment Term", Value(i.PaymentTerm), "Delivery Term", Value(i.DeliveryTerm)),
            new("Due Date", Date(i.DueDate), "Contact", Value(i.SalesContactNameSnapshot)),
            new("Phone", Value(i.SalesContactPhoneSnapshot), "Email", Value(i.SalesContactEmailSnapshot))
        },
        i.Items.OrderBy(l => l.SortOrder).ThenBy(l => l.Id).Select(l =>
            new SalesXlsxLine(l.ArticleName, l.Description, l.Quantity, l.Unit, l.UnitPrice, l.DiscountPercent)).ToArray(),
        Notes(("Bank Information", i.BankInformation), ("Remarks", i.Remarks)), false);
}
