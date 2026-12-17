using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniERP.ApplicationLayer.Invoices;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Documents;
using MiniERP.Domain;
using MiniERP.Infrastructure;
using MiniERP.Infrastructure.Data;
using UglyToad.PdfPig;

if (args.Length is not (0 or 1))
    throw new ArgumentException("Supply zero arguments or one synthetic sample output directory.");

var folder = Path.Combine(Path.GetTempPath(), "minierp-bank-integration-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
try
{
    var services = new ServiceCollection();
    services.AddInfrastructure(Connection("erp.db"), Connection("catalog.db"));
    services.AddApplication();
    services.AddSingleton(new InvoicePolicy { ProformaPrefix = "PI", CommercialPrefix = "INV", CnyPerUsd = 7m });
    using var provider = services.BuildServiceProvider();
    int customerId, userId;
    using (var scope = provider.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.EnsureCreatedAsync();
        await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.EnsureCreatedAsync();
        var customer = new Customer { Name = "Example Buyer" };
        var user = new User { Name = "Example Seller", Code = 9 };
        db.AddRange(customer, user);
        await db.SaveChangesAsync();
        (customerId, userId) = (customer.Id, user.Id);
    }

    var company = new CompanyProfile { Name = "Example Supplier" };
    var primary = Account("Standard USD", "USD", "TEST-USD-1001", isDefault: true);
    var alternate = Account("Alternate USD", "USD", "TEST-USD-2002");
    var inactive = Account("Retired USD", "USD", "TEST-USD-3003", active: false);
    var euro = Account("EUR account", "EUR", "TEST-EUR-4004", isDefault: true);
    company.BankAccounts.AddRange(new[] { primary, alternate, inactive, euro });
    await With<ICompanyProfileService, bool>(async s => { await s.InitializeAsync(company); return true; });
    var selection = await Workflow(w => w.GetBankSelectionAsync(InvoiceType.Proforma, "USD"));
    Check(selection.Options.Select(o => o.AccountId).ToHashSet().SetEquals(new[] { primary.Id, alternate.Id }),
        "USD picker excludes inactive and foreign-currency accounts");
    Check(selection.Options.Single(o => o.IsDefault).AccountId == primary.Id &&
        selection.Options.All(o => !o.MaskedAccountNumber.Contains("TEST-", StringComparison.Ordinal)),
        "default marked and account numbers masked");

    var automatic = InvoiceDoc("PI-AUTOMATIC", InvoiceType.Proforma);
    await Save(automatic);
    Check((await Snapshot(automatic)).Snapshot.Bank?.AccountId == primary.Id, "automatic same-currency default saved");
    var pi = InvoiceDoc("PI-SYNTHETIC-01", InvoiceType.Proforma);
    await Save(pi, alternate.Id);
    Check((await Snapshot(pi)).Snapshot.Bank?.AccountNumber == alternate.AccountNumber,
        "new PI freezes explicitly selected alternate account");
    var direct = InvoiceDoc("INV-DIRECT", InvoiceType.Commercial);
    await Save(direct, alternate.Id);
    Check((await Snapshot(direct)).Snapshot.Bank?.AccountId == alternate.Id, "new commercial invoice supports explicit selection");
    await Rejected(() => Save(InvoiceDoc("PI-INACTIVE", InvoiceType.Proforma), inactive.Id), "inactive account");
    await Rejected(() => Save(InvoiceDoc("PI-EUR", InvoiceType.Proforma), euro.Id), "wrong currency account");
    await Rejected(() => Save(InvoiceDoc("PI-UNKNOWN", InvoiceType.Proforma), Guid.NewGuid()), "unknown account");
    var conflict = InvoiceDoc("PI-CONFLICT", InvoiceType.Proforma);
    conflict.BankInformation = "Manual Payment Text";
    await Rejected(() => Save(conflict, alternate.Id), "manual payment text combined with explicit structured account");
    var manualPi = InvoiceDoc("PI-MANUAL", InvoiceType.Proforma);
    manualPi.BankInformation = "Synthetic Manual Payment Text";
    await Save(manualPi);
    var manualContext = SavedDocumentRender.From(await Snapshot(manualPi), manualPi.BankInformation);
    Check(manualContext.Context.Bank is null && manualContext.Warning is not null,
        "manual-only saved PI suppresses the structured footer");
    var sameManual = await Workflow(w => w.GetBankSelectionAsync(InvoiceType.Commercial, "USD", manualPi.Id,
        bankInformation: manualPi.BankInformation));
    Check(!sameManual.RequiresConfirmation && sameManual.UsesManualBankInformation,
        "preserving identical existing manual instructions does not require another confirmation");
    var manualToStructured = await Workflow(w => w.GetBankSelectionAsync(InvoiceType.Commercial, "USD",
        manualPi.Id, alternate.Id));
    Check(manualToStructured.RequiresConfirmation && !manualToStructured.UsesManualBankInformation,
        "clearing copied text for a configured account requires confirmation");
    var cny = InvoiceDoc("PI-CNY", InvoiceType.Proforma, "CNY");
    await Save(cny);
    Check((await Snapshot(cny)).Snapshot.Bank is null, "no CNY account means no cross-currency fallback");

    var convertedPreview = await Workflow(w => w.GetBankSelectionAsync(InvoiceType.Commercial, "USD", pi.Id));
    Check(convertedPreview.RequiresConfirmation && !string.IsNullOrWhiteSpace(convertedPreview.ConfirmationToken),
        "conversion from alternate PI to current default requires confirmation");
    Check(!convertedPreview.SourcePaymentDisplay.Contains(alternate.AccountNumber, StringComparison.Ordinal) &&
          !convertedPreview.TargetPaymentDisplay.Contains(primary.AccountNumber, StringComparison.Ordinal),
        "confirmation does not disclose full numbers");
    var badBeneficiary = Account("Unrepresentable USD", "USD", "TEST-USD-6006");
    badBeneficiary.Beneficiary = "Different Beneficiary";
    await EditProfile(profile => profile.BankAccounts.Add(badBeneficiary));
    await Rejected(() => Save(InvoiceDoc("PI-BENEFICIARY", InvoiceType.Proforma), badBeneficiary.Id),
        "beneficiary unsupported by existing footer");
    await EditProfile(profile => profile.ShowBankOnInvoice = false);
    await Rejected(() => Save(InvoiceDoc("INV-HIDDEN", InvoiceType.Commercial), alternate.Id), "explicit account with hidden invoice footer");
    await EditProfile(profile => profile.ShowBankOnInvoice = true);
    var historyCount = (await Workflow(w => w.GetHistoryAsync(customerId, InvoiceType.Commercial))).Count;
    await Rejected(async () => { await Workflow(w => w.ConvertAsync(DocumentSourceType.ProformaInvoice, pi.Id, InvoiceType.Commercial)); },
        "unconfirmed conversion");
    Check((await Workflow(w => w.GetHistoryAsync(customerId, InvoiceType.Commercial))).Count == historyCount,
        "preview and cancelled/unconfirmed conversion create no commercial invoice");

    var sameDestination = await Workflow(w => w.GetBankSelectionAsync(InvoiceType.Commercial, "USD", pi.Id, alternate.Id));
    Check(!sameDestination.RequiresConfirmation, "choosing the same saved destination does not trigger a false mismatch");
    await EditProfile(profile => profile.BankAccounts.Single(a => a.Id == primary.Id).AccountNumber = "TEST-USD-1551");
    await Rejected(async () => { await Workflow(w => w.ConvertAsync(DocumentSourceType.ProformaInvoice, pi.Id,
        InvoiceType.Commercial, bankConfirmationToken: convertedPreview.ConfirmationToken)); }, "stale confirmation");
    Check((await Workflow(w => w.GetHistoryAsync(customerId, InvoiceType.Commercial))).Count == historyCount,
        "stale confirmation creates no commercial invoice");
    var refreshed = await Workflow(w => w.GetBankSelectionAsync(InvoiceType.Commercial, "USD", pi.Id));
    var commercial = await Workflow(w => w.ConvertAsync(DocumentSourceType.ProformaInvoice, pi.Id,
        InvoiceType.Commercial, bankConfirmationToken: refreshed.ConfirmationToken));
    var converted = (await With<IInvoiceService, Invoice?>(s => s.GetInvoiceByIdAsync(commercial.Summary.Id)))!;
    Check(converted.SourceDocumentId == pi.Id &&
        (await Snapshot(converted)).Snapshot.Bank?.AccountNumber == "TEST-USD-1551", "confirmed conversion freezes the reviewed destination");

    var syntheticOutput = args.SingleOrDefault();
    var staleOptions = new InvoicePaymentEdit(true, selection.OptionsStamp);
    await Rejected(() => WritePayment(InvoiceDoc("PI-STALE", InvoiceType.Proforma), primary.Id, staleOptions),
        "stale account list on creation", "settings have changed");

    foreach (var kind in new[] { InvoiceType.Proforma, InvoiceType.Commercial })
    {
        var draft = InvoiceDoc(kind == InvoiceType.Proforma ? "PI-DRAFT" : "INV-DRAFT", kind);
        var options = await Workflow(w => w.GetBankSelectionAsync(kind, "USD"));
        var create = new InvoicePaymentEdit(true, options.OptionsStamp);
        await WritePayment(draft, alternate.Id, create);
        var original = (await Snapshot(draft)).Snapshot;
        Check(original.PaymentState == InvoicePaymentState.Draft && original.Bank?.AccountId == alternate.Id,
            "new document explicitly opted into payment draft");
        await Rejected(async () => { SavedDocumentRender.From(await Snapshot(draft)); },
            "payment draft export", "Finalize payment");
        if (kind == InvoiceType.Proforma)
            await Rejected(async () => { await Workflow(w => w.ConvertAsync(DocumentSourceType.ProformaInvoice,
                draft.Id, InvoiceType.Commercial, alternate.Id)); }, "conversion before finalization", "Finalize the source");
        draft = (await With<IInvoiceService, Invoice?>(s => s.GetInvoiceByIdAsync(draft.Id)))!;
        var change = create with { SavedStamp = InvoiceBankSelectionRules.SavedStamp(draft) };
        var review = await Workflow(w => w.ReviewPaymentAsync(draft, primary.Id, change));
        Check(review.RequiresConfirmation && review.SourcePaymentDisplay.Contains("2002") &&
            review.TargetPaymentDisplay.Contains("1551"), "draft review compares masked saved and proposed accounts");
        await Rejected(() => WritePayment(draft, primary.Id, change), "unconfirmed draft update", "confirm the current draft");
        Check((await Snapshot(draft)).Snapshot == original, "cancel or rejection preserves entire draft snapshot");
        await Rejected(() => WritePayment(draft, primary.Id, change, "stale"), "invalid review", "confirm the current draft");
        await WritePayment(draft, primary.Id, change, review.ConfirmationToken);
        var replaced = (await Snapshot(draft)).Snapshot;
        Check(replaced == (original with { Bank = CompanySnapshotRules.FreezeBank(
            (await With<ICompanyProfileService, CompanyProfile?>(s => s.GetAsync()))!.BankAccounts.Single(a => a.Id == primary.Id)) }),
            "replacement changes only the selected bank");
        await Rejected(() => WritePayment(draft, primary.Id, change, review.ConfirmationToken),
            "replayed draft confirmation", "Saved payment information changed");
        var keep = change with { KeepSavedBank = true, SavedStamp = InvoiceBankSelectionRules.SavedStamp(draft) };
        await WritePayment(draft, null, keep);
        var finish = keep with { KeepDraft = false };
        var final = await Workflow(w => w.ReviewPaymentAsync(draft, null, finish));
        Check(final.Finalizing && final.RequiresConfirmation, "finalization requires confirmation even without a swap");
        await Rejected(() => WritePayment(draft, null, finish), "unconfirmed finalization", "confirm the current draft");
        await WritePayment(draft, null, finish, final.ConfirmationToken);
        var locked = await Snapshot(draft);
        Check(locked.Snapshot.PaymentState == InvoicePaymentState.Locked, "draft finalized");
        await Rejected(() => WritePayment(draft, alternate.Id, change), "no reopening", "Only a saved payment draft");
        CheckExports(draft, locked, "TEST-USD-1551", alternate.AccountNumber, draft.InvoiceNumber);
    }

    var multi = InvoiceDoc("PI-EDIT-CURRENCY", InvoiceType.Proforma);
    var initialOptions = await Workflow(w => w.GetBankSelectionAsync(multi.Type, "USD"));
    await WritePayment(multi, alternate.Id, new InvoicePaymentEdit(true, initialOptions.OptionsStamp));
    var originalLineId = multi.Items.Single().Id;
    var cnyOptions = await Workflow(w => w.GetBankSelectionAsync(multi.Type, "CNY"));
    var toCny = new InvoicePaymentEdit(true, cnyOptions.OptionsStamp,
        SavedStamp: InvoiceBankSelectionRules.SavedStamp(multi));
    multi.Currency = "CNY";
    multi.Items.Single().Currency = "CNY";
    multi.Items.Single().UnitPrice = 700m;
    await Rejected(() => WritePayment(multi, null, toCny with { KeepSavedBank = true }),
        "draft cannot carry USD bank into CNY", "new currency");
    var cnyReview = await Workflow(w => w.ReviewPaymentAsync(multi, null, toCny));
    Check(cnyReview.RequiresConfirmation && cnyReview.TargetPaymentDisplay.Contains("No bank"),
        "currency review shows missing bank");
    await WritePayment(multi, null, toCny, cnyReview.ConfirmationToken);
    var cnySaved = (await With<IInvoiceService, Invoice?>(s => s.GetInvoiceByIdAsync(multi.Id)))!;
    Check(cnySaved.Items.Single().Id == originalLineId && cnySaved.Currency == "CNY" &&
        (await Snapshot(multi)).Snapshot.Bank is null, "draft currency change preserves line ID and clears old bank");
    var toManual = toCny with { SavedStamp = InvoiceBankSelectionRules.SavedStamp(cnySaved) };
    cnySaved.BankInformation = "Synthetic CNY instructions A";
    var manualReview = await Workflow(w => w.ReviewPaymentAsync(cnySaved, null, toManual));
    Check(manualReview.RequiresConfirmation && manualReview.UsesManualBankInformation, "manual override requires review");
    cnySaved.BankInformation = "Synthetic CNY instructions B";
    await Rejected(() => WritePayment(cnySaved, null, toManual, manualReview.ConfirmationToken),
        "changed manual instructions invalidate confirmation", "confirm the current draft");
    var manualFinal = toManual with { KeepDraft = false };
    var updatedReview = await Workflow(w => w.ReviewPaymentAsync(cnySaved, null, manualFinal));
    await WritePayment(cnySaved, null, manualFinal, updatedReview.ConfirmationToken);
    cnySaved.BankInformation = "";
    await Rejected(async () => { await Workflow(w => w.SavePreparedAsync(cnySaved, false)); },
        "locked manual payment cannot be cleared", "locked");

    var changedManual = (await With<IInvoiceService, Invoice?>(s => s.GetInvoiceByIdAsync(converted.Id)))!;
    changedManual.BankInformation = "Unreviewed override";
    await Rejected(async () => { await Workflow(w => w.SavePreparedAsync(changedManual, false)); },
        "automatic conversion cannot be overridden", "locked");
    // Existing automatic records must not acquire an unreviewed manual override.
    var autoEdit = InvoiceDoc("INV-OLD-AUTO", InvoiceType.Commercial);
    await Save(autoEdit);
    var existingEdit = new InvoicePaymentEdit(false, "", SavedStamp: InvoiceBankSelectionRules.SavedStamp(autoEdit),
        ReviewExisting: true);
    autoEdit.BankInformation = "Synthetic beneficiary change";
    await Rejected(async () => { await Workflow(w => w.SavePreparedAsync(autoEdit, false)); },
        "unreviewed automatic override", "confirm the current payment");
    var overrideReview = await Workflow(w => w.ReviewPaymentAsync(autoEdit, null, existingEdit));
    Check(overrideReview.RequiresConfirmation && overrideReview.ReviewingSavedPayment, "review automatic override");
    await WritePayment(autoEdit, null, existingEdit, overrideReview.ConfirmationToken);
    Check(SavedDocumentRender.From(await Snapshot(autoEdit), autoEdit.BankInformation).Context.Bank is null,
        "confirmed manual destination suppresses saved footer");

    // Deliberately move defaults and edit the company address between documents.
    await EditProfile(p =>
    {
        p.ShowBankOnQuotation = true;
        p.ShowBankOnPackingList = true;
        p.Street = "Source address";
    });
    var quote = new Quotation { QuotationNumber = "Q-INHERIT", CustomerId = customerId, UserId = userId,
        CustomerNameSnapshot = "Example Buyer", Currency = "USD", ExchangeRate = 7m };
    await With<IQuotationService, bool>(async service => { await service.CreateQuotationAsync(quote); return true; });
    await EditProfile(p =>
    {
        p.Street = "Current address";
        p.BankAccounts.Single(a => a.Id == primary.Id).IsDefault = false;
        p.BankAccounts.Single(a => a.Id == alternate.Id).IsDefault = true;
    });
    var suggested = await Workflow(w => w.GetBankSelectionAsync(InvoiceType.Proforma, "USD",
        quote.Id, sourceType: DocumentSourceType.Quotation));
    Check(suggested.SuggestedSourceAccountId == primary.Id && suggested.RequiresConfirmation,
        "quotation account preferred over a different current default");
    var inheritedPi = InvoiceDoc("PI-INHERIT", InvoiceType.Proforma);
    inheritedPi.SourceDocumentType = DocumentSourceType.Quotation;
    inheritedPi.SourceDocumentId = quote.Id;
    inheritedPi.SourceDocumentNumber = quote.QuotationNumber;
    await Rejected(() => Save(inheritedPi), "quotation destination change", "Confirm the payment");
    await Save(inheritedPi, suggested.SuggestedSourceAccountId);
    var derivedPi = (await Snapshot(inheritedPi)).Snapshot;
    Check(derivedPi.Street == "Source address" && derivedPi.Bank?.AccountId == primary.Id,
        "PI inherits source address and selected account");
    var contract = new Contract { ContractNumber = "CON-INHERIT", CustomerId = customerId, UserId = userId,
        Currency = "USD", ExchangeRate = 7m, SourceDocumentType = DocumentSourceType.ProformaInvoice,
        SourceDocumentId = inheritedPi.Id, SourceDocumentNumber = inheritedPi.InvoiceNumber };
    await With<IContractService, bool>(async service => { await service.CreateContractAsync(contract); return true; });
    var savedContract = CompanySnapshotRules.Parse(contract.CompanySnapshotJson!);
    Check(savedContract.Bank?.AccountId == primary.Id && savedContract.Street == "Source address",
        "PI to contract preserves active source account and branding");
    var contractSuggestion = await Workflow(w => w.GetBankSelectionAsync(InvoiceType.Commercial, "USD",
        contract.Id, sourceType: DocumentSourceType.Contract));
    Check(contractSuggestion.SuggestedSourceAccountId == primary.Id && contractSuggestion.RequiresConfirmation,
        "contract to invoice review detects current default change");
    var inheritedInvoice = InvoiceDoc("INV-INHERIT", InvoiceType.Commercial);
    inheritedInvoice.SourceDocumentType = DocumentSourceType.Contract;
    inheritedInvoice.SourceDocumentId = contract.Id;
    inheritedInvoice.SourceDocumentNumber = contract.ContractNumber;
    await Save(inheritedInvoice, contractSuggestion.SuggestedSourceAccountId);
    CheckExports(inheritedInvoice, await Snapshot(inheritedInvoice), "TEST-USD-1551", alternate.AccountNumber, "INV-INHERIT");
    contract.BankInformation = "Blocked override";
    await Rejected(async () => { await With<IContractService, bool>(async service =>
        { await service.UpdateContractAsync(contract); return true; }); }, "contract override after conversion", "downstream");

    async Task<CompanySnapshot> Pack(Invoice invoice, string number)
    {
        var document = new PackingList { PackingListNumber = number, CustomerId = customerId, UserId = userId,
            SourceDocumentType = invoice.Type == InvoiceType.Proforma ? DocumentSourceType.ProformaInvoice
                : DocumentSourceType.CommercialInvoice, SourceDocumentId = invoice.Id,
            SourceDocumentNumber = invoice.InvoiceNumber };
        await With<IPackingListService, bool>(async service => { await service.CreatePackingListAsync(document); return true; });
        return CompanySnapshotRules.Parse(document.CompanySnapshotJson!);
    }
    var shipped = await Pack(inheritedInvoice, "PL-INHERIT");
    Check(shipped.Bank?.AccountId == primary.Id && shipped.Street == "Source address" && shipped.ShowBank,
        "invoice to PL keeps the source bank and branding");
    Check((await Pack(autoEdit, "PL-MANUAL")).Bank is null, "PL does not replace manual text with a different account");
    await EditProfile(p =>
    {
        p.BankAccounts.Single(a => a.Id == alternate.Id).IsDefault = false;
        p.BankAccounts.Single(a => a.Id == primary.Id).IsDefault = true;
    });

    var pending = InvoiceDoc("PI-RETIRED", InvoiceType.Proforma);
    var pendingCreate = new InvoicePaymentEdit(true,
        (await Workflow(w => w.GetBankSelectionAsync(InvoiceType.Proforma, "USD"))).OptionsStamp);
    await WritePayment(pending, alternate.Id, pendingCreate);
    var pendingEdit = pendingCreate with { SavedStamp = InvoiceBankSelectionRules.SavedStamp(pending) };
    var pendingReview = await Workflow(w => w.ReviewPaymentAsync(pending, primary.Id, pendingEdit));

    await EditProfile(profile =>
    {
        var retired = profile.BankAccounts.Single(a => a.Id == alternate.Id);
        retired.IsActive = false;
    });
    Check((await Pack(pi, "PL-INACTIVE")).Bank is null, "PL cannot substitute another account for a retired source");
    var fallback = new Contract { ContractNumber = "CON-RETIRED", CustomerId = customerId, UserId = userId,
        Currency = "USD", ExchangeRate = 7m, SourceDocumentType = DocumentSourceType.ProformaInvoice,
        SourceDocumentId = pi.Id, SourceDocumentNumber = pi.InvoiceNumber };
    Task<bool> SaveFallback() => With<IContractService, bool>(async service =>
        { await service.CreateContractAsync(fallback); return true; });
    var contractReview = await With<ICompanySnapshotReader, InvoiceBankSelection>(s => s.ReviewContractAsync(fallback));
    Check(contractReview.RequiresConfirmation, "contract substitute must be reviewed");
    await Rejected(() => SaveFallback(), "unapproved contract substitute", "confirm the current contract");
    fallback.PaymentConfirmationToken = contractReview.ConfirmationToken;
    await SaveFallback();
    Check(CompanySnapshotRules.Parse(fallback.CompanySnapshotJson!).Bank?.AccountId == primary.Id,
        "confirmed contract substitute captured");
    await Rejected(() => WritePayment(pending, primary.Id, pendingEdit, pendingReview.ConfirmationToken),
        "settings changed after review", "settings have changed");
    await WritePayment(pending, null, pendingEdit with { KeepSavedBank = true });
    await Rejected(() => WritePayment(pending, null, pendingEdit with { KeepSavedBank = true, KeepDraft = false }),
        "retired account on finalization", "inactive");
    Check((await Snapshot(pending)).Snapshot.Bank?.AccountId == alternate.Id, "ordinary save preserved retired account");
    await Rejected(async () => { var error = await Workflow(w => w.SavePreparedAsync(pi, false,
        selectedBankAccountId: primary.Id)); if (error is not null) throw new InvalidOperationException(error); },
        "explicit swap on saved document");
    var editableCopy = (await With<IInvoiceService, Invoice?>(s => s.GetInvoiceByIdAsync(pi.Id)))!;
    editableCopy.BankInformation = "Another payment instruction";
    await Rejected(async () => { var error = await Workflow(w => w.SavePreparedAsync(editableCopy, false));
        if (error is not null) throw new InvalidOperationException(error); }, "free-text override after choosing and saving structured account");
    var crossCurrency = (await With<IInvoiceService, Invoice?>(s => s.GetInvoiceByIdAsync(direct.Id)))!;
    crossCurrency.Currency = "CNY";
    foreach (var line in crossCurrency.Items) line.Currency = "CNY";
    await Rejected(async () => { var error = await Workflow(w => w.SavePreparedAsync(crossCurrency, false));
        if (error is not null) throw new InvalidOperationException(error); }, "currency change would replace saved explicit account");
    Check((await Snapshot(pi)).Snapshot.Bank?.AccountNumber == alternate.AccountNumber &&
          (await Snapshot(automatic)).Snapshot.Bank?.AccountNumber == primary.AccountNumber,
        "retirement and edits to defaults never rewrite earlier snapshots");

    CheckExports(pi, await Snapshot(pi), alternate.AccountNumber, "TEST-USD-1551", "PI-SYNTHETIC-01");
    CheckExports(converted, await Snapshot(converted), "TEST-USD-1551", alternate.AccountNumber, "INV-CONVERTED-SYNTHETIC");
    var legacy = SavedDocumentRender.From(await Snapshot(pi), "Previously entered manual payment text");
    Check(legacy.Context.Bank is null && legacy.Warning is not null, "manual payment override never emits a second structured footer");
    Console.WriteLine("PASS: invoice bank selection, conversion confirmation, and snapshot exports");

    void CheckExports(Invoice document, CompanySnapshotRenderData data, string expected, string excluded, string name)
    {
        var context = SavedDocumentRender.From(data, document.BankInformation).Context;
        using var pdf = new MemoryStream();
        using var xlsx = new MemoryStream();
        SalesDocumentPdfExporter.ExportInvoice(document, context, pdf);
        SalesDocumentXlsxExporter.ExportInvoice(document, context, xlsx);
        using var parsed = PdfDocument.Open(pdf.ToArray());
        var text = Regex.Replace(string.Concat(parsed.GetPages().SelectMany(p => p.Letters).Select(l => l.Value)), @"\s+", "");
        Check(text.Contains(expected, StringComparison.Ordinal) && !text.Contains(excluded, StringComparison.Ordinal),
            name + " PDF contains only saved destination");
        xlsx.Position = 0;
        using var workbook = new XLWorkbook(xlsx);
        var values = workbook.Worksheets.SelectMany(sheet => sheet.CellsUsed()).Where(cell => !cell.HasFormula)
            .Select(cell => cell.GetString()).ToArray();
        Check(values.Count(value => value == expected) == 1 && !values.Any(value => value.Contains(excluded, StringComparison.Ordinal)),
            name + " XLSX contains only saved destination");
        if (syntheticOutput is null) return;
        Directory.CreateDirectory(syntheticOutput);
        File.WriteAllBytes(Path.Combine(syntheticOutput, name + ".pdf"), pdf.ToArray());
        File.WriteAllBytes(Path.Combine(syntheticOutput, name + ".xlsx"), xlsx.ToArray());
    }

    CompanyBankAccount Account(string label, string currency, string number, bool active = true, bool isDefault = false)
        => new() { Label = label, Currency = currency, Beneficiary = company.Name, AccountNumber = number,
            BankName = "Example Bank", BankAddress = "1 Sample Street", SwiftCode = "TESTBANK",
            IsActive = active, IsDefault = isDefault };

    Invoice InvoiceDoc(string number, InvoiceType type, string currency = "USD")
    {
        var invoice = new Invoice { InvoiceNumber = number, InvoiceDate = new DateTime(2026, 1, 2),
            Currency = currency, ExchangeRate = 7m, Type = type, CustomerId = customerId, UserId = userId,
            CustomerNameSnapshot = "Example Buyer" };
        invoice.Items.Add(new InvoiceItem { ArticleName = "Sample goods", Quantity = 1m, Unit = "PCS",
            UnitPrice = 100m, Currency = currency, ExchangeRateSnapshot = 7m });
        return invoice;
    }

    Task<CompanySnapshotRenderData> Snapshot(Invoice invoice) => With<ICompanySnapshotReader, CompanySnapshotRenderData>(
        s => s.GetAsync(invoice.Type == InvoiceType.Proforma ? DocumentSourceType.ProformaInvoice : DocumentSourceType.CommercialInvoice, invoice.Id));
    Task<T> Workflow<T>(Func<IInvoiceWorkflow, Task<T>> run) => With(run);
    async Task<T> With<TService, T>(Func<TService, Task<T>> run) where TService : notnull
    {
        using var scope = provider.CreateScope();
        return await run(scope.ServiceProvider.GetRequiredService<TService>());
    }
    async Task WritePayment(Invoice invoice, Guid? selected, InvoicePaymentEdit edit, string? token = null)
    {
        var error = await Workflow(w => w.SavePreparedAsync(invoice, invoice.Id == 0,
            selectedBankAccountId: selected, bankConfirmationToken: token, paymentEdit: edit));
        if (error is not null) throw new InvalidOperationException(error);
    }
    async Task Save(Invoice invoice, Guid? selected = null)
    {
        var error = await Workflow(w => w.SavePreparedAsync(invoice, true, selectedBankAccountId: selected));
        if (error is not null) throw new InvalidOperationException(error);
    }
    Task<bool> EditProfile(Action<CompanyProfile> edit) => With<ICompanyProfileService, bool>(async s =>
    {
        var profile = (await s.GetAsync())!;
        edit(profile);
        await s.SaveAsync(profile);
        return true;
    });
    string Connection(string name) => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(folder, name), Pooling = false, ForeignKeys = true }.ToString();
}
finally { Directory.Delete(folder, recursive: true); }

static void Check(bool ok, string label)
{
    if (!ok) throw new Exception("FAIL: " + label);
    Console.WriteLine("PASS: " + label);
}
static async Task Rejected(Func<Task> action, string label, string? reason = null)
{
    try { await action(); }
    catch (InvalidOperationException e) when (reason is null || e.Message.Contains(reason, StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("PASS: rejected " + label); return; }
    throw new Exception("FAIL: accepted " + label);
}
