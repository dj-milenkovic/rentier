using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests;

public class MailboxSettingsViewModelTests
{
    private static IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>> MockQuery()
        => Substitute.For<IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>>();

    private static ICommandHandler<AddMailboxCommand, Result<Guid, Error>> MockAdd()
        => Substitute.For<ICommandHandler<AddMailboxCommand, Result<Guid, Error>>>();

    private static ICommandHandler<UpdateMailboxCommand, Result<VoidResult, Error>> MockUpdate()
        => Substitute.For<ICommandHandler<UpdateMailboxCommand, Result<VoidResult, Error>>>();

    private static ICommandHandler<DeleteMailboxCommand, Result<VoidResult, Error>> MockDelete()
        => Substitute.For<ICommandHandler<DeleteMailboxCommand, Result<VoidResult, Error>>>();

    private static MailboxSettingsViewModel CreateVm(
        IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>? query = null,
        ICommandHandler<AddMailboxCommand, Result<Guid, Error>>? add = null,
        ICommandHandler<UpdateMailboxCommand, Result<VoidResult, Error>>? update = null,
        ICommandHandler<DeleteMailboxCommand, Result<VoidResult, Error>>? delete = null)
        => new(
            query ?? MockQuery(),
            add ?? MockAdd(),
            update ?? MockUpdate(),
            delete ?? MockDelete(),
            ImmediateSequencer.Instance,
            confirmAction: (_, _, _, _) => Task.FromResult(true));

    private static MailboxDto MakeDto(string host = "imap.example.com", int port = 993, string username = "user@example.com")
        => new(Guid.NewGuid(), host, port, username, null, null);

