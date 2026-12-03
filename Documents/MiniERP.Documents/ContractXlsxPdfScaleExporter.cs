using MiniERP.Domain;

namespace MiniERP.Documents;

/// <summary>Existing contract entry point, now using shared sales XLSX rendering.</summary>
public static class ContractXlsxPdfScaleExporter
{
    public static void Export(Contract contract, Stream output)
        => Export(contract, DocumentRenderContext.Legacy, output);

    public static void Export(Contract contract, DocumentRenderContext context, Stream output)
        => XlsxPageLayout.Export(SalesXlsxDocument.From(contract), context, output);
}
