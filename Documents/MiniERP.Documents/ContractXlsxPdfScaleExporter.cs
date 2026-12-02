using MiniERP.Domain;

namespace MiniERP.Documents;

/// <summary>Existing contract entry point, now using shared sales XLSX rendering.</summary>
public static class ContractXlsxPdfScaleExporter
{
    public static void Export(Contract contract, Stream output)
        => XlsxPageLayout.Export(SalesXlsxDocument.From(contract), output);
}
