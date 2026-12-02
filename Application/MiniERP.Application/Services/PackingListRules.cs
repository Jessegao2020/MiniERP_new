using MiniERP.Domain;
using System.Globalization;

namespace MiniERP.ApplicationLayer.Services;

public static class PackingListRules
{
    public static string NewNumber(DateTime now, PackingListPolicy policy)
    {
        policy.Validate();
        return policy.NumberPrefix + "-" + now.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture);
    }

    public static PackingList CreateDraft(DateTime now, PackingListPolicy policy)
        => new() { PackingListNumber = NewNumber(now, policy), PackingDate = now, DeliveryTerm = policy.DeliveryTerm };

    public static void ApplyDraftDefaults(PackingList packing, PackingListPolicy policy)
    {
        if (string.IsNullOrWhiteSpace(packing.DeliveryTerm)) packing.DeliveryTerm = policy.DeliveryTerm;
    }

    public static PackingListItem CreateItemSnapshot(Article source) => new()
    {
        SourceArticleId = source.Id,
        ArticleName = !string.IsNullOrWhiteSpace(source.Name_EN) ? source.Name_EN
            : !string.IsNullOrWhiteSpace(source.Name) ? source.Name : $"Article {source.Id}",
        Description = source.Description_EN,
        Specification = !string.IsNullOrWhiteSpace(source.Specs_EN) ? source.Specs_EN : source.Specification,
        Quantity = 1m, Unit = "PCS"
    };

    public static bool TryValidateGoods(string name, decimal? quantity, string unit, out string error)
    {
        if (string.IsNullOrWhiteSpace(name)) error = "Every packing-list item needs an article name.";
        else if (quantity is null || quantity <= 0m) error = $"Quantity for '{name}' must be greater than zero.";
        else if (string.IsNullOrWhiteSpace(unit)) error = $"Unit for '{name}' is required.";
        else { error = string.Empty; return true; }
        return false;
    }

    public static bool TryValidateItem(PackingListItem item, out string error)
        => TryValidateGoods(item.ArticleName, item.Quantity, item.Unit, out error);

    public static bool TryValidatePackage(string carton, int count, decimal length, decimal width, decimal height,
        decimal net, decimal gross, out string error)
    {
        if (string.IsNullOrWhiteSpace(carton)) error = "Every package row needs a carton number or range.";
        else if (count <= 0) error = $"Package count for '{carton}' must be a whole number greater than zero.";
        else if (length < 0 || width < 0 || height < 0 || net < 0 || gross < 0)
            error = $"Dimensions and weights for '{carton}' cannot be negative.";
        else
        {
            try
            {
                _ = PackingAmounts.Total(PackingAmounts.Cbm(length, width, height), count);
                _ = PackingAmounts.Total(net, count);
                _ = PackingAmounts.Total(gross, count);
                error = string.Empty;
                return true;
            }
            catch (OverflowException) { error = "Package volume or weight exceeds the supported range."; }
        }
        return false;
    }

    public static bool TryValidatePackage(PackingPackage p, out string error)
        => TryValidatePackage(p.CartonNumber, p.PackageCount, p.LengthCm, p.WidthCm, p.HeightCm, p.NetWeightKg, p.GrossWeightKg, out error);

    public static bool TryPrepare(PackingList packing, bool requireItems, bool requirePackages,
        Customer? customer, User? user, CustomerContact? contact, DateTime? date, DateTime? poDate,
        IReadOnlyList<PackingListItem> items, IReadOnlyList<PackingPackage> packages,
        out string error, out int invalidItem, out int invalidPackage)
    {
        invalidItem = -1; invalidPackage = -1;
        if (string.IsNullOrWhiteSpace(packing.PackingListNumber)) error = "Packing List number is required.";
        else if (customer is null) error = "Customer is required.";
        else if (user is null) error = "User is required.";
        else if (contact is not null && !customer.Contacts.Any(c => c.Id == contact.Id)) error = "Contact does not belong to the selected customer.";
        else if (date is null || date == default(DateTime)) error = "Packing date is required.";
        else if (requireItems && items.Count == 0) error = "Add at least one item before exporting PDF.";
        else if (requirePackages && packages.Count == 0) error = "Add at least one package/carton row before exporting PDF.";
        else
        {
            for (var index = 0; index < items.Count; index++)
                if (!TryValidateItem(items[index], out error)) { invalidItem = index; return false; }
            for (var index = 0; index < packages.Count; index++)
                if (!TryValidatePackage(packages[index], out error)) { invalidPackage = index; return false; }

        var customerChanged = packing.CustomerId != 0 && packing.CustomerId != customer.Id;
        var userChanged = packing.UserId != 0 && packing.UserId != user.Id;

        packing.PackingListNumber = packing.PackingListNumber.Trim();
        packing.PackingDate = date.Value;
        packing.CustomerPoDate = poDate;

        // Converted packing lists inherit the historical source snapshots. Keep those values
        // unless the user explicitly selects a different customer/contact/user.
        if (customerChanged || string.IsNullOrWhiteSpace(packing.CustomerNameSnapshot))
        {
            packing.CustomerNameSnapshot = customer.Name.Trim();
            packing.CustomerAddressSnapshot = BuildCustomerAddress(customer);
            packing.CustomerContactSnapshot = contact is null ? null : BuildContactName(contact);
        }
        else if (contact is not null)
        {
            var selectedContact = BuildContactName(contact);
            if (string.IsNullOrWhiteSpace(packing.CustomerContactSnapshot) ||
                !string.Equals(selectedContact, packing.CustomerContactSnapshot, StringComparison.OrdinalIgnoreCase))
                packing.CustomerContactSnapshot = selectedContact;
        }

        if (userChanged || string.IsNullOrWhiteSpace(packing.SalesContactNameSnapshot))
        {
            packing.SalesContactNameSnapshot = user.Name.Trim();
            packing.SalesContactPhoneSnapshot = user.Phone;
            packing.SalesContactEmailSnapshot = user.Email;
        }

        packing.CustomerId = customer.Id;
        packing.UserId = user.Id;
        packing.Customer = null;
        packing.User = null;
        packing.Items = items.Select((item, index) => CloneItem(item, index)).ToList();
        packing.Packages = packages.Select((package, index) => ClonePackage(package, index)).ToList();

            error = string.Empty;
            return true;
        }
        return false;
    }

    public static PackingListItem CloneItem(PackingListItem i, int index) => new()
    {
        Id = i.Id, PackingListId = i.PackingListId, SortOrder = index, SourceArticleId = i.SourceArticleId,
        ArticleName = i.ArticleName.Trim(), Description = i.Description, Specification = i.Specification,
        Quantity = i.Quantity, Unit = i.Unit.Trim().ToUpperInvariant(), CreatedAt = i.CreatedAt, CreatedBy = i.CreatedBy,
        LastModifiedAt = i.LastModifiedAt, LastModifiedBy = i.LastModifiedBy
    };

    public static PackingPackage ClonePackage(PackingPackage p, int index) => new()
    {
        Id = p.Id, PackingListId = p.PackingListId, SortOrder = index, CartonNumber = p.CartonNumber.Trim(),
        PackageCount = p.PackageCount, Contents = p.Contents, LengthCm = p.LengthCm, WidthCm = p.WidthCm,
        HeightCm = p.HeightCm, NetWeightKg = p.NetWeightKg, GrossWeightKg = p.GrossWeightKg,
        CreatedAt = p.CreatedAt, CreatedBy = p.CreatedBy, LastModifiedAt = p.LastModifiedAt, LastModifiedBy = p.LastModifiedBy
    };

    private static string BuildCustomerAddress(Customer customer)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(customer.AddressLine1)) lines.Add(customer.AddressLine1.Trim());
        if (!string.IsNullOrWhiteSpace(customer.AddressLine2)) lines.Add(customer.AddressLine2.Trim());
        var cityLine = string.Join(" ", new[] { customer.PostalCode, customer.City, customer.State }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()));
        if (!string.IsNullOrWhiteSpace(cityLine)) lines.Add(cityLine);
        if (!string.IsNullOrWhiteSpace(customer.Country)) lines.Add(customer.Country.Trim());
        return string.Join(Environment.NewLine, lines);
    }
    public static string BuildContactName(CustomerContact contact) => string.IsNullOrWhiteSpace(contact.Title) ? contact.Name.Trim() : $"{contact.Title.Trim()} {contact.Name.Trim()}";

    public static PackingList Clone(PackingList source) => new()
    {
        Id = source.Id,
        PackingListNumber = source.PackingListNumber,
        PackingDate = source.PackingDate,
        CustomerId = source.CustomerId,
        UserId = source.UserId,
        DeliveryTerm = source.DeliveryTerm,
        Remarks = source.Remarks,
        CustomerPoNumber = source.CustomerPoNumber,
        CustomerPoDate = source.CustomerPoDate,
        CustomerNameSnapshot = source.CustomerNameSnapshot,
        CustomerAddressSnapshot = source.CustomerAddressSnapshot,
        CustomerContactSnapshot = source.CustomerContactSnapshot,
        SalesContactNameSnapshot = source.SalesContactNameSnapshot,
        SalesContactPhoneSnapshot = source.SalesContactPhoneSnapshot,
        SalesContactEmailSnapshot = source.SalesContactEmailSnapshot,
        SourceDocumentType = source.SourceDocumentType,
        SourceDocumentId = source.SourceDocumentId,
        SourceDocumentNumber = source.SourceDocumentNumber,
        CreatedBy = source.CreatedBy,
        CreatedAt = source.CreatedAt,
        LastModifiedBy = source.LastModifiedBy,
        LastModifiedAt = source.LastModifiedAt,
        Items = source.Items.Select(i => new PackingListItem
        {
            Id = i.Id, SortOrder = i.SortOrder, SourceArticleId = i.SourceArticleId, ArticleName = i.ArticleName,
            Description = i.Description, Specification = i.Specification, Quantity = i.Quantity, Unit = i.Unit
        }).ToList(),
        Packages = source.Packages.Select(p => new PackingPackage
        {
            Id = p.Id, SortOrder = p.SortOrder, CartonNumber = p.CartonNumber, PackageCount = p.PackageCount,
            Contents = p.Contents, LengthCm = p.LengthCm, WidthCm = p.WidthCm, HeightCm = p.HeightCm,
            NetWeightKg = p.NetWeightKg, GrossWeightKg = p.GrossWeightKg
        }).ToList()
    };


}
