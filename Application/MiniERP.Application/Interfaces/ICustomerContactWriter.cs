using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.Interfaces;

/// <summary>Append only; unlike updating a customer, never replaces its contact collection.</summary>
public interface ICustomerContactWriter
{
    Task<CustomerContact> AppendContactAsync(int customerId, CustomerContact contact);
}
