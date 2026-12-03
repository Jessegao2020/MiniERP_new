using MiniERP.Domain;

namespace MiniERP.Documents;

public static class SalesDocumentXlsxExporter
{
    public static void ExportQuotation(Quotation quotation, Stream output)
        => ExportQuotation(quotation, DocumentRenderContext.Legacy, output);

    public static void ExportQuotation(Quotation quotation, DocumentRenderContext context, Stream output)
        => XlsxPageLayout.Export(SalesXlsxDocument.From(quotation), context, output);

    public static void ExportInvoice(Invoice invoice, Stream output)
        => ExportInvoice(invoice, DocumentRenderContext.Legacy, output);

    public static void ExportInvoice(Invoice invoice, DocumentRenderContext context, Stream output)
        => XlsxPageLayout.Export(SalesXlsxDocument.From(invoice), context, output);
}
