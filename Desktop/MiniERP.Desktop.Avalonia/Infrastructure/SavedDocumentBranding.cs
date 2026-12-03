using Microsoft.Extensions.DependencyInjection;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Domain;

namespace MiniERP.Desktop.Infrastructure;

internal static class SavedDocumentBranding
{
    public static async Task<SavedDocumentRender> ResolveAsync(DocumentSourceType kind, int id, string? manualBank = null)
    {
        using var scope = App.Services.CreateScope();
        var snapshot = await scope.ServiceProvider.GetRequiredService<ICompanySnapshotReader>().GetAsync(kind, id);
        return SavedDocumentRender.From(snapshot, manualBank);
    }
}
