using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Desktop.Infrastructure;
using MiniERP.Domain;
using MiniERP.Desktop.ViewModels.Settings;
using SkiaSharp;

namespace MiniERP.Desktop.Views.Settings;

public partial class CompanySettingsView : UserControl
{
    private CompanyProfile? _profile;
    private Bitmap? _logo;
    private bool _busy;
    private bool _loaded;

    public CompanySettingsView()
    {
        InitializeComponent();
        Editor.IsEnabled = false;
        AttachedToVisualTree += async (_, _) =>
        {
            if (!_loaded) await LoadAsync();
            else ShowLogo();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            LogoPreview.Source = null;
            _logo?.Dispose();
            _logo = null;
            // Preserve the unsaved edit buffer when switching workspace tabs.
        };
    }

    private void SetStatus(string value) => StatusText.Text = value;
    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true;
        Editor.IsEnabled = false;
        try
        {
            using var scope = App.Services.CreateScope();
            _profile = await scope.ServiceProvider.GetRequiredService<ICompanyProfileService>().GetAsync()
                ?? throw new InvalidOperationException("Company profile has not been initialized.");
            CompanyForm.DataContext = _profile;
            RefreshAccounts(_profile.BankAccounts.FirstOrDefault());
            ShowLogo();
            _loaded = true;
            SetStatus("Company profile loaded. Changes are not saved until you click Save.");
        }
        catch (Exception ex) { SetStatus("Could not load company profile: " + ex.Message); }
        finally { _busy = false; Editor.IsEnabled = _profile is not null; }
    }

    private async void Reload_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (await ConfirmationDialog.ShowAsync(this, "Reload Company", "Discard any unsaved company or bank account changes?"))
            await LoadAsync();
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || _profile is null) return;
        _busy = true;
        Editor.IsEnabled = false;
        try
        {
            using var scope = App.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ICompanyProfileService>().SaveAsync(_profile);
            RefreshAccounts((AccountsList.SelectedItem as BankAccountEditor)?.Account);
            SetStatus("Company profile and bank accounts saved.");
        }
        catch (Exception ex) { SetStatus("Save failed: " + ex.Message); }
        finally { Editor.IsEnabled = true; _busy = false; }
    }

    private void RefreshAccounts(CompanyBankAccount? selected)
    {
        var rows = _profile?.BankAccounts.Select(account => new BankAccountEditor(account)).ToList()
            ?? new List<BankAccountEditor>();
        foreach (var row in rows)
            row.PropertyChanged += (_, _) =>
            {
                if (!_busy) SetStatus("Unsaved bank account changes. Click Save to persist.");
            };
        AccountsList.ItemsSource = rows;
        AccountsList.SelectedItem = rows.FirstOrDefault(row => ReferenceEquals(row.Account, selected));
        UpdateAccountEditor();
    }
    private void Account_SelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateAccountEditor();
    private void UpdateAccountEditor()
    {
        var account = AccountsList.SelectedItem as BankAccountEditor;
        AccountEditor.DataContext = account;
        AccountEditor.IsEnabled = account is not null;
    }

    private void NewAccount_Click(object? sender, RoutedEventArgs e)
    {
        if (_profile is null || _busy) return;
        var account = new CompanyBankAccount { Label = "New account", Currency = "", Beneficiary = _profile.Name, IsActive = false };
        _profile.BankAccounts.Add(account);
        RefreshAccounts(account);
        SetStatus("New account added to the edit buffer. Enter details before activation, then click Save.");
    }

    private async void RemoveAccount_Click(object? sender, RoutedEventArgs e)
    {
        if (_profile is null || _busy || AccountsList.SelectedItem is not BankAccountEditor row) return;
        if (!await ConfirmationDialog.ShowAsync(this, "Remove Bank Account", "Remove this account from the current company settings? Click Save to persist."))
            return;
        _profile.BankAccounts.Remove(row.Account);
        RefreshAccounts(_profile.BankAccounts.FirstOrDefault());
        SetStatus("Account removed from the edit buffer. Click Save to persist.");
    }

    private async void ImportLogo_Click(object? sender, RoutedEventArgs e)
    {
        if (_profile is null || _busy) return;
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        _busy = true;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import company logo", AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("PNG or JPEG") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg" } } }
            });
            if (files.Count == 0) return;
            await using var input = await files[0].OpenReadAsync();
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await input.ReadAsync(chunk.AsMemory())) > 0)
            {
                if (buffer.Length + read > CompanyProfileService.MaxLogoBytes)
                    throw new InvalidOperationException("Logo must not exceed 2 MiB.");
                buffer.Write(chunk, 0, read);
            }
            var bytes = buffer.ToArray();
            var encoded = Convert.ToBase64String(bytes);
            CompanyProfileService.ValidateLogo(encoded);
            using var source = new SKMemoryStream(bytes);
            using var codec = SKCodec.Create(source) ?? throw new InvalidOperationException("The logo could not be decoded.");
            if (codec.Info.Width <= 0 || codec.Info.Height <= 0 || codec.Info.Width > 4096 || codec.Info.Height > 4096)
                throw new InvalidOperationException("Logo dimensions must be between 1 and 4096 pixels.");
            using var decoded = SKBitmap.Decode(bytes) ?? throw new InvalidOperationException("The logo could not be decoded.");
            // Validate the actual preview before replacing the previous value.
            using var imageStream = new MemoryStream(bytes);
            var image = new Bitmap(imageStream);
            LogoPreview.Source = image;
            _logo?.Dispose();
            _logo = image;
            _profile.LogoBase64 = encoded;
            SetStatus("Logo imported. Click Save to persist.");
        }
        catch (Exception ex) { SetStatus("Logo import failed: " + ex.Message); }
        finally { _busy = false; }
    }

    private void RemoveLogo_Click(object? sender, RoutedEventArgs e)
    {
        if (_profile is null || _busy) return;
        _profile.LogoBase64 = null;
        ShowLogo();
        SetStatus("Logo removed. Click Save to persist.");
    }
    private void ShowLogo()
    {
        LogoPreview.Source = null;
        _logo?.Dispose();
        _logo = null;
        if (string.IsNullOrWhiteSpace(_profile?.LogoBase64)) return;
        using var input = new MemoryStream(Convert.FromBase64String(_profile.LogoBase64));
        _logo = new Bitmap(input);
        LogoPreview.Source = _logo;
    }

    private async void Preview_Click(object? sender, RoutedEventArgs e)
    {
        if (_profile is null || _busy) return;
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        _busy = true;
        Editor.IsEnabled = false;
        try
        {
            CompanyProfileService.Validate(_profile);
            var context = CompanyProfileDefaults.Preview(_profile);
            var sample = new Quotation
            {
                QuotationNumber = "PREVIEW-NOT-A-VALID-QUOTATION", QuotationDate = DateTime.Today,
                ValidUntil = DateTime.Today.AddDays(30), CustomerNameSnapshot = "Example customer (preview only)",
                CustomerAddressSnapshot = "Sample address", Currency = "USD", ExchangeRate = 7m,
                DeliveryTerm = "FCA", PaymentTerm = "100% prepayment", Remarks = "Company settings preview only."
            };
            sample.Items.Add(new QuotationItem { ArticleName = "Example product", Quantity = 1m, Unit = "PCS",
                UnitPrice = 35m, Currency = "USD", ExchangeRateSnapshot = 7m });
            using var output = new MemoryStream();
            QuotationPdfExporter.Export(sample, context, output);
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export company settings preview", SuggestedFileName = "Company-Preview.pdf", DefaultExtension = "pdf",
                FileTypeChoices = new[] { new FilePickerFileType("PDF document") { Patterns = new[] { "*.pdf" } } }
            });
            if (file is null) return;
            output.Position = 0;
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            await output.CopyToAsync(stream);
            await stream.FlushAsync();
            SetStatus("Preview exported. No business document was created or changed.");
        }
        catch (Exception ex) { SetStatus("Preview failed: " + ex.Message); }
        finally { Editor.IsEnabled = true; _busy = false; }
    }
}
