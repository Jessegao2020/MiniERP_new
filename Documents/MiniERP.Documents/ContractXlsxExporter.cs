using MiniERP.Domain;

namespace MiniERP.Documents;

/// <summary>Compatibility entry point for the base editable contract layout.</summary>
public static class ContractXlsxExporter
{
    public static void Export(Contract contract, Stream output)
        => SalesXlsxRenderer.Export(SalesXlsxDocument.From(contract), output);
}
