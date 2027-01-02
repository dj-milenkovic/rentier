using System.Globalization;
using Rentier.Desktop.Services;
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
using Rentier.Desktop.Dialogs;
using Rentier.Desktop.Resources;

namespace Rentier.Desktop.ViewModels;

public sealed class MailboxSettingsViewModel : BusyViewModelBase, IActivatableViewModel
{
    private readonly IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>> _queryHandler;
    private readonly ICommandHandler<AddMailboxCommand, Result<Guid, Error>> _addHandler;
    private readonly ICommandHandler<UpdateMailboxCommand, Result<VoidResult, Error>> _updateHandler;
    private readonly ICommandHandler<DeleteMailboxCommand, Result<VoidResult, Error>> _deleteHandler;
    private readonly ISequencer _scheduler;
    private readonly Func<string, string, string, string, Task<bool>> _confirmAction;

    private string _host = "imap.gmail.com";
    private int _port = 993;
    private string _username = string.Empty;
    private string _password = string.Empty;
    private MailboxItemViewModel? _selectedMailbox;
    private string? _successMessage;
    private bool _isEditMode;

    public string Host
    {
        get => _host;
        set => this.RaiseAndSetIfChanged(ref _host, value);
    }

    public int Port
    {
        get => _port;
        private set => this.RaiseAndSetIfChanged(ref _port, value);
    }

    public string Username
    {
        get => _username;
        set => this.RaiseAndSetIfChanged(ref _username, value);
    }

    public string Password
    {
        get => _password;
        private set => this.RaiseAndSetIfChanged(ref _password, value);
    }

