using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Domain;
using MiniERP.Desktop.Infrastructure;

namespace MiniERP.Desktop.ViewModels.PackingLists;

public sealed class PackingListEditorViewModel : INotifyPropertyChanged
{
    private Customer? _selectedCustomer;
    private CustomerContact? _selectedCustomerContact;
    private User? _selectedUser;
    private Article? _selectedArticle;
    private PackingListItemRowViewModel? _selectedItem;
    private PackingPackageRowViewModel? _selectedPackage;
    private DateTimeOffset? _packingDate;
    private DateTimeOffset? _customerPoDate;
    private string _status = string.Empty;

    public PackingList PackingList { get; }
    public bool IsNew { get; private set; }
    public ObservableCollection<Customer> Customers { get; } = new();
    public ObservableCollection<CustomerContact> CustomerContacts { get; } = new();
    public ObservableCollection<User> Users { get; } = new();
    public ObservableCollection<Article> Articles { get; } = new();
    public ObservableCollection<PackingListItemRowViewModel> Items { get; } = new();
    public IReadOnlyList<string> DeliveryTermOptions { get; } = new[] { "FCA Baoding", "CFR", "CPT" };
    public ObservableCollection<PackingPackageRowViewModel> Packages { get; } = new();

    public string SourceText => PackingList.SourceDocumentType == DocumentSourceType.None
        ? "Created manually"
        : $"Created from {PackingList.SourceDocumentType}: {PackingList.SourceDocumentNumber}";

    public decimal TotalQuantity => Items.Sum(i => i.Quantity);
    public int TotalCartons => Packages.Sum(p => p.PackageCount);
    public decimal TotalNetWeight => Packages.Sum(p => p.TotalNetWeight);
    public decimal TotalGrossWeight => Packages.Sum(p => p.TotalGrossWeight);
    public decimal TotalCbm => Packages.Sum(p => p.TotalCbm);
    public string TotalsText => $"Qty {TotalQuantity:0.####}  |  Cartons {TotalCartons}  |  N.W. {TotalNetWeight:0.###} kg  |  G.W. {TotalGrossWeight:0.###} kg  |  {TotalCbm:0.####} CBM";

    public Customer? SelectedCustomer
    {
        get => _selectedCustomer;
        set { if (ReferenceEquals(_selectedCustomer, value)) return; _selectedCustomer = value; OnPropertyChanged(); RefreshCustomerContacts(); }
    }
    public CustomerContact? SelectedCustomerContact { get => _selectedCustomerContact; set { if (ReferenceEquals(_selectedCustomerContact, value)) return; _selectedCustomerContact = value; OnPropertyChanged(); } }
    public User? SelectedUser { get => _selectedUser; set { if (ReferenceEquals(_selectedUser, value)) return; _selectedUser = value; OnPropertyChanged(); } }
    public Article? SelectedArticle { get => _selectedArticle; set { if (ReferenceEquals(_selectedArticle, value)) return; _selectedArticle = value; OnPropertyChanged(); } }
    public PackingListItemRowViewModel? SelectedItem { get => _selectedItem; set { if (ReferenceEquals(_selectedItem, value)) return; _selectedItem = value; OnPropertyChanged(); } }
    public PackingPackageRowViewModel? SelectedPackage { get => _selectedPackage; set { if (ReferenceEquals(_selectedPackage, value)) return; _selectedPackage = value; OnPropertyChanged(); } }
    public DateTimeOffset? PackingDate { get => _packingDate; set { if (_packingDate == value) return; _packingDate = value; OnPropertyChanged(); } }
    public DateTimeOffset? CustomerPoDate { get => _customerPoDate; set { if (_customerPoDate == value) return; _customerPoDate = value; OnPropertyChanged(); } }

    public string Status
    {
        get => _status;
        private set { if (_status == value) { OnPropertyChanged(); return; } _status = value; OnPropertyChanged(); }
    }

