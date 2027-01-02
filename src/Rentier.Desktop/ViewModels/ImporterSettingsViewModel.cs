using System.Globalization;
using System.Collections.ObjectModel;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Signals;
using ReactiveUI.Primitives.Disposables;
using Rentier.Desktop.Extensions;
using ReactiveUI;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Domain.Enums;

namespace Rentier.Desktop.ViewModels;

public sealed class ImporterSettingsViewModel : BusyViewModelBase, IActivatableViewModel
{
    private readonly ImporterSettingsHandlers _handlers;
    private readonly ISequencer _scheduler;
    private readonly IConfirmationService _confirmation;

    private string _displayName = string.Empty;
    private ReportType _reportType = ReportType.IbkrCsv;
    private TaxpayerProfileDto? _selectedProfile;
    private MailboxDto? _selectedMailbox;
    private string _fromFilter = string.Empty;
    private string _subjectFilter = string.Empty;
    private string _attachmentRegex = string.Empty;
    private string _paymentNotes = string.Empty;
    private string _expectedAccountIds = string.Empty;

    private ImporterItemViewModel? _selectedImporter;
    private string? _successMessage;
    private bool _isEditMode;
    private bool _isLoaded;
    private string? _saveBlockedNotice;

    public string DisplayName
    {
        get => _displayName;
        set => this.RaiseAndSetIfChanged(ref _displayName, value);
    }

    public ReportType ReportType
    {
        get => _reportType;
        set => this.RaiseAndSetIfChanged(ref _reportType, value);
    }

    public TaxpayerProfileDto? SelectedProfile
    {
        get => _selectedProfile;
        set => this.RaiseAndSetIfChanged(ref _selectedProfile, value);
    }

    public MailboxDto? SelectedMailbox
    {
        get => _selectedMailbox;
        set => this.RaiseAndSetIfChanged(ref _selectedMailbox, value);
    }

    public string FromFilter
    {
        get => _fromFilter;
        set => this.RaiseAndSetIfChanged(ref _fromFilter, value);
    }

    public string SubjectFilter
    {
        get => _subjectFilter;
        set => this.RaiseAndSetIfChanged(ref _subjectFilter, value);
    }

    public string AttachmentRegex
    {
        get => _attachmentRegex;
        set => this.RaiseAndSetIfChanged(ref _attachmentRegex, value);
    }

    public string PaymentNotes
    {
        get => _paymentNotes;
        set => this.RaiseAndSetIfChanged(ref _paymentNotes, value);
    }

    public string ExpectedAccountIds
    {
        get => _expectedAccountIds;
        set => this.RaiseAndSetIfChanged(ref _expectedAccountIds, value);
    }

