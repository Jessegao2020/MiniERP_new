using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using MiniERP.Desktop.Infrastructure;
using MiniERP.Desktop.ViewModels.Quotations;
using MiniERP.Domain;
using MiniERP.ApplicationLayer.Services;

namespace MiniERP.Desktop.Views.Quotations;

public partial class QuotationEditorView : UserControl
{
    private readonly EditorDirtyMonitor _dirtyMonitor;
    private QuotationItemRowViewModel? _editingPosition;
    private bool _loadingPositionEditor;
    private QuotationEditorViewModel ViewModel => (QuotationEditorViewModel)DataContext!;

    public event EventHandler? Saved;
    public event EventHandler? Deleted;
    public event EventHandler? RequestClose;
    public event Action<Quotation, InvoiceType>? CreateInvoiceRequested;
    public event Action<Quotation>? CreatePackingListRequested;
    public event Action<Quotation>? CreateContractRequested;

    public int QuotationId => ViewModel.Quotation.Id;

    public bool HasUnsavedChanges => _dirtyMonitor.HasUnsavedChangesNow() || (HasUnappliedPositionChanges() && (_editingPosition is not null || !string.IsNullOrWhiteSpace(ArticleAutoComplete.Text) || !string.IsNullOrWhiteSpace(PositionQtyTextBox.Text) || !string.IsNullOrWhiteSpace(PositionUnitTextBox.Text) || !string.IsNullOrWhiteSpace(PositionUnitPriceTextBox.Text) || !string.IsNullOrWhiteSpace(PositionDiscountTextBox.Text) || !string.IsNullOrWhiteSpace(PositionDescriptionTextBox.Text)));

    public QuotationEditorView(Quotation? quotation)
    {
        InitializeComponent();

        // Fluent buttons are vertically centered by default. Inside a lookup field that
        // leaves visible gaps above and below the picker, making it look like a separate
        // control. Stretch the picker through the full input height and let the outer
        // lookup border provide the only rounded outline.
        foreach (var lookupButton in this.GetLogicalDescendants()
                     .OfType<Button>()
                     .Where(button => button.Classes.Contains("lookup-button")))
        {
            lookupButton.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            lookupButton.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
            lookupButton.CornerRadius = new Avalonia.CornerRadius(0);
            lookupButton.MinHeight = 0;
        }

        PositionEditorPanel.IsEnabled = true;
        PositionAmountText.MinHeight = 32;

        var settings = App.Services.GetRequiredService<AppSettingsService>();
        DataContext = new QuotationEditorViewModel(quotation, settings);
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        CurrencySelector.ItemsSource = ViewModel.Currencies;
        CurrencySelector.SelectedItem = ViewModel.Currency;
        CurrencySelector.SelectionChanged += CurrencySelector_SelectionChanged;

        // Use the DataGrid's narrow row-header area as the sequence-number column.
        // Each header binds to PositionNumber, so reordering keeps the visible numbers
        // attached to the current row positions rather than to the moved item.
        PositionsGrid.HeadersVisibility = DataGridHeadersVisibility.All;
        PositionsGrid.RowHeaderWidth = 42;
        RenumberPositions();
        ClearPositionEditor();

        var saveButton = EditorWorkflowSupport.AddGridViewToggle(this, GridView_Click);
        _dirtyMonitor = new EditorDirtyMonitor(saveButton, CaptureEditState);
        AttachedToVisualTree += async (_, _) =>
        {
            await ViewModel.LoadLookupsAsync();
            _dirtyMonitor.Start();
        };
    }

