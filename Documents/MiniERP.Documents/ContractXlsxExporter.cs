using MiniERP.Domain;

namespace MiniERP.Documents;

/// <summary>Compatibility entry point for the base editable contract layout.</summary>
public static class ContractXlsxExporter
{
    public static void Export(Contract contract, Stream output)
        => Export(contract, DocumentRenderContext.Legacy, output);

    public static void Export(Contract contract, DocumentRenderContext context, Stream output)
        => SalesXlsxRenderer.Export(SalesXlsxDocument.From(contract), context, output);
}