    public MailboxItemViewModel? SelectedMailbox
    {
        get => _selectedMailbox;
        set => this.RaiseAndSetIfChanged(ref _selectedMailbox, value);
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

    public ObservableCollection<MailboxItemViewModel> Mailboxes { get; } = new();

    public ReactiveCommand<RxVoid, RxVoid> AddNewCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> SaveCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> DeleteCommand { get; }

    public ViewModelActivator Activator { get; } = new();

    private readonly ILocalizationService _loc;

    /// <summary>Resolves UI text in the user's language (neutral English without DI).</summary>
    private string T(string key) => _loc[key];

    public MailboxSettingsViewModel(
        IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>> queryHandler,
        ICommandHandler<AddMailboxCommand, Result<Guid, Error>> addHandler,
        ICommandHandler<UpdateMailboxCommand, Result<VoidResult, Error>> updateHandler,
        ICommandHandler<DeleteMailboxCommand, Result<VoidResult, Error>> deleteHandler,
        ISequencer? scheduler = null,
        Func<string, string, string, string, Task<bool>>? confirmAction = null,
        ILocalizationService? localization = null)
    {
        _loc = localization ?? LocalizationService.CreateEnglish();
        _queryHandler = queryHandler;
        _addHandler = addHandler;
        _updateHandler = updateHandler;
        _deleteHandler = deleteHandler;
        _scheduler = scheduler ?? RxSchedulers.MainThreadScheduler;
        _confirmAction = confirmAction ?? ConfirmDialogHelper.ShowAsync;

        AddNewCommand = ReactiveCommand.Create(OnAddNew);

        SaveCommand = ReactiveCommand.CreateFromTask(OnSaveAsync);

        var canDelete = this.WhenAnyValue(x => x.SelectedMailbox).Select(m => m != null);
        DeleteCommand = ReactiveCommand.CreateFromTask(OnDeleteAsync, canDelete);

        this.WhenAnyValue(x => x.SelectedMailbox)
            .Subscribe(selected =>
            {
                if (selected != null)
                {
                    Host = selected.Host;
                    Port = selected.Port;
                    Username = selected.Username;
                    Password = string.Empty;
                    IsEditMode = true;
                }
                else
                {
                    IsEditMode = false;
                }
            });

        this.WhenActivated((MultipleDisposable disposables) =>
        {
            Signal.FromAsync(async ct => { await LoadAsync(ct); return RxVoid.Default; })
                .ObserveOn(_scheduler)
                .Subscribe()
                .DisposeWith(disposables);
            AddNewCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
            SaveCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
            DeleteCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
        });
    }

    private void OnAddNew()
    {
        SelectedMailbox = null;
        Host = "imap.gmail.com";
        Port = 993;
        Username = string.Empty;
        Password = string.Empty;
        IsEditMode = false;
        ErrorMessage = null;
        SuccessMessage = null;
    }

    protected override void OnBusyStarting() => SuccessMessage = null;

    private Task OnSaveAsync(CancellationToken ct) =>
        RunBusyAsync(
            () => IsEditMode && SelectedMailbox is { } edited ? UpdateAsync(edited.Id, ct) : AddAsync(ct),
            savedId => ShowSavedMailboxAsync(savedId, ct));

    /// <summary>Saves the form over an existing mailbox; returns that mailbox's id.</summary>
    private async Task<Result<Guid, Error>> UpdateAsync(Guid mailboxId, CancellationToken ct)
    {
        var result = await _updateHandler.HandleAsync(
            new UpdateMailboxCommand(mailboxId, Host, Port, Username, Password), ct);
        return result.IsSuccess
            ? Result<Guid, Error>.Success(mailboxId)
            : Result<Guid, Error>.Failure(result.Error);
    }

    /// <summary>Saves the form as a new mailbox; returns the new mailbox's id.</summary>
    private Task<Result<Guid, Error>> AddAsync(CancellationToken ct) =>
        _addHandler.HandleAsync(new AddMailboxCommand(Host, Port, Username, Password), ct);

    /// <summary>
    /// Reloads the list and selects the saved mailbox, which puts the form in edit mode for it.
    /// The id is passed in because the reload's Clear() makes the ListBox deselect, so
    /// <see cref="SelectedMailbox"/> cannot be read afterwards. A failed reload is shown, and a new
    /// mailbox's form is reset so that a second Save cannot add it again.
    /// </summary>
    private async Task ShowSavedMailboxAsync(Guid savedId, CancellationToken ct)
    {
        var reloadError = await ReloadAsync(ct);
        SelectedMailbox = Mailboxes.FirstOrDefault(m => m.Id == savedId);
        Password = string.Empty;
        if (reloadError is not null && SelectedMailbox is null)
            OnAddNew();
        SuccessMessage = T(nameof(Strings.Mailboxes_SuccessMessage_Label));
        if (reloadError is not null)
            ErrorMessage = reloadError.Message;
    }

    private async Task OnDeleteAsync(CancellationToken ct)
    {
        if (SelectedMailbox is null) return;

        var confirmed = await _confirmAction(
            T(nameof(Strings.Mailbox_Delete_Title)),
            string.Format(CultureInfo.CurrentCulture, T(nameof(Strings.Mailbox_Delete_Message)), SelectedMailbox.Host),
            T(nameof(Strings.Common_Delete)),
            T(nameof(Strings.Common_Cancel)));
        if (!confirmed) return;

        var toRemove = SelectedMailbox;
        await RunBusyAsync(
            () => _deleteHandler.HandleAsync(new DeleteMailboxCommand(toRemove.Id), ct),
            _ =>
            {
                SelectedMailbox = null;
                Mailboxes.Remove(toRemove);
            });
    }

    private Task LoadAsync(CancellationToken ct = default) =>
        RunBusyAsync(() => _queryHandler.HandleAsync(new GetMailboxesQuery(), ct), ShowMailboxes);

    private void ShowMailboxes(IReadOnlyList<MailboxDto> mailboxes)
    {
        Mailboxes.Clear();
        foreach (var dto in mailboxes)
            Mailboxes.Add(MailboxItemViewModel.From(dto));
    }

    /// <summary>Refreshes <see cref="Mailboxes"/>; returns the error when the query failed.</summary>
    private async Task<Error?> ReloadAsync(CancellationToken ct = default)
    {
        var result = await _queryHandler.HandleAsync(new GetMailboxesQuery(), ct);
        if (!result.IsSuccess)
            return result.Error;

        ShowMailboxes(result.Value);
        return null;
    }
}
