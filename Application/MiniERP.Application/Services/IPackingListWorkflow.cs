using MiniERP.ApplicationLayer.PackingLists;
using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.Services;

public interface IPackingListWorkflow
{
    Task<PackingListDetailDto> CreateAsync(PackingListRequest request);
    Task<PackingListDetailDto> UpdateAsync(int id, PackingListRequest request);
    Task<PackingListDetailDto> ConvertAsync(DocumentSourceType sourceType, int sourceId);
    Task<PackingListDetailDto?> GetDetailAsync(int id);
    Task<IReadOnlyList<PackingListSummaryDto>> GetHistoryAsync(int customerId);
    Task DeleteAsync(int id);
    // Trusted desktop adapter, not a remote contract.
    Task<string?> SavePreparedAsync(PackingList packing, bool isNew, int? contactId = null);
}
