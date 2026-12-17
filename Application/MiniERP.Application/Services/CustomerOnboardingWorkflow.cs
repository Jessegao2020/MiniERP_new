using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MiniERP.ApplicationLayer.Interfaces;
using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.Services;

public sealed record NewCustomerContact(string Name, string? Title = null);
public sealed record NewCustomerRequest(string Name, string? AddressLine1, string? AddressLine2,
    string? City, string? State, string? PostalCode, string? Country, IReadOnlyList<NewCustomerContact> Contacts);

public sealed record CustomerContactDetail(int Id, string Name, string? Title);
public sealed record CustomerDetail(int Id, string Name, string? AddressLine1, string? AddressLine2,
    string? City, string? State, string? PostalCode, string? Country, bool IsActive,
    IReadOnlyList<CustomerContactDetail> Contacts);

public sealed record ContactAdditionPreview(CustomerDetail Customer, NewCustomerContact Contact, string Stamp);

/// <summary>Typed, append-only onboarding for adapters; callers own authorization, review and
/// a shared ERP write transaction encompassing duplicate recheck and persistence.</summary>
public sealed class CustomerOnboardingWorkflow(ICustomerService customers, ICustomerContactWriter contacts)
{
    public async Task<CustomerDetail?> GetAsync(int customerId)
    {
        if (customerId <= 0) throw new ArgumentOutOfRangeException(nameof(customerId));
        var customer = await customers.GetCustomerByIdAsync(customerId);
        return customer is null ? null : Detail(customer);
    }

    public async Task<NewCustomerRequest> PreviewNewAsync(NewCustomerRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Contacts is null || request.Contacts.Count > 20)
            throw new ArgumentException("Provide at most 20 contacts.");
        var normalizedContacts = request.Contacts.Select(NormalizeContact).ToArray();
        if (normalizedContacts.Select(c => Key(c.Name)).Distinct(StringComparer.Ordinal).Count() != normalizedContacts.Length)
            throw new InvalidOperationException("Duplicate contact names in the new customer.");
        var country = Optional(request.Country, 2, "Country")?.ToUpperInvariant();
        if (country is not null && (country.Length != 2 || !country.All(char.IsAsciiLetter)))
            throw new ArgumentException("Use a two-letter country code such as DE, or leave country unspecified.");
        var normalized = new NewCustomerRequest(Required(request.Name, 250, "Company name"),
            Optional(request.AddressLine1, 500, "Address line 1"), Optional(request.AddressLine2, 500, "Address line 2"),
            Optional(request.City, 100, "City"), Optional(request.State, 100, "State"),
            Optional(request.PostalCode, 40, "Postal code"), country, normalizedContacts);
        // Include inactive customers. Do not silently create a second company just
        // because the case-sensitive keyword lookup missed one.
        var matching = (await customers.GetAllCustomersAsync())
            .Where(c => Key(c.Name) == Key(normalized.Name)).Select(c => c.Id).OrderBy(id => id).ToArray();
        if (matching.Length > 0)
            throw new InvalidOperationException($"A customer with this normalized company name already exists (ID(s): {string.Join(", ", matching.Take(20))}). Use get_customer and resolve the identity with the operator.");
        return normalized;
    }

    public async Task<CustomerDetail> CreateAsync(NewCustomerRequest request, string source)
    {
        var normalized = await PreviewNewAsync(request);
        var entity = new Customer
        {
            Name = normalized.Name, AddressLine1 = normalized.AddressLine1, AddressLine2 = normalized.AddressLine2,
            City = normalized.City, State = normalized.State, PostalCode = normalized.PostalCode, Country = normalized.Country,
            CreatedBy = source, LastModifiedBy = source,
            Contacts = normalized.Contacts.Select(c => NewContact(c, source)).ToList()
        };
        await customers.CreateCustomerAsync(entity);
        return Detail(entity);
    }

    public async Task<ContactAdditionPreview> PreviewContactAsync(int customerId, NewCustomerContact contact)
    {
        var detail = await GetAsync(customerId) ?? throw new InvalidOperationException("Customer not found.");
        if (!detail.IsActive)
            throw new InvalidOperationException("Customer is inactive. Resolve it in MiniERP before adding contacts.");
        var normalized = NormalizeContact(contact);
        var matches = detail.Contacts.Where(c => Key(c.Name) == Key(normalized.Name)).Select(c => c.Id).ToArray();
        if (matches.Length > 0)
            throw new InvalidOperationException($"Contact already exists (ID(s): {string.Join(", ", matches.Take(20))}). Use the existing contact or resolve the identity with the operator.");
        return new(detail, normalized, Stamp(detail));
    }

    public async Task<(CustomerDetail Customer, int ContactId)> AddReviewedContactAsync(int customerId,
        NewCustomerContact contact, string expectedStamp, string source)
    {
        var preview = await PreviewContactAsync(customerId, contact);
        if (preview.Stamp != expectedStamp)
            throw new InvalidOperationException("Customer or contacts changed since preview. Preview again.");
        var saved = await contacts.AppendContactAsync(customerId, NewContact(preview.Contact, source));
        // Read the authoritative collection after append. Existing contacts are not rewritten.
        return (await GetAsync(customerId) ?? throw new InvalidOperationException("Customer not found."), saved.Id);
    }

    private static CustomerContact NewContact(NewCustomerContact contact, string source)
        => new() { Name = contact.Name, Title = contact.Title, CreatedBy = source, LastModifiedBy = source };
    private static CustomerDetail Detail(Customer c) => new(c.Id, c.Name, c.AddressLine1, c.AddressLine2,
        c.City, c.State, c.PostalCode, c.Country, c.IsActive,
        c.Contacts.OrderBy(x => x.Id).Select(x => new CustomerContactDetail(x.Id, x.Name, x.Title)).ToArray());
    private static string Stamp(CustomerDetail detail) => Convert.ToHexString(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(detail)));
    private static NewCustomerContact NormalizeContact(NewCustomerContact contact)
    {
        ArgumentNullException.ThrowIfNull(contact);
        return new(Required(contact.Name, 200, "Contact name"), Optional(contact.Title, 100, "Contact title"));
    }

    private static string Required(string? value, int max, string field)
        => Optional(value, max, field) ?? throw new ArgumentException($"{field} is required.");
    private static string? Optional(string? value, int max, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (trimmed.Length > max || trimmed.Any(char.IsControl))
            throw new ArgumentException($"{field} must be at most {max} characters with no control characters.");
        return trimmed;
    }
    // Only comparison keys are normalized; retain the operator-reviewed spelling in documents.
    private static string Key(string value) => string.Join(" ", value.Normalize(NormalizationForm.FormKC)
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