    public ImporterItemViewModel? SelectedImporter
    {
        get => _selectedImporter;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedImporter, value);
            if (value != null)
                PopulateFormFromDto(value.Dto);
            else
                ClearForm();
        }
    }

    public string? SuccessMessage
    {
        get => _successMessage;
        private set => this.RaiseAndSetIfChanged(ref _successMessage, value);
    }

    public bool IsEditMode
    {
        get => _isEditMode;
        set => this.RaiseAndSetIfChanged(ref _isEditMode, value);
    }

    /// <summary>True only when the profile, mailboxes and importer list are all current; Save is disabled otherwise.</summary>
    public bool IsLoaded
    {
        get => _isLoaded;
        private set => this.RaiseAndSetIfChanged(ref _isLoaded, value);
    }

    /// <summary>Why Save is blocked after a failed load, or null; only the next page load clears it.</summary>
    public string? SaveBlockedNotice
    {
        get => _saveBlockedNotice;
        private set => this.RaiseAndSetIfChanged(ref _saveBlockedNotice, value);
    }

    public ObservableCollection<ImporterItemViewModel> ImporterItems { get; } = new();
    public ObservableCollection<TaxpayerProfileDto> AvailableProfiles { get; } = new();
    public ObservableCollection<MailboxDto> AvailableMailboxes { get; } = new();
    public IEnumerable<ReportType> AvailableReportTypes { get; } = Enum.GetValues<ReportType>();

    public ReactiveCommand<RxVoid, RxVoid> AddNewCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> SaveCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> DeleteCommand { get; }

    public ViewModelActivator Activator { get; } = new();

    private readonly ILocalizationService _loc;

    /// <summary>Resolves UI text in the user's language (neutral English without DI).</summary>
    private string T(string key) => _loc[key];

    public ImporterSettingsViewModel(
        ImporterSettingsHandlers handlers,
        IConfirmationService confirmation,
        ISequencer? scheduler = null,
        ILocalizationService? localization = null)
    {
        _loc = localization ?? LocalizationService.CreateEnglish();
        _handlers = handlers;
        _scheduler = scheduler ?? RxSchedulers.MainThreadScheduler;
        _confirmation = confirmation;

        AddNewCommand = ReactiveCommand.Create(OnAddNew);
        SaveCommand = ReactiveCommand.CreateFromTask(OnSaveAsync, this.WhenAnyValue(x => x.IsLoaded));
        DeleteCommand = ReactiveCommand.CreateFromTask(
            OnDeleteAsync,
            this.WhenAnyValue(x => x.SelectedImporter, x => x.IsEditMode,
                (s, e) => s != null && e));

        this.WhenActivated((MultipleDisposable disposables) =>
        {
            Signal.FromAsync(async ct => { await LoadAsync(ct); return RxVoid.Default; })
                .ObserveOn(_scheduler)
                .Subscribe()
                .DisposeWith(disposables);
            SaveCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
            DeleteCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
        });
    }

    private void PopulateFormFromDto(ImporterDto dto)
    {
        DisplayName = dto.DisplayName;
        ReportType = dto.ReportType;
        SelectedProfile = AvailableProfiles.FirstOrDefault(p => p.Id == dto.TaxpayerProfileId);
        SelectedMailbox = AvailableMailboxes.FirstOrDefault(m => m.Id == dto.MailboxId);
        FromFilter = dto.FromFilter;
        SubjectFilter = dto.SubjectFilter;
        AttachmentRegex = dto.AttachmentRegex;
        PaymentNotes = dto.PaymentNotes;
        ExpectedAccountIds = dto.ExpectedAccountIds;
        IsEditMode = true;
    }

    private void ClearForm()
    {
        DisplayName = string.Empty;
        ReportType = ReportType.IbkrCsv;
        SelectedProfile = null;
        SelectedMailbox = null;
        FromFilter = string.Empty;
        SubjectFilter = string.Empty;
        AttachmentRegex = string.Empty;
        PaymentNotes = string.Empty;
        ExpectedAccountIds = string.Empty;
        IsEditMode = false;
        ErrorMessage = null;
        SuccessMessage = null;
    }

    private void OnAddNew()
    {
        _selectedImporter = null;
        this.RaisePropertyChanged(nameof(SelectedImporter));
        ClearForm();
    }

    protected override void OnBusyStarting() => SuccessMessage = null;

    private Task OnSaveAsync(CancellationToken ct) =>
        RunBusyAsync(
            () => IsEditMode && SelectedImporter is { } edited ? UpdateAsync(edited.Id, ct) : AddAsync(ct),
            savedId => ReloadReselectAndPopulateAsync(savedId, ct));

    /// <summary>Saves the form over an existing importer; returns that importer's id.</summary>
    private async Task<Result<Guid, Error>> UpdateAsync(Guid importerId, CancellationToken ct)
    {
        var result = await _handlers.UpdateImporter.HandleAsync(
            new UpdateImporterCommand(
                importerId,
                DisplayName,
                ReportType,
                SelectedProfile?.Id,
                SelectedMailbox?.Id,
                FromFilter,
                SubjectFilter,
                AttachmentRegex,
                PaymentNotes,
                ExpectedAccountIds),
            ct);
        return result.IsSuccess
            ? Result<Guid, Error>.Success(importerId)
            : Result<Guid, Error>.Failure(Localized(result.Error));
    }

    /// <summary>Saves the form as a new importer; returns the new importer's id.</summary>
    private async Task<Result<Guid, Error>> AddAsync(CancellationToken ct)
    {
        var result = await _handlers.AddImporter.HandleAsync(
            new AddImporterCommand(
                DisplayName,
                ReportType,
                SelectedProfile?.Id,
                SelectedMailbox?.Id,
                FromFilter,
                SubjectFilter,
                AttachmentRegex,
                PaymentNotes,
                ExpectedAccountIds),
            ct);
        return result.IsSuccess ? result : Result<Guid, Error>.Failure(Localized(result.Error));
    }

    /// <summary>Gives an expected-accounts validation error its text in the user's language.</summary>
    private Error Localized(Error error) => error.Code switch
    {
        ErrorCodes.IMPORTER_VALIDATION_INVALID_ACCOUNT_ID =>
            error with { Message = T(nameof(Strings.Importers_ExpectedAccounts_Error_Invalid)) },
        ErrorCodes.IMPORTER_VALIDATION_TOO_MANY_ACCOUNTS =>
            error with { Message = T(nameof(Strings.Importers_ExpectedAccounts_Error_TooMany)) },
        _ => error,
    };

    /// <summary>Shared post-save flow for both add and edit: reload the importer list,
    /// reselect the saved item, and repopulate the form (or clear it if it vanished). A failed
    /// reload keeps the form as typed, because the listed item is stale.</summary>
    private async Task ReloadReselectAndPopulateAsync(Guid savedId, CancellationToken ct)
    {
        var reloadError = await ReloadImportersAsync(ct);
        _selectedImporter = ImporterItems.FirstOrDefault(i => i.Id == savedId);
        this.RaisePropertyChanged(nameof(SelectedImporter));
        if (_selectedImporter is null)
            ClearForm();
        else if (reloadError is null)
            PopulateFormFromDto(_selectedImporter.Dto);
        SuccessMessage = T(nameof(Strings.Importers_Saved_Confirmation));
        if (reloadError is not null)
            ErrorMessage = reloadError.Message;
    }

    private async Task OnDeleteAsync(CancellationToken ct)
    {
        if (SelectedImporter is null) return;

        var confirmed = await _confirmation.ConfirmAsync(new ConfirmationRequest(
            T(nameof(Strings.Importer_Delete_Title)),
            string.Format(CultureInfo.CurrentCulture, T(nameof(Strings.Importer_Delete_Message)), SelectedImporter.DisplayName),
            T(nameof(Strings.Common_Delete)),
            T(nameof(Strings.Common_Cancel))));
        if (!confirmed) return;

        var importerId = SelectedImporter.Id;
        await RunBusyAsync(
            () => _handlers.DeleteImporter.HandleAsync(new DeleteImporterCommand(importerId), ct),
            async _ =>
            {
                var reloadError = await ReloadImportersAsync(ct);
                OnAddNew();
                if (reloadError is not null)
                    ErrorMessage = reloadError.Message;
            });
    }

    /// <summary>
    /// Loads the profile and mailboxes before the importer list, so no importer can be shown
    /// without its links. Save stays blocked unless all three succeed.
    /// </summary>
    private Task LoadAsync(CancellationToken ct = default) =>
        RunBusyAsync(async () =>
        {
            IsLoaded = false;
            SaveBlockedNotice = null;
            var profileError = await ReloadProfilesAsync(ct);
            var mailboxesError = await ReloadMailboxesAsync(ct);
            if (SelectedImporter is not null)
                SelectedImporter = null;
            var importersError = await ReloadImportersAsync(ct);
            var lookupsLoaded = profileError is null && mailboxesError is null;
            if (!lookupsLoaded)
                SaveBlockedNotice = T(nameof(Strings.Importers_Error_LookupLoadFailed));
            IsLoaded = lookupsLoaded && importersError is null;
            ErrorMessage = JoinMessages(profileError, mailboxesError, importersError);
        });

    private static string? JoinMessages(params Error?[] errors)
    {
        var messages = errors.OfType<Error>().Select(e => e.Message).Distinct().ToList();
        return messages.Count == 0 ? null : string.Join(Environment.NewLine, messages);
    }

    /// <summary>Refreshes <see cref="AvailableProfiles"/>; returns the error when the query failed.</summary>
    private async Task<Error?> ReloadProfilesAsync(CancellationToken ct)
    {
        var result = await _handlers.GetProfile.HandleAsync(new GetTaxpayerProfileQuery(), ct);
        if (!result.IsSuccess)
            return result.Error;

        if (result.Value is not null)
        {
            AvailableProfiles.Clear();
            AvailableProfiles.Add(result.Value);
        }

        return null;
    }

    /// <summary>Refreshes <see cref="AvailableMailboxes"/>; returns the error when the query failed.</summary>
    private async Task<Error?> ReloadMailboxesAsync(CancellationToken ct)
    {
        var result = await _handlers.GetMailboxes.HandleAsync(new GetMailboxesQuery(), ct);
        if (!result.IsSuccess)
            return result.Error;

        AvailableMailboxes.Clear();
        foreach (var dto in result.Value)
            AvailableMailboxes.Add(dto);
        return null;
    }

    /// <summary>
    /// Refreshes <see cref="ImporterItems"/>; returns the error when the query failed. A failure
    /// blocks Save until the page loads again.
    /// </summary>
    private async Task<Error?> ReloadImportersAsync(CancellationToken ct = default)
    {
        var result = await _handlers.GetImporters.HandleAsync(new GetImportersQuery(), ct);
        if (!result.IsSuccess)
        {
            IsLoaded = false;
            SaveBlockedNotice ??= T(nameof(Strings.Importers_Error_ListLoadFailed));
            return result.Error;
        }

        ImporterItems.Clear();
        foreach (var dto in result.Value)
            ImporterItems.Add(ImporterItemViewModel.From(dto));
        return null;
    }
}
