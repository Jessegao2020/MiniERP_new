using System.ComponentModel;
using System.Runtime.CompilerServices;
using MiniERP.Domain;

namespace MiniERP.Desktop.ViewModels.Settings;

// A single edit buffer for the list and the details. Domain entities remain
// persistence models and do not need to implement UI notification.
public sealed class BankAccountEditor(CompanyBankAccount account) : INotifyPropertyChanged
{
    public CompanyBankAccount Account { get; } = account;
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Label { get => Account.Label; set => Set(Account.Label, value, v => Account.Label = v); }
    public string Beneficiary { get => Account.Beneficiary; set => Set(Account.Beneficiary, value, v => Account.Beneficiary = v); }
    public string Currency { get => Account.Currency; set => Set(Account.Currency, value, v => Account.Currency = v); }
    public string BankName { get => Account.BankName; set => Set(Account.BankName, value, v => Account.BankName = v); }
    public string BankAddress { get => Account.BankAddress; set => Set(Account.BankAddress, value, v => Account.BankAddress = v); }
    public string AccountNumber { get => Account.AccountNumber; set => Set(Account.AccountNumber, value, v => Account.AccountNumber = v); }
    public string SwiftCode { get => Account.SwiftCode; set => Set(Account.SwiftCode, value, v => Account.SwiftCode = v); }
    public string IntermediaryBank { get => Account.IntermediaryBank; set => Set(Account.IntermediaryBank, value, v => Account.IntermediaryBank = v); }

    public bool IsActive
    {
        get => Account.IsActive;
        set
        {
            if (Account.IsActive == value) return;
            Account.IsActive = value;
            if (!value && Account.IsDefault)
            {
                Account.IsDefault = false;
                Notify(nameof(IsDefault));
            }
            Notify();
            Notify(nameof(StateLabel));
        }
    }

    public bool IsDefault
    {
        get => Account.IsDefault;
        set
        {
            if (value && !IsActive) return;
            if (Account.IsDefault == value) return;
            Account.IsDefault = value;
            Notify();
            Notify(nameof(StateLabel));
        }
    }

    public string StateLabel => !IsActive ? "Inactive" : IsDefault ? "Default" : "Active";

    private void Set(string oldValue, string? newValue, Action<string> apply, [CallerMemberName] string? name = null)
    {
        var value = newValue ?? "";
        if (oldValue == value) return;
        apply(value);
        Notify(name);
    }

    private void Notify([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