    public void StopTracking()
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        _dirtyMonitor.Dispose();
    }

    public void RefreshExchangeRate() => ViewModel.RefreshExchangeRateFromSettings();

    private string CaptureEditState()
        => EditorWorkflowSupport.Snapshot(new
        {
            ViewModel.Quotation,
            CustomerId = ViewModel.SelectedCustomer?.Id,
            ContactId = ViewModel.SelectedCustomerContact?.Id,
            UserId = ViewModel.SelectedUser?.Id,
            ViewModel.QuotationDate,
            ViewModel.ValidUntil,
            ViewModel.Currency,
            ViewModel.ExchangeRateSnapshot,
            Items = ViewModel.Items.ToArray()
        });

    private bool _currencyChangeInProgress;

    private async void CurrencySelector_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_currencyChangeInProgress || DataContext is not QuotationEditorViewModel vm ||
            CurrencySelector.SelectedItem is not string target || target == vm.Currency) return;
        _currencyChangeInProgress = true;
        try
        {
            // Keep the displayed selection unchanged while the decision is pending.
            CurrencySelector.SelectedItem = vm.Currency;
            CurrencySelector.IsEnabled = false;
            if (!EnsurePositionEditApplied()) return;
            using var scope = App.Services.CreateScope();
            var guard = scope.ServiceProvider.GetRequiredService<IDocumentCurrencyGuard>();
            if (!vm.IsNew && await guard.HasDownstreamAsync(DocumentSourceType.Quotation, vm.Quotation.Id))
            {
                vm.SetStatusMessage("Cannot change currency: this document has downstream sales documents. Create a new document or revision instead.");
                return;
            }
            var lines = vm.GetCurrencyConversionLines();
            var rate = vm.CurrencyConversionRate;
            CurrencyConversionPlan? plan;
            if (lines.Count == 0)
            {
                if (!CurrencyConversionService.TryPlan(vm.Currency, target, rate,
                    CurrencyConversionMode.ConvertExistingPrices, lines, Array.Empty<Article>(), out plan, out var error))
                { vm.SetStatusMessage(error); return; }
            }
            else
            {
                // Fresh catalog values are needed only for the optional catalog mode.
                var catalog = (await scope.ServiceProvider.GetRequiredService<IArticleService>().GetAllArticlesAsync()).ToList();
                plan = await CurrencyConversionDialog.ShowAsync(this, vm.Currency, target, rate, lines, catalog, !vm.IsNew);
            }
            if (plan is null) return;
            vm.ApplyCurrencyConversion(plan);
            if (_editingPosition is not null) LoadPositionEditor(_editingPosition);
        }
        catch (Exception ex) { vm.SetStatusMessage($"Currency change failed: {ex.Message}"); }
        finally
        {
            CurrencySelector.SelectedItem = vm.Currency;
            CurrencySelector.IsEnabled = true;
            _currencyChangeInProgress = false;
        }
    }

    private void GridView_Click(object? sender, RoutedEventArgs e)
        => RequestClose?.Invoke(this, EventArgs.Empty);

    private async void NewPosition_Click(object? sender, RoutedEventArgs e)
    {
        if (HasUnappliedPositionChanges())
        {
            var discard = await ConfirmationDialog.ShowAsync(
                this,
                "Discard Position Changes",
                "The current position has unsaved changes. Ignore them and start a new position?",
                "Yes",
                "No");

            if (!discard)
                return;
        }

        ViewModel.SelectedItem = null;
        ClearPositionEditor();
        ViewModel.SetStatusMessage("New position. Select an Article, adjust the details, then click Save.");
    }

    private void DiscardPosition_Click(object? sender, RoutedEventArgs e)
    {
        ViewModel.SelectedItem = null;
        ClearPositionEditor();
        ViewModel.SetStatusMessage("Position edit discarded.");
    }

    private void DeletePosition_Click(object? sender, RoutedEventArgs e)
    {
        if (HasUnappliedPositionChanges())
        {
            ViewModel.SetStatusMessage("Save or discard the current position changes before deleting a position.");
            return;
        }

        var item = ViewModel.SelectedItem;
        ViewModel.RemoveSelectedItem();
        RenumberPositions();
        if (item is not null && ReferenceEquals(item, _editingPosition))
            ClearPositionEditor();
    }

    private void MoveItemUp_Click(object? sender, RoutedEventArgs e)
    {
        if (HasUnappliedPositionChanges())
        {
            ViewModel.SetStatusMessage("Save or discard the current position changes before moving positions.");
            return;
        }

        var item = ViewModel.SelectedItem;
        if (item is null) { ViewModel.SetStatusMessage("Select a quotation item first."); return; }
        var index = ViewModel.Items.IndexOf(item);
        if (index <= 0) { ViewModel.SetStatusMessage("The selected item is already first."); return; }
        ViewModel.SelectedItem = null;
        ViewModel.Items.RemoveAt(index);
        ViewModel.Items.Insert(index - 1, item);
        RenumberPositions();
        ViewModel.SelectedItem = item;
        ViewModel.SetStatusMessage("Quotation item moved up. Save the document to persist the new order.");
    }

    private void MoveItemDown_Click(object? sender, RoutedEventArgs e)
    {
        if (HasUnappliedPositionChanges())
        {
            ViewModel.SetStatusMessage("Save or discard the current position changes before moving positions.");
            return;
        }

        var item = ViewModel.SelectedItem;
        if (item is null) { ViewModel.SetStatusMessage("Select a quotation item first."); return; }
        var index = ViewModel.Items.IndexOf(item);
        if (index < 0 || index >= ViewModel.Items.Count - 1) { ViewModel.SetStatusMessage("The selected item is already last."); return; }
        ViewModel.SelectedItem = null;
        ViewModel.Items.RemoveAt(index);
        ViewModel.Items.Insert(index + 1, item);
        RenumberPositions();
        ViewModel.SelectedItem = item;
        ViewModel.SetStatusMessage("Quotation item moved down. Save the document to persist the new order.");
    }

    private async void PositionsGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        var item = ViewModel.SelectedItem;
        if (item is null)
            return;

        if (HasUnappliedPositionChanges())
        {
            // Double-clicking the position that is already being edited should not silently
            // reload it and wipe the user's unsaved changes.
            if (ReferenceEquals(_editingPosition, item))
                return;

            var previousSelection = _editingPosition;
            var discard = await ConfirmationDialog.ShowAsync(
                this,
                "Discard Position Changes",
                "The current position has unsaved changes. Ignore them and edit the selected position?",
                "Yes",
                "No");

            if (!discard)
            {
                // The grid selects the newly double-clicked row before this handler runs.
                // Restore the previous selection so the highlighted row still matches the editor.
                ViewModel.SelectedItem = previousSelection;
                return;
            }

            ClearPositionEditor();
            ViewModel.SelectedItem = item;
        }

        LoadPositionEditor(item);
        ViewModel.SetStatusMessage($"Editing position: {item.ArticleName}");
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loadingPositionEditor || e.PropertyName != nameof(QuotationEditorViewModel.SelectedArticle))
            return;

        if (ViewModel.SelectedArticle is not null)
            ApplySelectedArticleToEditor(ViewModel.SelectedArticle);
        else
            UpdatePositionSaveState();
    }

    private void ApplySelectedArticleToEditor(Article article)
    {
        _loadingPositionEditor = true;
        try
        {
            ArticleAutoComplete.Text = article.Name;
            PositionQtyTextBox.Text = "1";
            PositionUnitTextBox.Text = "PCS";
            PositionDiscountTextBox.Text = "0";
            PositionDescriptionTextBox.Text = article.Description_EN ?? string.Empty;

            if (!TryGetArticleUnitPrice(article, out var unitPrice))
            {
                PositionUnitPriceTextBox.Text = string.Empty;
                PositionAmountText.Text = string.Empty;
                PositionSaveButton.IsEnabled = false;
                return;
            }

            PositionUnitPriceTextBox.Text = unitPrice.ToString("0.####", CultureInfo.InvariantCulture);
            UpdatePositionAmountPreview();
        }
        finally
        {
            _loadingPositionEditor = false;
        }

        UpdatePositionSaveState();
        ViewModel.SetStatusMessage($"Article selected: {article.Name}. Adjust the position details and click Save.");
    }

    private bool TryGetArticleUnitPrice(Article article, out decimal unitPrice)
    {
        if (QuotationRules.TryGetArticleUnitPrice(article, ViewModel.Currency, ViewModel.ExchangeRateSnapshot, out unitPrice, out var error))
            return true;
        ViewModel.SetStatusMessage(error);
        return false;
    }

    private void LoadPositionEditor(QuotationItemRowViewModel item)
    {
        _loadingPositionEditor = true;
        try
        {
            _editingPosition = item;
            ViewModel.SelectedArticle = item.SourceArticleId is null
                ? null
                : ViewModel.Articles.FirstOrDefault(article => article.Id == item.SourceArticleId.Value);
            ArticleAutoComplete.Text = ViewModel.SelectedArticle?.Name ?? item.ArticleName;
            PositionQtyTextBox.Text = item.QuantityText;
            PositionUnitTextBox.Text = item.Unit;
            PositionUnitPriceTextBox.Text = item.UnitPriceText;
            PositionDiscountTextBox.Text = item.DiscountText;
            PositionDescriptionTextBox.Text = item.Description ?? string.Empty;
            PositionAmountText.Text = item.LineTotal.ToString("N2", CultureInfo.InvariantCulture);
            PositionEditorPanel.IsEnabled = true;
            PositionSaveButton.IsEnabled = false;
        }
        finally
        {
            _loadingPositionEditor = false;
        }
    }

    private void ClearPositionEditor()
    {
        _loadingPositionEditor = true;
        try
        {
            _editingPosition = null;

            // AutoCompleteBox remembers its last SearchText separately from Text. After a
            // selection is cleared it can briefly restore the old typed query (for example
            // "9352"). Clear the selection, visible text and drop-down together.
            ArticleAutoComplete.IsDropDownOpen = false;
            ArticleAutoComplete.SelectedItem = null;
            ViewModel.SelectedArticle = null;
            ArticleAutoComplete.Text = string.Empty;
            ArticleAutoComplete.CaretIndex = 0;

            PositionQtyTextBox.Text = string.Empty;
            PositionUnitTextBox.Text = string.Empty;
            PositionUnitPriceTextBox.Text = string.Empty;
            PositionDiscountTextBox.Text = string.Empty;
            PositionDescriptionTextBox.Text = string.Empty;
            PositionAmountText.Text = string.Empty;
            PositionEditorPanel.IsEnabled = true;
            PositionSaveButton.IsEnabled = false;
        }
        finally
        {
            _loadingPositionEditor = false;
        }

        // Selection synchronization inside AutoCompleteBox is deferred. One final clear on
        // the next UI turn prevents the previously typed search query from being restored.
        Dispatcher.UIThread.Post(() =>
        {
            if (_editingPosition is not null || ViewModel.SelectedArticle is not null)
                return;

            _loadingPositionEditor = true;
            try
            {
                ArticleAutoComplete.IsDropDownOpen = false;
                ArticleAutoComplete.SelectedItem = null;
                ArticleAutoComplete.Text = string.Empty;
                ArticleAutoComplete.CaretIndex = 0;
                PositionSaveButton.IsEnabled = false;
            }
            finally
            {
                _loadingPositionEditor = false;
            }
        });
    }

    private void PositionEditor_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_loadingPositionEditor)
            return;

        UpdatePositionAmountPreview();
        UpdatePositionSaveState();
    }

    private void UpdatePositionSaveState()
    {
        if (_loadingPositionEditor)
            return;

        if (_editingPosition is null)
        {
            PositionSaveButton.IsEnabled = ViewModel.SelectedArticle is not null
                && !string.IsNullOrWhiteSpace(PositionQtyTextBox.Text)
                && !string.IsNullOrWhiteSpace(PositionUnitTextBox.Text)
                && !string.IsNullOrWhiteSpace(PositionUnitPriceTextBox.Text);
            return;
        }

        PositionSaveButton.IsEnabled = !PositionEditorMatchesCurrentItem();
    }

    private void SavePositionEdit_Click(object? sender, RoutedEventArgs e)
    {
        var selectedArticle = ViewModel.SelectedArticle;
        var isNewPosition = _editingPosition is null;

        if (isNewPosition && selectedArticle is null)
        {
            ViewModel.SetStatusMessage("Select an Article before saving a new position.");
            return;
        }

        var articleName = selectedArticle is not null
            ? PreferredArticleName(selectedArticle)
            : (ArticleAutoComplete.Text ?? string.Empty).Trim();
        var quantityText = NormalizeDecimalInput(PositionQtyTextBox.Text);
        var unit = (PositionUnitTextBox.Text ?? string.Empty).Trim();
        var unitPriceText = NormalizeDecimalInput(PositionUnitPriceTextBox.Text);
        var discountText = NormalizeDecimalInput(PositionDiscountTextBox.Text);

        var quantityValid = TryParseDecimal(quantityText, out var quantity);
        var priceValid = TryParseDecimal(unitPriceText, out var unitPrice);
        var discountValid = TryParseDecimal(discountText, out var discount);
        if (!QuotationRules.TryValidatePosition(articleName, quantityValid ? quantity : null, unit,
            priceValid ? unitPrice : null, discountValid ? discount : null, out var error))
        {
            ViewModel.SetStatusMessage(string.IsNullOrWhiteSpace(articleName)
                ? "The position article name is required." : error);
            return;
        }

        QuotationItemRowViewModel target;
        if (isNewPosition)
        {
            var countBefore = ViewModel.Items.Count;
            ViewModel.AddSelectedArticle();
            if (ViewModel.Items.Count == countBefore)
                return;

            target = ViewModel.Items[^1];
        }
        else
        {
            target = _editingPosition!;
        }

        target.SetSourceArticle(selectedArticle?.Id);
        target.ArticleName = articleName;
        target.QuantityText = quantityText;
        target.Unit = unit;
        target.UnitPriceText = unitPriceText;
        target.DiscountText = discountText;
        target.Description = PositionDescriptionTextBox.Text;

        RenumberPositions();
        ViewModel.SelectedItem = target;
        ClearPositionEditor();
        ViewModel.SetStatusMessage(isNewPosition
            ? $"Position '{target.ArticleName}' added to the overview. Save the document to persist it."
            : $"Position '{target.ArticleName}' updated in the overview. Save the document to persist it.");
    }

    private void UpdatePositionAmountPreview()
    {
        var quantity = ParseDecimalOrZero(PositionQtyTextBox.Text);
        var unitPrice = ParseDecimalOrZero(PositionUnitPriceTextBox.Text);
        var discount = ParseDecimalOrZero(PositionDiscountTextBox.Text);
        var amount = QuotationItem.CalculateLineTotal(quantity, unitPrice, discount);
        PositionAmountText.Text = amount.ToString("N2", CultureInfo.InvariantCulture);
    }

    private void RenumberPositions()
    {
        for (var index = 0; index < ViewModel.Items.Count; index++)
            ViewModel.Items[index].PositionNumber = index + 1;
    }

    private bool HasUnappliedPositionChanges()
    {
        if (_editingPosition is not null)
            return !PositionEditorMatchesCurrentItem();

        return ViewModel.SelectedArticle is not null
            || !string.IsNullOrWhiteSpace(ArticleAutoComplete.Text)
            || !string.IsNullOrWhiteSpace(PositionQtyTextBox.Text)
            || !string.IsNullOrWhiteSpace(PositionUnitTextBox.Text)
            || !string.IsNullOrWhiteSpace(PositionUnitPriceTextBox.Text)
            || !string.IsNullOrWhiteSpace(PositionDiscountTextBox.Text)
            || !string.IsNullOrWhiteSpace(PositionDescriptionTextBox.Text);
    }

    private bool PositionEditorMatchesCurrentItem()
    {
        if (_editingPosition is null)
            return false;

        var articleMatches = ViewModel.SelectedArticle is not null
            ? _editingPosition.SourceArticleId == ViewModel.SelectedArticle.Id
            : _editingPosition.SourceArticleId is null
              && string.Equals((ArticleAutoComplete.Text ?? string.Empty).Trim(), _editingPosition.ArticleName, StringComparison.Ordinal);

        return articleMatches
            && string.Equals(NormalizeDecimalInput(PositionQtyTextBox.Text), _editingPosition.QuantityText, StringComparison.Ordinal)
            && string.Equals(PositionUnitTextBox.Text ?? string.Empty, _editingPosition.Unit, StringComparison.Ordinal)
            && string.Equals(NormalizeDecimalInput(PositionUnitPriceTextBox.Text), _editingPosition.UnitPriceText, StringComparison.Ordinal)
            && string.Equals(NormalizeDecimalInput(PositionDiscountTextBox.Text), _editingPosition.DiscountText, StringComparison.Ordinal)
            && string.Equals(PositionDescriptionTextBox.Text ?? string.Empty, _editingPosition.Description ?? string.Empty, StringComparison.Ordinal);
    }

    private bool EnsurePositionEditApplied()
    {
        if (!HasUnappliedPositionChanges())
            return true;

        ViewModel.SetStatusMessage("The position editor has unapplied changes. Click Position Save or Discard first.");
        return false;
    }

    private static string PreferredArticleName(Article article)
        => !string.IsNullOrWhiteSpace(article.Name_EN) ? article.Name_EN.Trim() : article.Name?.Trim() ?? string.Empty;

    private static string NormalizeDecimalInput(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var result = new System.Text.StringBuilder();
        var hasSeparator = false;
        foreach (var character in value)
        {
            if (char.IsDigit(character))
            {
                result.Append(character);
                continue;
            }

            if ((character == '.' || character == ',') && !hasSeparator)
            {
                result.Append('.');
                hasSeparator = true;
            }
        }

        if (result.Length > 0 && result[0] == '.')
            result.Insert(0, '0');

        return result.ToString();
    }

    private static bool TryParseDecimal(string? value, out decimal result)
        => decimal.TryParse(NormalizeDecimalInput(value), NumberStyles.Number, CultureInfo.InvariantCulture, out result);

    private static decimal ParseDecimalOrZero(string? value)
        => TryParseDecimal(value, out var parsed) ? parsed : 0m;

    private async void PickCustomer_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var picker = new CustomerPickerWindow(ViewModel.Customers, ViewModel.SelectedCustomer?.Id);
        var selected = await picker.ShowDialog<Customer?>(owner);
        if (selected is not null) { ViewModel.SelectedCustomer = selected; ViewModel.SetStatusMessage($"Customer selected: {selected.Name}"); }
    }

    private async void PickContact_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        if (ViewModel.SelectedCustomer is null) { ViewModel.SetStatusMessage("Select a customer before choosing a contact."); return; }
        var picker = new ContactPickerWindow(ViewModel.CustomerContacts, ViewModel.SelectedCustomerContact?.Id);
        var selected = await picker.ShowDialog<CustomerContact?>(owner);
        if (selected is not null) { ViewModel.SelectedCustomerContact = selected; ViewModel.SetStatusMessage($"Contact selected: {selected.Name}"); }
    }

    private async void PickArticle_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var picker = new ArticlePickerWindow(ViewModel.Articles, ViewModel.SelectedArticle?.Id);
        var selected = await picker.ShowDialog<Article?>(owner);
        if (selected is not null)
            ViewModel.SelectedArticle = selected;
    }

    private void SelectLineGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
    {
        SelectLineGridSupport.ApplyAlternateRow(e);

        if (!ReferenceEquals(sender, PositionsGrid) || e.Row.DataContext is not QuotationItemRowViewModel item)
            return;

        var numberText = new TextBlock
        {
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextAlignment = Avalonia.Media.TextAlignment.Center
        };
        numberText.Bind(TextBlock.TextProperty, new Binding(nameof(QuotationItemRowViewModel.PositionNumber))
        {
            Source = item
        });
        e.Row.Header = numberText;
    }

    private async void ExportPdf_Click(object? sender, RoutedEventArgs e)
    {
        // Never export uncommitted position edits. Use the same stable, visible
        // field check as document Save (rather than the legacy control-state check).
        if (HasMeaningfulPositionEditorChanges())
        {
            ViewModel.SetStatusMessage("Save or discard the current position changes before exporting PDF.");
            return;
        }

        if (_editingPosition is null && IsVisuallyBlankNewPositionEditor())
            ForceBlankPositionEditorState();

        if (!ViewModel.TryPrepareForExport()) return;

        // Persist the complete document before producing a PDF. If validation,
        // number uniqueness, or database storage fails, no PDF may be exported.
        if (!await ViewModel.SaveAsync()) return;
        _dirtyMonitor.MarkClean();
        Saved?.Invoke(this, EventArgs.Empty);

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is null) { ViewModel.SetStatusMessage("PDF export is not available on this desktop session."); return; }
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Quotation PDF",
            SuggestedFileName = $"{SanitizeFileName(ViewModel.Quotation.QuotationNumber)}.pdf",
            DefaultExtension = "pdf",
            FileTypeChoices = new[] { new FilePickerFileType("PDF document") { Patterns = new[] { "*.pdf" } } }
        });
        if (file is null) return;
        try
        {
            var branding = await SavedDocumentBranding.ResolveAsync(DocumentSourceType.Quotation, ViewModel.Quotation.Id);
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            QuotationPdfExporter.Export(ViewModel.Quotation, branding.Context, stream);
            await stream.FlushAsync();
            ViewModel.SetStatusMessage(branding.Status("PDF exported."));
        }
        catch (Exception ex) { ViewModel.SetStatusMessage($"PDF export failed: {ex.Message}"); }
    }

    private async void ExportXlsx_Click(object? sender, RoutedEventArgs e)
    {
        // Never export uncommitted position edits. Use the same stable, visible
        // field check as document Save (rather than the legacy control-state check).
        if (HasMeaningfulPositionEditorChanges())
        {
            ViewModel.SetStatusMessage("Save or discard the current position changes before exporting XLSX.");
            return;
        }

        if (_editingPosition is null && IsVisuallyBlankNewPositionEditor())
            ForceBlankPositionEditorState();

        if (!ViewModel.TryPrepareForExport()) return;

        // Persist the complete document before producing a XLSX. If validation,
        // number uniqueness, or database storage fails, no XLSX may be exported.
        if (!await ViewModel.SaveAsync()) return;
        _dirtyMonitor.MarkClean();
        Saved?.Invoke(this, EventArgs.Empty);

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is null) { ViewModel.SetStatusMessage("XLSX export is not available on this desktop session."); return; }
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Quotation XLSX",
            SuggestedFileName = $"{SanitizeFileName(ViewModel.Quotation.QuotationNumber)}.xlsx",
            DefaultExtension = "xlsx",
            FileTypeChoices = new[] { new FilePickerFileType("Excel workbook") { Patterns = new[] { "*.xlsx" } } }
        });
        if (file is null) return;
        try
        {
            var branding = await SavedDocumentBranding.ResolveAsync(DocumentSourceType.Quotation, ViewModel.Quotation.Id);
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            SalesDocumentXlsxExporter.ExportQuotation(ViewModel.Quotation, branding.Context, stream);
            await stream.FlushAsync();
            ViewModel.SetStatusMessage(branding.Status("Editable XLSX exported."));
        }
        catch (Exception ex) { ViewModel.SetStatusMessage($"XLSX export failed: {ex.Message}"); }
    }

    private async void CreatePi_Click(object? sender, RoutedEventArgs e)
    {
        if (!EnsurePositionEditApplied()) return;
        if (!await ViewModel.SaveAsync()) return;
        _dirtyMonitor.MarkClean();
        Saved?.Invoke(this, EventArgs.Empty);
        CreateInvoiceRequested?.Invoke(ViewModel.Quotation, InvoiceType.Proforma);
    }

    private async void CreateInvoice_Click(object? sender, RoutedEventArgs e)
    {
        if (!EnsurePositionEditApplied()) return;
        if (!await ViewModel.SaveAsync()) return;
        _dirtyMonitor.MarkClean();
        Saved?.Invoke(this, EventArgs.Empty);
        CreateInvoiceRequested?.Invoke(ViewModel.Quotation, InvoiceType.Commercial);
    }

    private async void CreatePackingList_Click(object? sender, RoutedEventArgs e)
    {
        if (!EnsurePositionEditApplied()) return;
        if (!await ViewModel.SaveAsync()) return;
        _dirtyMonitor.MarkClean();
        Saved?.Invoke(this, EventArgs.Empty);
        CreatePackingListRequested?.Invoke(ViewModel.Quotation);
    }

    private async void CreateContract_Click(object? sender, RoutedEventArgs e)
    {
        if (!EnsurePositionEditApplied()) return;
        if (!await ViewModel.SaveAsync()) return;
        _dirtyMonitor.MarkClean();
        Saved?.Invoke(this, EventArgs.Empty);
        CreateContractRequested?.Invoke(ViewModel.Quotation);
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (!EnsurePositionEditApplied()) return;
        if (!await ViewModel.SaveAsync()) return;
        _dirtyMonitor.MarkClean();
        Saved?.Invoke(this, EventArgs.Empty);
    }

    private void Discard_Click(object? sender, RoutedEventArgs e) => RequestClose?.Invoke(this, EventArgs.Empty);

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsNew)
        {
            var confirmed = await ConfirmationDialog.ShowAsync(this, "Delete Quotation", $"Delete quotation '{ViewModel.Quotation.QuotationNumber}'? This cannot be undone.");
            if (!confirmed) return;
        }
        if (!await ViewModel.DeleteAsync()) return;
        Deleted?.Invoke(this, EventArgs.Empty);
        RequestClose?.Invoke(this, EventArgs.Empty);
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "Quotation" : sanitized;
    }
}