    [Fact]
    public void WhenActivated_NoMailboxes_MailboxesCollectionIsEmpty()
    {
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto>()));

        var vm = CreateVm(query: query);
        using var _ = vm.Activator.Activate();

        vm.Mailboxes.Count.Should().Be(0);
        vm.ErrorMessage.Should().BeNullOrEmpty();
    }

    [Fact]
    public void WhenActivated_TwoMailboxes_PopulatesCollection()
    {
        var dto1 = MakeDto("imap.host1.com");
        var dto2 = MakeDto("imap.host2.com");

        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(
                new List<MailboxDto> { dto1, dto2 }));

        var vm = CreateVm(query: query);
        using var _ = vm.Activator.Activate();

        vm.Mailboxes.Count.Should().Be(2);
        vm.Mailboxes[0].DisplayName.Should().Contain("imap.host1.com");
        vm.Mailboxes[1].DisplayName.Should().Contain("imap.host2.com");
    }

    [Fact]
    public void SelectMailbox_PopulatesFormFields()
    {
        var dto = MakeDto("imap.test.com", 143, "test@example.com");

        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(
                new List<MailboxDto> { dto }));

        var vm = CreateVm(query: query);
        using var _ = vm.Activator.Activate();

        vm.SelectedMailbox = vm.Mailboxes[0];

        vm.Host.Should().Be("imap.test.com");
        vm.Port.Should().Be(143);
        vm.Username.Should().Be("test@example.com");
        vm.Password.Should().BeEmpty();
        vm.IsEditMode.Should().BeTrue();
    }

    [Fact]
    public void AddNewCommand_Execute_ResetsFormAndClearsSelection()
    {
        var dto = MakeDto();
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(
                new List<MailboxDto> { dto }));

        var vm = CreateVm(query: query);
        using var _ = vm.Activator.Activate();
        vm.SelectedMailbox = vm.Mailboxes[0];

        vm.AddNewCommand.Execute().Subscribe();

        vm.SelectedMailbox.Should().BeNull();
        vm.Host.Should().Be("imap.gmail.com");
        vm.Port.Should().Be(993);
        vm.IsEditMode.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCommand_NewMode_CallsAddHandlerAndRefreshesList()
    {
        var newId = Guid.NewGuid();
        var addedDto = new MailboxDto(newId, "imap.new.com", 993, "new@example.com", null, null);

        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(
                Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto>()),
                Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { addedDto }));

        var add = MockAdd();
        add.HandleAsync(Arg.Any<AddMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(newId));

        var vm = CreateVm(query: query, add: add);
        using var _ = vm.Activator.Activate();

        vm.Host = "imap.new.com";
        vm.Username = "new@example.com";

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await add.Received(1).HandleAsync(Arg.Any<AddMailboxCommand>(), Arg.Any<CancellationToken>());
        await query.Received(2).HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveCommand_EditMode_CallsUpdateHandler()
    {
        var dto = MakeDto();
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { dto }));

        var update = MockUpdate();
        update.HandleAsync(Arg.Any<UpdateMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var add = MockAdd();

        var vm = CreateVm(query: query, add: add, update: update);
        using var _ = vm.Activator.Activate();
        vm.SelectedMailbox = vm.Mailboxes[0];
        vm.IsEditMode = true;

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await update.Received(1).HandleAsync(Arg.Any<UpdateMailboxCommand>(), Arg.Any<CancellationToken>());
        await add.DidNotReceive().HandleAsync(Arg.Any<AddMailboxCommand>(), Arg.Any<CancellationToken>());
    }

    private static async Task<MailboxSettingsViewModel> AddSavedMailboxAsync(Guid newId)
    {
        var addedDto = new MailboxDto(newId, "imap.new.com", 993, "new@example.com", null, null);
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(
                Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto>()),
                Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { addedDto }));
        var add = MockAdd();
        add.HandleAsync(Arg.Any<AddMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(newId));
        var vm = CreateVm(query: query, add: add);
        vm.Activator.Activate();
        vm.Host = "imap.new.com";
        vm.Username = "new@example.com";

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        return vm;
    }

    private static async Task<(MailboxSettingsViewModel Vm, ICommandHandler<UpdateMailboxCommand, Result<VoidResult, Error>> Update, MailboxDto Edited)>
        EditSavedMailboxAsync()
    {
        var edited = MakeDto(host: "imap.edited.com");
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { MakeDto(), edited }));
        var update = MockUpdate();
        update.HandleAsync(Arg.Any<UpdateMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));
        var vm = CreateVm(query: query, update: update);
        vm.Activator.Activate();
        vm.SelectedMailbox = vm.Mailboxes[1];

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        return (vm, update, edited);
    }

    [Fact]
    public async Task SaveCommand_NewModeSucceeds_SelectsAddedMailbox()
    {
        var newId = Guid.NewGuid();

        var vm = await AddSavedMailboxAsync(newId);

        vm.SelectedMailbox!.Id.Should().Be(newId);
    }

    [Fact]
    public async Task SaveCommand_NewModeSucceeds_SwitchesToEditMode()
    {
        var vm = await AddSavedMailboxAsync(Guid.NewGuid());

        vm.IsEditMode.Should().BeTrue();
    }

    [Fact]
    public async Task SaveCommand_NewModeSucceeds_ShowsSuccessMessage()
    {
        var vm = await AddSavedMailboxAsync(Guid.NewGuid());

        vm.SuccessMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task SaveCommand_EditModeSucceeds_SendsSelectedMailboxId()
    {
        var (_, update, edited) = await EditSavedMailboxAsync();

        await update.Received(1).HandleAsync(
            Arg.Is<UpdateMailboxCommand>(c => c!.Id == edited.Id), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveCommand_EditModeSucceeds_ReselectsEditedMailbox()
    {
        var (vm, _, edited) = await EditSavedMailboxAsync();

        vm.SelectedMailbox!.Id.Should().Be(edited.Id);
    }

    [Fact]
    public async Task SaveCommand_EditModeSucceeds_ShowsSuccessMessage()
    {
        var (vm, _, _) = await EditSavedMailboxAsync();

        vm.SuccessMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void DeleteCommand_CanExecute_OnlyWhenMailboxSelected()
    {
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { MakeDto() }));

        var vm = CreateVm(query: query);
        using var _ = vm.Activator.Activate();

        bool canExecuteWhenNull = false;
        bool canExecuteWhenSet = false;

        vm.DeleteCommand.CanExecute.Take(1).Subscribe(v => canExecuteWhenNull = v);
        canExecuteWhenNull.Should().BeFalse();

        vm.SelectedMailbox = vm.Mailboxes[0];
        vm.DeleteCommand.CanExecute.Take(1).Subscribe(v => canExecuteWhenSet = v);
        canExecuteWhenSet.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteCommand_Executes_RemovesFromCollection()
    {
        var dto = MakeDto();
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { dto }));

        var delete = MockDelete();
        delete.HandleAsync(Arg.Any<DeleteMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var vm = CreateVm(query: query, delete: delete);
        using var _ = vm.Activator.Activate();
        vm.SelectedMailbox = vm.Mailboxes[0];

        await vm.DeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.Mailboxes.Count.Should().Be(0);
    }

    [Fact]
    public async Task SaveCommand_WhenHandlerFailsInEditMode_SetsErrorMessage()
    {
        var dto = MakeDto();
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { dto }));

        var update = MockUpdate();
        update.HandleAsync(Arg.Any<UpdateMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(new Error("ERR_UPDATE", "Save failed")));

        var vm = CreateVm(query: query, update: update);
        using var _ = vm.Activator.Activate();
        vm.SelectedMailbox = vm.Mailboxes[0];

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Save failed");
    }

    [Fact]
    public async Task SaveCommand_WhenHandlerFailsInAddMode_SetsErrorMessage()
    {
        var add = MockAdd();
        add.HandleAsync(Arg.Any<AddMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Failure(new Error("ERR_ADD", "Add failed")));

        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto>()));

        var vm = CreateVm(query: query, add: add);
        using var _ = vm.Activator.Activate();

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Add failed");
    }

    [Fact]
    public async Task DeleteCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var dto = MakeDto();
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto> { dto }));

        var delete = MockDelete();
        delete.HandleAsync(Arg.Any<DeleteMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(new Error("ERR_DELETE", "Delete failed")));

        var vm = CreateVm(query: query, delete: delete);
        using var _ = vm.Activator.Activate();
        vm.SelectedMailbox = vm.Mailboxes[0];

        await vm.DeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Delete failed");
    }

    [Fact]
    public void LoadAsync_WhenHandlerFails_SetsErrorMessage()
    {
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Failure(new Error("ERR_LOAD", "Load failed")));

        var vm = CreateVm(query: query);
        using var _ = vm.Activator.Activate();

        vm.ErrorMessage.Should().Be("Load failed");
    }

    private static IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>> QueryFailingAfterFirstLoad(
        params MailboxDto[] stored)
    {
        var query = MockQuery();
        query.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(
                Result<IReadOnlyList<MailboxDto>, Error>.Success(stored),
                Result<IReadOnlyList<MailboxDto>, Error>.Failure(new Error("ERR_LOAD", "Reload failed")));
        return query;
    }

    private static async Task<MailboxSettingsViewModel> EditWithFailedReloadAsync()
    {
        var update = MockUpdate();
        update.HandleAsync(Arg.Any<UpdateMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));
        var vm = CreateVm(query: QueryFailingAfterFirstLoad(MakeDto()), update: update);
        vm.Activator.Activate();
        vm.SelectedMailbox = vm.Mailboxes.Single();
        vm.Host = "imap.typed.com";
        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        return vm;
    }

    [Fact]
    public void Load_RepositoryThrows_ShowsError()
    {
        var repository = Substitute.For<IMailboxRepository>();
        repository.GetAllAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Database is locked"));
        var vm = CreateVm(query: new GetMailboxesQueryHandler(
            repository, NullLogger<GetMailboxesQueryHandler>.Instance));

        using var _ = vm.Activator.Activate();

        vm.ErrorMessage.Should().Be("Database is locked");
    }

    [Fact]
    public async Task SaveCommand_SavedButReloadFails_ShowsError()
    {
        var vm = await EditWithFailedReloadAsync();

        vm.ErrorMessage.Should().Be("Reload failed");
    }

    [Fact]
    public async Task SaveCommand_SavedButReloadFails_KeepsTypedValues()
    {
        var vm = await EditWithFailedReloadAsync();

        vm.Host.Should().Be("imap.typed.com");
    }

    [Fact]
    public async Task SaveCommand_AddedButReloadFails_ResetsForm()
    {
        var add = MockAdd();
        add.HandleAsync(Arg.Any<AddMailboxCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(Guid.NewGuid()));
        var vm = CreateVm(query: QueryFailingAfterFirstLoad(), add: add);
        vm.Activator.Activate();
        vm.Username = "new@example.com";

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.Username.Should().BeEmpty();
    }
}
