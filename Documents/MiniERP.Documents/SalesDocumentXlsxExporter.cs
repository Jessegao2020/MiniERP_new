using MiniERP.Domain;

namespace MiniERP.Documents;

public static class SalesDocumentXlsxExporter
{
    public static void ExportQuotation(Quotation quotation, Stream output)
        => XlsxPageLayout.Export(SalesXlsxDocument.From(quotation), output);

    public static void ExportInvoice(Invoice invoice, Stream output)
        => XlsxPageLayout.Export(SalesXlsxDocument.From(invoice), output);
}