    public PackingListEditorViewModel(PackingList? source)
    {
        IsNew = source is null || source.Id == 0;
        var policy = App.Services.GetRequiredService<AppSettingsService>().GetPackingListPolicy();
        PackingList = source is null ? PackingListRules.CreateDraft(DateTime.Now, policy) : PackingListRules.Clone(source);
        if (IsNew) PackingListRules.ApplyDraftDefaults(PackingList, policy);

        PackingDate = new DateTimeOffset(PackingList.PackingDate);
        CustomerPoDate = PackingList.CustomerPoDate is null ? null : new DateTimeOffset(PackingList.CustomerPoDate.Value);
        foreach (var item in PackingList.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id)) AddItemRow(new PackingListItemRowViewModel(item));
        foreach (var package in PackingList.Packages.OrderBy(p => p.SortOrder).ThenBy(p => p.Id)) AddPackageRow(new PackingPackageRowViewModel(package));
    }

    public async Task LoadLookupsAsync()
    {
        try
        {
            using var scope = App.Services.CreateScope();
            var customerService = scope.ServiceProvider.GetRequiredService<ICustomerService>();
            var userService = scope.ServiceProvider.GetRequiredService<IUserService>();
            var articleService = scope.ServiceProvider.GetRequiredService<IArticleService>();

            var customers = await customerService.GetAllCustomersAsync();
            var users = await userService.GetAllUsersAsync();
            var articles = await articleService.GetAllArticlesAsync();

            Customers.Clear();
            foreach (var customer in customers
                         .Where(c => c.IsActive || c.Id == PackingList.CustomerId)
                         .OrderBy(c => c.Name))
                Customers.Add(customer);

            Users.Clear(); foreach (var u in users.OrderBy(u => u.Name)) Users.Add(u);
            Articles.Clear(); foreach (var a in articles.OrderBy(a => a.Name)) Articles.Add(a);

            SelectedCustomer = Customers.FirstOrDefault(c => c.Id == PackingList.CustomerId);
            SelectedUser = Users.FirstOrDefault(u => u.Id == PackingList.UserId);
            if (IsNew && PackingList.SourceDocumentType == DocumentSourceType.None && SelectedCustomer is null && Customers.Count == 1) SelectedCustomer = Customers[0];
            if (IsNew && PackingList.SourceDocumentType == DocumentSourceType.None && SelectedUser is null && Users.Count == 1) SelectedUser = Users[0];
            Status = "Ready.";
        }
        catch (Exception ex) { Status = $"Load failed: {ex.Message}"; }
    }

    public void AddSelectedArticle()
    {
        if (SelectedArticle is null) { Status = "Select an Article first."; return; }
        var row = new PackingListItemRowViewModel(SelectedArticle);
        AddItemRow(row);
        SelectedItem = row;
        Status = $"Added '{row.ArticleName}'.";
    }

    public void AddGoodsPosition(PackingListItemRowViewModel row)
    {
        AddItemRow(row);
        SelectedItem = row;
        Status = $"Goods '{row.ArticleName}' added. Save to persist the change.";
    }

    public void RemoveGoodsPosition(PackingListItemRowViewModel row)
    {
        row.PropertyChanged -= Row_PropertyChanged;
        Items.Remove(row);
        if (ReferenceEquals(SelectedItem, row))
            SelectedItem = null;
        NotifyTotals();
    }

    public void RemoveSelectedItem()
    {
        if (SelectedItem is null) { Status = "Select a packing-list item first."; return; }
        RemoveGoodsPosition(SelectedItem);
    }

    public void AddPackagePosition(PackingPackageRowViewModel row)
    {
        AddPackageRow(row);
        SelectedPackage = row;
        Status = "Package row added.";
    }

    public void RemovePackagePosition(PackingPackageRowViewModel row)
    {
        row.PropertyChanged -= Row_PropertyChanged;
        Packages.Remove(row);
        if (ReferenceEquals(SelectedPackage, row))
            SelectedPackage = null;
        NotifyTotals();
    }

    public void AddPackage() => AddPackagePosition(new PackingPackageRowViewModel());

    public void RemoveSelectedPackage()
    {
        if (SelectedPackage is null) { Status = "Select a package row first."; return; }
        RemovePackagePosition(SelectedPackage);
    }

    public bool TryPrepareForExport() => TryPrepareDocument(requireItems: true, requirePackages: true);

    public async Task<bool> SaveAsync()
    {
        if (!TryPrepareDocument(requireItems: false, requirePackages: false)) return false;
        try
        {
            using var scope = App.Services.CreateScope();
            var workflow = scope.ServiceProvider.GetRequiredService<IPackingListWorkflow>();
            var error = await workflow.SavePreparedAsync(PackingList, IsNew, SelectedCustomerContact?.Id);
            if (error is not null) { Status = error; return false; }
            IsNew = false;
            var goods = PackingList.Items.OrderBy(i => i.SortOrder).ToList();
            var packages = PackingList.Packages.OrderBy(i => i.SortOrder).ToList();
            for (var index = 0; index < Items.Count; index++) Items[index].AcceptSavedIdentity(goods[index].Id);
            for (var index = 0; index < Packages.Count; index++) Packages[index].AcceptSavedIdentity(packages[index].Id);
            Status = "Saved.";
            return true;
        }
        catch (Exception ex) { Status = $"Save failed: {ex.Message}"; return false; }
    }

    public async Task<bool> DeleteAsync()
    {
        if (IsNew || PackingList.Id == 0) return true;
        try
        {
            using var scope = App.Services.CreateScope();
            var workflow = scope.ServiceProvider.GetRequiredService<IPackingListWorkflow>();
            await workflow.DeleteAsync(PackingList.Id);
            Status = "Deleted.";
            return true;
        }
        catch (Exception ex) { Status = $"Delete failed: {ex.Message}"; return false; }
    }

    public void SetStatusMessage(string message) => Status = message;

    private bool TryPrepareDocument(bool requireItems, bool requirePackages)
    {
        if (PackingListRules.TryPrepare(PackingList, requireItems, requirePackages, SelectedCustomer, SelectedUser,
            SelectedCustomerContact, PackingDate?.DateTime, CustomerPoDate?.DateTime,
            Items.Select((item, index) => item.ToEntity(index)).ToList(),
            Packages.Select((package, index) => package.ToEntity(index)).ToList(),
            out var error, out var invalidItem, out var invalidPackage))
            return true;
        if (invalidItem >= 0) SelectedItem = Items[invalidItem];
        if (invalidPackage >= 0) SelectedPackage = Packages[invalidPackage];
        Status = error;
        return false;
    }

    private void RefreshCustomerContacts()
    {
        CustomerContacts.Clear(); SelectedCustomerContact = null;
        if (SelectedCustomer is null) return;
        foreach (var c in SelectedCustomer.Contacts.OrderBy(c => c.Name)) CustomerContacts.Add(c);
        if (SelectedCustomer.Id == PackingList.CustomerId && !string.IsNullOrWhiteSpace(PackingList.CustomerContactSnapshot))
            SelectedCustomerContact = CustomerContacts.FirstOrDefault(c => string.Equals(PackingListRules.BuildContactName(c), PackingList.CustomerContactSnapshot, StringComparison.OrdinalIgnoreCase));
        if (IsNew && PackingList.SourceDocumentType == DocumentSourceType.None && SelectedCustomerContact is null && CustomerContacts.Count == 1)
            SelectedCustomerContact = CustomerContacts[0];
    }

    private void AddItemRow(PackingListItemRowViewModel row) { row.PropertyChanged += Row_PropertyChanged; Items.Add(row); NotifyTotals(); }
    private void AddPackageRow(PackingPackageRowViewModel row) { row.PropertyChanged += Row_PropertyChanged; Packages.Add(row); NotifyTotals(); }
    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e) => NotifyTotals();
    private void NotifyTotals()
    {
        OnPropertyChanged(nameof(TotalQuantity)); OnPropertyChanged(nameof(TotalCartons)); OnPropertyChanged(nameof(TotalNetWeight));
        OnPropertyChanged(nameof(TotalGrossWeight)); OnPropertyChanged(nameof(TotalCbm)); OnPropertyChanged(nameof(TotalsText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
