using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.PackingLists;

public sealed record PackingGoodsRequest(int? ArticleId, decimal Quantity, string? ArticleName = null,
    string? Unit = null, string? Description = null, string? Specification = null, int? ItemId = null);

public sealed record PackingPackageRequest(string CartonNumber, int PackageCount, string? Contents = null,
    decimal LengthCm = 0, decimal WidthCm = 0, decimal HeightCm = 0,
    decimal NetWeightKg = 0, decimal GrossWeightKg = 0, int? PackageId = null);

// Update replaces both collections; IDs must belong to this packing list.
public sealed record PackingListRequest(int CustomerId, int UserId,
    IReadOnlyList<PackingGoodsRequest> Items, IReadOnlyList<PackingPackageRequest> Packages,
    int? ContactId = null, string? Number = null, DateTime? Date = null,
    string? DeliveryTerm = null, string? Remarks = null, string? CustomerPoNumber = null,
    DateTime? CustomerPoDate = null);

public sealed record PackingGoodsDto(int Id, int? ArticleId, string Name, string? Description,
    string? Specification, decimal Quantity, string Unit);
public sealed record PackingPackageDto(int Id, string CartonNumber, int PackageCount, string? Contents,
    decimal LengthCm, decimal WidthCm, decimal HeightCm, decimal NetWeightKg, decimal GrossWeightKg,
    decimal Cbm, decimal TotalCbm, decimal TotalNetWeight, decimal TotalGrossWeight);
public sealed record PackingListSummaryDto(int Id, string Number, int CustomerId, string? CustomerName,
    DateTime Date, decimal TotalQuantity, int TotalCartons, decimal TotalNetWeight, decimal TotalGrossWeight,
    decimal TotalCbm, DocumentSourceType SourceType, int? SourceId, string? SourceNumber);
public sealed record PackingListDetailDto(PackingListSummaryDto Summary, int UserId, string? CustomerAddress,
    string? CustomerContact, string? SalesContact, string? SalesPhone, string? SalesEmail,
    string? DeliveryTerm, string? Remarks, string? CustomerPoNumber, DateTime? CustomerPoDate,
    IReadOnlyList<PackingGoodsDto> Items, IReadOnlyList<PackingPackageDto> Packages);
