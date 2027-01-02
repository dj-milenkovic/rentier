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
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using Xunit;

namespace Rentier.UnitTests;

public sealed class ImporterSettingsViewModelTests
{
    private static IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>> MockGetImporters()
        => Substitute.For<IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>>();

    private static IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> MockGetProfile()
        => Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();

    private static IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>> MockGetMailboxes()
        => Substitute.For<IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>>();

    private static ICommandHandler<AddImporterCommand, Result<Guid, Error>> MockAdd()
        => Substitute.For<ICommandHandler<AddImporterCommand, Result<Guid, Error>>>();

    private static ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>> MockUpdate()
        => Substitute.For<ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>>>();

    private static ICommandHandler<DeleteImporterCommand, Result<VoidResult, Error>> MockDelete()
        => Substitute.For<ICommandHandler<DeleteImporterCommand, Result<VoidResult, Error>>>();

    private static ImporterSettingsViewModel CreateVm(
        IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>? getImporters = null,
        IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>? getProfile = null,
        IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>? getMailboxes = null,
        ICommandHandler<AddImporterCommand, Result<Guid, Error>>? add = null,
        ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>>? update = null,
        ICommandHandler<DeleteImporterCommand, Result<VoidResult, Error>>? delete = null,
        IConfirmationService? confirmation = null,
        ILocalizationService? localization = null)
    {
        if (getImporters == null)
        {
            getImporters = MockGetImporters();
            getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
                .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Success(new List<ImporterDto>().AsReadOnly()));
        }

        if (getProfile == null)
        {
            getProfile = MockGetProfile();
            getProfile.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
                .Returns(Result<TaxpayerProfileDto?, Error>.Success(null));
        }

        if (getMailboxes == null)
        {
            getMailboxes = MockGetMailboxes();
            getMailboxes.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
                .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(new List<MailboxDto>().AsReadOnly()));
        }

        return new ImporterSettingsViewModel(
            new ImporterSettingsHandlers(
                getImporters, getProfile, getMailboxes,
                add ?? MockAdd(),
                update ?? MockUpdate(),
                delete ?? MockDelete()),
            confirmation ?? DesktopTestDoubles.Confirmation(true),
            ImmediateSequencer.Instance,
            localization);
    }

    private static ImporterDto MakeImporterDto(string name = "Test Importer", string expectedAccounts = "") =>
        new(Guid.NewGuid(), name, ReportType.IbkrCsv, null, null, "from@x.com", "Subject", @"\d+", "Notes", expectedAccounts);

    [Fact]
    public void WhenActivated_NoImporters_ImporterItemsIsEmpty()
    {
        var vm = CreateVm();

        using var activation = vm.Activator.Activate();

        vm.ImporterItems.Should().BeEmpty();
    }

    [Fact]
    public void WhenActivated_LoadsAvailableMailboxes()
    {
        var dto1 = new MailboxDto(Guid.NewGuid(), "imap1.example.com", 993, "user1@example.com", null, null);
        var dto2 = new MailboxDto(Guid.NewGuid(), "imap2.example.com", 993, "user2@example.com", null, null);

        var getMailboxes = MockGetMailboxes();
        getMailboxes.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<MailboxDto>, Error>.Success(
                new List<MailboxDto> { dto1, dto2 }.AsReadOnly()));

        var vm = CreateVm(getMailboxes: getMailboxes);

        using var activation = vm.Activator.Activate();

        vm.AvailableMailboxes.Should().HaveCount(2);
    }

    [Fact]
    public void WhenActivated_LoadsAvailableProfiles()
    {
        var profile = new TaxpayerProfileDto(Guid.NewGuid(), "1234567890123", "John Doe", "123 St", "BEO", null, null);

        var getProfile = MockGetProfile();
        getProfile.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<TaxpayerProfileDto?, Error>.Success(profile));

        var vm = CreateVm(getProfile: getProfile);

        using var activation = vm.Activator.Activate();

        vm.AvailableProfiles.Should().HaveCount(1);
    }

    [Fact]
    public void SelectImporter_PopulatesFormFields()
    {
        var dto = MakeImporterDto("My Importer");
        var vm = CreateVm();

        var item = ImporterItemViewModel.From(dto);
        vm.ImporterItems.Add(item);

        vm.SelectedImporter = item;

        vm.DisplayName.Should().Be(dto.DisplayName);
        vm.ReportType.Should().Be(dto.ReportType);
        vm.FromFilter.Should().Be(dto.FromFilter);
        vm.SubjectFilter.Should().Be(dto.SubjectFilter);
        vm.AttachmentRegex.Should().Be(dto.AttachmentRegex);
        vm.PaymentNotes.Should().Be(dto.PaymentNotes);
    }

    [Fact]
    public void AddNewCommand_ClearsFormAndSetsEditModeFalse()
    {
        var dto = MakeImporterDto();
        var vm = CreateVm();

        var item = ImporterItemViewModel.From(dto);
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;
        vm.DisplayName = "Some name";

        vm.AddNewCommand.Execute().Subscribe();

        vm.DisplayName.Should().Be(string.Empty);
        vm.IsEditMode.Should().BeFalse();
        vm.SelectedImporter.Should().BeNull();
    }

    [Fact]
    public async Task SaveCommand_NewImporter_CallsAddHandler()
    {
        var newId = Guid.NewGuid();
        var addHandler = MockAdd();
        addHandler.HandleAsync(Arg.Any<AddImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(newId));

        var getImporters = MockGetImporters();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Success(new List<ImporterDto>().AsReadOnly()));

        var updateHandler = MockUpdate();
        var vm = CreateVm(getImporters: getImporters, add: addHandler, update: updateHandler);
        vm.DisplayName = "New Importer";
        vm.IsEditMode = false;

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await addHandler.Received(1).HandleAsync(Arg.Any<AddImporterCommand>(), Arg.Any<CancellationToken>());
        await updateHandler.DidNotReceive().HandleAsync(Arg.Any<UpdateImporterCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveCommand_EditMode_CallsUpdateHandler()
    {
        var dto = MakeImporterDto("Test");
        var updateHandler = MockUpdate();
        updateHandler.HandleAsync(Arg.Any<UpdateImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getImporters = MockGetImporters();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Success(new List<ImporterDto>().AsReadOnly()));

        var addHandler = MockAdd();
        var vm = CreateVm(getImporters: getImporters, add: addHandler, update: updateHandler);

        var item = ImporterItemViewModel.From(dto);
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await updateHandler.Received(1).HandleAsync(Arg.Any<UpdateImporterCommand>(), Arg.Any<CancellationToken>());
        await addHandler.DidNotReceive().HandleAsync(Arg.Any<AddImporterCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void DeleteCommand_CanExecute_OnlyWhenImporterSelectedAndEditMode()
    {
        var vm = CreateVm();

        bool canExecuteInitial = false;
        vm.DeleteCommand.CanExecute.Subscribe(v => canExecuteInitial = v);
        canExecuteInitial.Should().BeFalse();

        var dto = MakeImporterDto();
        var item = ImporterItemViewModel.From(dto);
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        bool canExecuteAfterSelect = false;
        vm.DeleteCommand.CanExecute.Subscribe(v => canExecuteAfterSelect = v);
        canExecuteAfterSelect.Should().BeTrue();
    }

    [Fact]
    public async Task SaveCommand_EditMode_RepopulatesAllFieldsFromRefreshedDto()
    {
        var profileId = Guid.NewGuid();
        var mailboxId = Guid.NewGuid();
        var importerId = Guid.NewGuid();

        var refreshedDto = new ImporterDto(
            importerId, "Refreshed Name", ReportType.IbkrCsv,
            profileId, mailboxId,
            "fresh@x.com", "Fresh Subject", @"fresh\d+", "Fresh Notes", "");

        var updateHandler = MockUpdate();
        updateHandler.HandleAsync(Arg.Any<UpdateImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getImporters = MockGetImporters();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Success(
                new List<ImporterDto> { refreshedDto }.AsReadOnly()));

        var vm = CreateVm(getImporters: getImporters, update: updateHandler);

        var profile = new TaxpayerProfileDto(profileId, "1234567890123", "John Doe", "123 St", "BEO", null, null);
        var mailbox = new MailboxDto(mailboxId, "imap.example.com", 993, "user@example.com", null, null);
        vm.AvailableProfiles.Add(profile);
        vm.AvailableMailboxes.Add(mailbox);

        var originalDto = new ImporterDto(importerId, "Old Name", ReportType.IbkrCsv,
            null, null, "old@x.com", "Old Subject", "old", "Old Notes", "");
        var item = ImporterItemViewModel.From(originalDto);
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.DisplayName.Should().Be(refreshedDto.DisplayName);
        vm.ReportType.Should().Be(refreshedDto.ReportType);
        vm.SelectedProfile.Should().Be(profile);
        vm.SelectedMailbox.Should().Be(mailbox);
        vm.FromFilter.Should().Be(refreshedDto.FromFilter);
        vm.SubjectFilter.Should().Be(refreshedDto.SubjectFilter);
        vm.AttachmentRegex.Should().Be(refreshedDto.AttachmentRegex);
        vm.PaymentNotes.Should().Be(refreshedDto.PaymentNotes);
    }

    [Fact]
    public async Task SaveCommand_AddMode_RepopulatesAllFieldsFromRefreshedDto()
    {
        var profileId = Guid.NewGuid();
        var mailboxId = Guid.NewGuid();
        var newId = Guid.NewGuid();

        var savedDto = new ImporterDto(
            newId, "Saved Importer", ReportType.IbkrCsv,
            profileId, mailboxId,
            "new@x.com", "New Subject", @"new\d+", "New Notes", "");

        var addHandler = MockAdd();
        addHandler.HandleAsync(Arg.Any<AddImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(newId));

        var getImporters = MockGetImporters();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Success(
                new List<ImporterDto> { savedDto }.AsReadOnly()));

        var vm = CreateVm(getImporters: getImporters, add: addHandler);

        var profile = new TaxpayerProfileDto(profileId, "1234567890123", "John Doe", "123 St", "BEO", null, null);
        var mailbox = new MailboxDto(mailboxId, "imap.example.com", 993, "user@example.com", null, null);
        vm.AvailableProfiles.Add(profile);
        vm.AvailableMailboxes.Add(mailbox);

        vm.DisplayName = "Saved Importer";
        vm.IsEditMode = false;

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.DisplayName.Should().Be(savedDto.DisplayName);
        vm.ReportType.Should().Be(savedDto.ReportType);
        vm.SelectedProfile.Should().Be(profile);
        vm.SelectedMailbox.Should().Be(mailbox);
        vm.FromFilter.Should().Be(savedDto.FromFilter);
        vm.SubjectFilter.Should().Be(savedDto.SubjectFilter);
        vm.AttachmentRegex.Should().Be(savedDto.AttachmentRegex);
        vm.PaymentNotes.Should().Be(savedDto.PaymentNotes);
        vm.IsEditMode.Should().BeTrue();
    }

    [Fact]
    public void SelectedImporter_SetToNull_ClearsAllFormFields()
    {
        var dto = MakeImporterDto("Full Importer");
        var vm = CreateVm();
        var item = ImporterItemViewModel.From(dto);
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        vm.DisplayName.Should().Be(dto.DisplayName);

        vm.SelectedImporter = null;

        vm.DisplayName.Should().Be(string.Empty);
        vm.ReportType.Should().Be(ReportType.IbkrCsv);
        vm.SelectedProfile.Should().BeNull();
        vm.SelectedMailbox.Should().BeNull();
        vm.FromFilter.Should().Be(string.Empty);
        vm.SubjectFilter.Should().Be(string.Empty);
        vm.AttachmentRegex.Should().Be(string.Empty);
        vm.PaymentNotes.Should().Be(string.Empty);
        vm.IsEditMode.Should().BeFalse();
    }

    [Fact]
    public void SelectedImporter_SwitchToAnotherImporter_OverwritesAllFields()
    {
        var profileId = Guid.NewGuid();
        var mailboxId = Guid.NewGuid();

        var dtoA = new ImporterDto(
            Guid.NewGuid(), "Importer A", ReportType.IbkrCsv,
            profileId, mailboxId,
            "a@x.com", "Subject A", @"a\d+", "Notes A", "");

        var dtoB = new ImporterDto(
            Guid.NewGuid(), "Importer B", ReportType.IbkrCsv,
            null, null,
            "b@x.com", "Subject B", string.Empty, "Notes B", "");

        var vm = CreateVm();
        var itemA = ImporterItemViewModel.From(dtoA);
        var itemB = ImporterItemViewModel.From(dtoB);
        vm.ImporterItems.Add(itemA);
        vm.ImporterItems.Add(itemB);

        var profile = new TaxpayerProfileDto(profileId, "1234567890123", "Jane Doe", "456 Ave", "BEO", null, null);
        var mailbox = new MailboxDto(mailboxId, "imap.example.com", 993, "user@example.com", null, null);
        vm.AvailableProfiles.Add(profile);
        vm.AvailableMailboxes.Add(mailbox);

        vm.SelectedImporter = itemA;
        vm.DisplayName.Should().Be(dtoA.DisplayName);

        vm.SelectedImporter = itemB;

        vm.DisplayName.Should().Be(dtoB.DisplayName);
        vm.SelectedProfile.Should().BeNull();
        vm.SelectedMailbox.Should().BeNull();
        vm.FromFilter.Should().Be(dtoB.FromFilter);
        vm.SubjectFilter.Should().Be(dtoB.SubjectFilter);
        vm.AttachmentRegex.Should().Be(string.Empty);
        vm.PaymentNotes.Should().Be(dtoB.PaymentNotes);
        vm.IsEditMode.Should().BeTrue();
    }

    [Fact]
    public async Task SaveCommand_EditMode_ItemVanishedAfterReload_ClearsForm()
    {
        var dto = MakeImporterDto("Vanishing Importer");

        var updateHandler = MockUpdate();
        updateHandler.HandleAsync(Arg.Any<UpdateImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getImporters = MockGetImporters();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Success(
                new List<ImporterDto>().AsReadOnly()));

        var vm = CreateVm(getImporters: getImporters, update: updateHandler);
        var item = ImporterItemViewModel.From(dto);
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.SelectedImporter.Should().BeNull();
        vm.DisplayName.Should().Be(string.Empty);
        vm.ReportType.Should().Be(ReportType.IbkrCsv);
        vm.SelectedProfile.Should().BeNull();
        vm.SelectedMailbox.Should().BeNull();
        vm.FromFilter.Should().Be(string.Empty);
        vm.SubjectFilter.Should().Be(string.Empty);
        vm.AttachmentRegex.Should().Be(string.Empty);
        vm.PaymentNotes.Should().Be(string.Empty);
        vm.IsEditMode.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCommand_EditMode_OnFailure_PreservesEdits()
    {
        var dto = MakeImporterDto("Original");

        var updateHandler = MockUpdate();
        updateHandler.HandleAsync(Arg.Any<UpdateImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(new Error("ERR_SAVE", "Save failed")));

        var vm = CreateVm(update: updateHandler);
        var item = ImporterItemViewModel.From(dto);
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        vm.DisplayName = "User Typed Name";
        vm.FromFilter = "typed@x.com";
        vm.SubjectFilter = "Typed Subject";
        vm.AttachmentRegex = @"typed\d+";
        vm.PaymentNotes = "Typed Notes";

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.DisplayName.Should().Be("User Typed Name");
        vm.FromFilter.Should().Be("typed@x.com");
        vm.SubjectFilter.Should().Be("Typed Subject");
        vm.AttachmentRegex.Should().Be(@"typed\d+");
        vm.PaymentNotes.Should().Be("Typed Notes");
        vm.ErrorMessage.Should().Be("Save failed");
    }

    [Fact]
    public void AddNewCommand_ClearsAllEightFields()
    {
        var profileId = Guid.NewGuid();
        var mailboxId = Guid.NewGuid();

        var dto = new ImporterDto(
            Guid.NewGuid(), "Full Importer", ReportType.IbkrCsv,
            profileId, mailboxId,
            "full@x.com", "Full Subject", @"full\d+", "Full Notes", "");

        var vm = CreateVm();
        var item = ImporterItemViewModel.From(dto);
        vm.ImporterItems.Add(item);

        var profile = new TaxpayerProfileDto(profileId, "1234567890123", "Jane Doe", "456 Ave", "BEO", null, null);
        var mailbox = new MailboxDto(mailboxId, "imap.example.com", 993, "user@example.com", null, null);
        vm.AvailableProfiles.Add(profile);
        vm.AvailableMailboxes.Add(mailbox);

        vm.SelectedImporter = item;

        vm.DisplayName.Should().Be(dto.DisplayName);
        vm.SelectedProfile.Should().Be(profile);
        vm.SelectedMailbox.Should().Be(mailbox);

        vm.AddNewCommand.Execute().Subscribe();

        vm.DisplayName.Should().Be(string.Empty);
        vm.ReportType.Should().Be(ReportType.IbkrCsv);
        vm.SelectedProfile.Should().BeNull();
        vm.SelectedMailbox.Should().BeNull();
        vm.FromFilter.Should().Be(string.Empty);
        vm.SubjectFilter.Should().Be(string.Empty);
        vm.AttachmentRegex.Should().Be(string.Empty);
        vm.PaymentNotes.Should().Be(string.Empty);
        vm.IsEditMode.Should().BeFalse();
        vm.SelectedImporter.Should().BeNull();
    }

    [Fact]
    public async Task DeleteCommand_WhenSuccessful_RemovesSelectedAndCallsReload()
    {
        var deleteHandler = MockDelete();
        deleteHandler.HandleAsync(Arg.Any<DeleteImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getImporters = MockGetImporters();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Success(new List<ImporterDto>().AsReadOnly()));

        var vm = CreateVm(getImporters: getImporters, delete: deleteHandler);
        var item = ImporterItemViewModel.From(MakeImporterDto("To Delete"));
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        await vm.DeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await deleteHandler.Received(1).HandleAsync(Arg.Any<DeleteImporterCommand>(), Arg.Any<CancellationToken>());
        vm.SelectedImporter.Should().BeNull();
        vm.IsEditMode.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteCommand_WhenUserCancels_DoesNotCallDeleteHandler()
    {
        var deleteHandler = MockDelete();
        var vm = CreateVm(delete: deleteHandler, confirmation: DesktopTestDoubles.Confirmation(false));
        var item = ImporterItemViewModel.From(MakeImporterDto("Keep Me"));
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        await vm.DeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await deleteHandler.DidNotReceive().HandleAsync(Arg.Any<DeleteImporterCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var deleteHandler = MockDelete();
        deleteHandler.HandleAsync(Arg.Any<DeleteImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(new Error("ERR_DELETE", "Delete failed")));

        var vm = CreateVm(delete: deleteHandler);
        var item = ImporterItemViewModel.From(MakeImporterDto("To Delete"));
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        await vm.DeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Delete failed");
    }

    private static IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>> MockFailingGetImporters()
    {
        var getImporters = MockGetImporters();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ImporterDto>, Error>.Failure(new Error("ERR_LOAD", "Reload failed")));
        return getImporters;
    }

    [Fact]
    public async Task DeleteCommand_DeleteSucceedsButReloadFails_SetsErrorMessage()
    {
        var deleteHandler = MockDelete();
        deleteHandler.HandleAsync(Arg.Any<DeleteImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));
        var vm = CreateVm(getImporters: MockFailingGetImporters(), delete: deleteHandler);
        var item = ImporterItemViewModel.From(MakeImporterDto("To Delete"));
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;

        await vm.DeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Reload failed");
    }

    [Fact]
    public async Task SaveCommand_SaveSucceedsButReloadFails_SetsErrorMessage()
    {
        var addHandler = MockAdd();
        addHandler.HandleAsync(Arg.Any<AddImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(Guid.NewGuid()));
        var vm = CreateVm(getImporters: MockFailingGetImporters(), add: addHandler);
        vm.DisplayName = "New Importer";
        vm.IsEditMode = false;

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Reload failed");
    }

    private static ImporterSettingsViewModel SelectPinnedImporter(
        ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>>? update = null)
    {
        var vm = CreateVm(update: update);
        var item = ImporterItemViewModel.From(MakeImporterDto(expectedAccounts: "U0000001"));
        vm.ImporterItems.Add(item);
        vm.SelectedImporter = item;
        return vm;
    }

    [Fact]
    public void SelectImporter_PopulatesExpectedAccounts()
    {
        var vm = SelectPinnedImporter();

        vm.ExpectedAccountIds.Should().Be("U0000001");
    }

    [Fact]
    public async Task AddNew_ClearsExpectedAccounts()
    {
        var vm = SelectPinnedImporter();

        await vm.AddNewCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ExpectedAccountIds.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveCommand_Edit_SendsExpectedAccounts()
    {
        var update = MockUpdate();
        update.HandleAsync(Arg.Any<UpdateImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));
        var vm = SelectPinnedImporter(update);
        vm.DisplayName = "Renamed only";

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await update.Received(1).HandleAsync(
            Arg.Is<UpdateImporterCommand>(c => c!.ExpectedAccountIds == "U0000001"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveCommand_New_SendsExpectedAccounts()
    {
        var add = MockAdd();
        add.HandleAsync(Arg.Any<AddImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(Guid.NewGuid()));
        var vm = CreateVm(add: add);
        vm.DisplayName = "New";
        vm.ExpectedAccountIds = "U0000001";

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await add.Received(1).HandleAsync(
            Arg.Is<AddImporterCommand>(c => c!.ExpectedAccountIds == "U0000001"), Arg.Any<CancellationToken>());
    }

    private static async Task<string?> SaveErrorAsync(string errorCode, bool editMode, string culture = "en")
    {
        var error = new Error(errorCode, "ZZMARKER254 raw");
        var add = MockAdd();
        add.HandleAsync(Arg.Any<AddImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Failure(error));
        var update = MockUpdate();
        update.HandleAsync(Arg.Any<UpdateImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(error));
        var localization = new LocalizationService();
        localization.SetCulture(culture);
        var vm = CreateVm(add: add, update: update, localization: localization);
        if (editMode)
        {
            var item = ImporterItemViewModel.From(MakeImporterDto());
            vm.ImporterItems.Add(item);
            vm.SelectedImporter = item;
        }

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        return vm.ErrorMessage;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveCommand_InvalidAccount_ShowsLocalizedError(bool editMode)
    {
        var message = await SaveErrorAsync(ErrorCodes.IMPORTER_VALIDATION_INVALID_ACCOUNT_ID, editMode);

        message.Should().Be("Each IBKR account must be U, F, DU, DF or D followed by 6 to 9 digits, or by asterisks and the last 4 to 8 digits, e.g. U1234567 or U***4567.");
    }

    [Fact]
    public async Task SaveCommand_InvalidAccountInSerbian_ShowsSerbianError()
    {
        var message = await SaveErrorAsync(
            ErrorCodes.IMPORTER_VALIDATION_INVALID_ACCOUNT_ID, editMode: false, "sr-Latn");

        message.Should().Be("Svaki IBKR račun mora da bude U, F, DU, DF ili D iza čega sledi 6 do 9 cifara, ili zvezdice i poslednjih 4 do 8 cifara, npr. U1234567 ili U***4567.");
    }

    [Theory]
    [InlineData("en", "Enter at most 10 IBKR accounts.")]
    [InlineData("sr-Latn", "Unesite najviše 10 IBKR računa.")]
    public async Task SaveCommand_TooManyAccounts_ShowsLocalizedError(string culture, string expected)
    {
        var message = await SaveErrorAsync(ErrorCodes.IMPORTER_VALIDATION_TOO_MANY_ACCOUNTS, editMode: false, culture);

        message.Should().Be(expected);
    }

    private const string LOOKUP_NOTICE =
        "The taxpayer profile or mailboxes could not be loaded, so importers cannot be saved. Open this page again to retry. If it keeps failing, Settings → Diagnostics has the log.";

    private const string LIST_NOTICE =
        "The importer list could not be loaded, so it may be out of date and saving is turned off to protect the stored data. Changes you already saved are kept. Open this page again to retry. If it keeps failing, Settings → Diagnostics has the log.";

    private static Result<IReadOnlyList<ImporterDto>, Error> Importers(params ImporterDto[] dtos) =>
        Result<IReadOnlyList<ImporterDto>, Error>.Success(dtos);

    private static Result<IReadOnlyList<ImporterDto>, Error> ImportersFailure(string message = "Reload failed") =>
        Result<IReadOnlyList<ImporterDto>, Error>.Failure(new Error("ERR_LOAD", message));

    private static Result<TaxpayerProfileDto?, Error> ProfileFailure(string message) =>
        Result<TaxpayerProfileDto?, Error>.Failure(new Error("ERR_LOAD", message));

    private static Result<IReadOnlyList<MailboxDto>, Error> MailboxesFailure(string message) =>
        Result<IReadOnlyList<MailboxDto>, Error>.Failure(new Error("ERR_LOAD", message));

    private static Result<IReadOnlyList<MailboxDto>, Error> NoMailboxes() =>
        Result<IReadOnlyList<MailboxDto>, Error>.Success([]);

    private static IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>> ImportersReturning(
        Result<IReadOnlyList<ImporterDto>, Error> first,
        params Result<IReadOnlyList<ImporterDto>, Error>[] then)
    {
        var getImporters = MockGetImporters();
        getImporters.HandleAsync(Arg.Any<GetImportersQuery>(), Arg.Any<CancellationToken>()).Returns(first, then);
        return getImporters;
    }

    private static IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>> MailboxesReturning(
        Result<IReadOnlyList<MailboxDto>, Error> first,
        params Result<IReadOnlyList<MailboxDto>, Error>[] then)
    {
        var getMailboxes = MockGetMailboxes();
        getMailboxes.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>()).Returns(first, then);
        return getMailboxes;
    }

    private static ImporterSettingsViewModel CreateVmWithFailingLookup(bool profileFails)
    {
        var getProfile = MockGetProfile();
        getProfile.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(profileFails ? ProfileFailure("Lookup failed") : Result<TaxpayerProfileDto?, Error>.Success(null));
        return CreateVm(
            getProfile: getProfile,
            getMailboxes: MailboxesReturning(profileFails ? NoMailboxes() : MailboxesFailure("Lookup failed")));
    }

    private static ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>> SucceedingUpdate()
    {
        var update = MockUpdate();
        update.HandleAsync(Arg.Any<UpdateImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));
        return update;
    }

    private static ICommandHandler<AddImporterCommand, Result<Guid, Error>> SucceedingAdd()
    {
        var add = MockAdd();
        add.HandleAsync(Arg.Any<AddImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(Guid.NewGuid()));
        return add;
    }

    private static ICommandHandler<DeleteImporterCommand, Result<VoidResult, Error>> SucceedingDelete()
    {
        var delete = MockDelete();
        delete.HandleAsync(Arg.Any<DeleteImporterCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));
        return delete;
    }

    private static bool CanSave(ImporterSettingsViewModel vm)
    {
        var canExecute = false;
        using var _ = vm.SaveCommand.CanExecute.Subscribe(x => canExecute = x);
        return canExecute;
    }

    private static async Task SaveAsync(ImporterSettingsViewModel vm) =>
        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

    private static void Reopen(ImporterSettingsViewModel vm, IDisposable activation)
    {
        activation.Dispose();
        vm.Activator.Activate();
    }

    private static (ImporterSettingsViewModel Vm, IDisposable Activation) Open(
        IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>> getImporters)
    {
        var vm = CreateVm(
            getImporters: getImporters, add: SucceedingAdd(), update: SucceedingUpdate(), delete: SucceedingDelete());
        return (vm, vm.Activator.Activate());
    }

    private static async Task<(ImporterSettingsViewModel Vm, IDisposable Activation)> EditWithFailedReloadAsync(
        params Result<IReadOnlyList<ImporterDto>, Error>[] afterwards)
    {
        var stored = MakeImporterDto("Stored A");
        var other = MakeImporterDto("Stored B");
        var (vm, activation) = Open(ImportersReturning(Importers(stored, other), [ImportersFailure(), .. afterwards]));
        vm.SelectedImporter = vm.ImporterItems[0];
        vm.DisplayName = "Typed Name";
        await SaveAsync(vm);
        return (vm, activation);
    }

    private static async Task<ImporterSettingsViewModel> AddWithFailedReloadAsync()
    {
        var (vm, _) = Open(ImportersReturning(Importers(), ImportersFailure()));
        vm.DisplayName = "New Importer";
        await SaveAsync(vm);
        return vm;
    }

    private static async Task<ImporterSettingsViewModel> DeleteWithFailedReloadAsync()
    {
        var (vm, _) = Open(ImportersReturning(Importers(MakeImporterDto("To Delete")), ImportersFailure()));
        vm.SelectedImporter = vm.ImporterItems.Single();
        await vm.DeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        return vm;
    }

    [Fact]
    public void Load_ImporterRepositoryThrows_ShowsError()
    {
        var repository = Substitute.For<IImporterRepository>();
        repository.GetAllAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Database is locked"));
        var vm = CreateVm(getImporters: new GetImportersQueryHandler(
            repository, NullLogger<GetImportersQueryHandler>.Instance));

        using var activation = vm.Activator.Activate();

        vm.ErrorMessage.Should().Be("Database is locked");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_LookupRepositoryThrows_ShowsError(bool profileFails)
    {
        var vm = CreateVmWithFailingLookup(profileFails);

        using var activation = vm.Activator.Activate();

        vm.ErrorMessage.Should().Be("Lookup failed");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_LookupRepositoryThrows_BlocksSave(bool profileFails)
    {
        var vm = CreateVmWithFailingLookup(profileFails);

        using var activation = vm.Activator.Activate();

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public void Load_OnlyImporterRepositoryThrows_BlocksSave()
    {
        var (vm, activation) = Open(ImportersReturning(ImportersFailure()));

        using var _ = activation;

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public void Load_OnlyImporterRepositoryThrows_ShowsListNotice()
    {
        var (vm, activation) = Open(ImportersReturning(ImportersFailure()));

        using var _ = activation;

        vm.SaveBlockedNotice.Should().Be(LIST_NOTICE);
    }

    [Fact]
    public void Load_LookupAndImporterRepositoriesThrow_ShowsLookupNotice()
    {
        var vm = CreateVm(
            getImporters: ImportersReturning(ImportersFailure()),
            getMailboxes: MailboxesReturning(MailboxesFailure("Lookup failed")));

        using var activation = vm.Activator.Activate();

        vm.SaveBlockedNotice.Should().Be(LOOKUP_NOTICE);
    }

    [Fact]
    public void Load_AllQueriesSucceed_AllowsSave()
    {
        var vm = CreateVm();

        using var activation = vm.Activator.Activate();

        CanSave(vm).Should().BeTrue();
    }

    [Fact]
    public void Load_DifferentErrors_ShowsEachOnItsOwnLine()
    {
        var getProfile = MockGetProfile();
        getProfile.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(ProfileFailure("Profile failed"));
        var vm = CreateVm(
            getProfile: getProfile,
            getMailboxes: MailboxesReturning(MailboxesFailure("Mailboxes failed")),
            getImporters: ImportersReturning(ImportersFailure("Importers failed")));

        using var activation = vm.Activator.Activate();

        vm.ErrorMessage.Should().Be(string.Join(Environment.NewLine, "Profile failed", "Mailboxes failed", "Importers failed"));
    }

    [Fact]
    public void Load_SameErrorFromEveryQuery_ShowsItOnce()
    {
        var getProfile = MockGetProfile();
        getProfile.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(ProfileFailure("Database is locked"));
        var vm = CreateVm(
            getProfile: getProfile,
            getMailboxes: MailboxesReturning(MailboxesFailure("Database is locked")),
            getImporters: ImportersReturning(ImportersFailure("Database is locked")));

        using var activation = vm.Activator.Activate();

        vm.ErrorMessage.Should().Be("Database is locked");
    }

    [Fact]
    public void SaveCommand_BeforeLoad_CannotExecute()
    {
        var vm = CreateVm();

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public void Load_LookupsStillPending_ListsNoImporters()
    {
        var pending = new TaskCompletionSource<Result<IReadOnlyList<MailboxDto>, Error>>();
        var getMailboxes = MockGetMailboxes();
        getMailboxes.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>()).Returns(pending.Task);
        var vm = CreateVm(getImporters: ImportersReturning(Importers(MakeImporterDto())), getMailboxes: getMailboxes);

        using var activation = vm.Activator.Activate();

        vm.ImporterItems.Should().BeEmpty();
        pending.SetResult(NoMailboxes());
    }

    [Fact]
    public async Task AddNew_AfterLookupLoadFailed_KeepsSaveBlockedNotice()
    {
        var vm = CreateVmWithFailingLookup(profileFails: false);
        using var activation = vm.Activator.Activate();

        await vm.AddNewCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.SaveBlockedNotice.Should().Be(LOOKUP_NOTICE);
    }

    [Fact]
    public void Reopen_LookupsSucceedAfterFailure_AllowsSave()
    {
        var vm = CreateVm(getMailboxes: MailboxesReturning(MailboxesFailure("Lookup failed"), NoMailboxes()));
        var activation = vm.Activator.Activate();

        Reopen(vm, activation);

        CanSave(vm).Should().BeTrue();
    }

    [Fact]
    public void Reopen_LookupsFailAfterSuccess_BlocksSave()
    {
        var vm = CreateVm(getMailboxes: MailboxesReturning(NoMailboxes(), MailboxesFailure("Lookup failed")));
        var activation = vm.Activator.Activate();

        Reopen(vm, activation);

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public void Reopen_LoadStillPending_BlocksSave()
    {
        var pending = new TaskCompletionSource<Result<IReadOnlyList<MailboxDto>, Error>>();
        var getMailboxes = MockGetMailboxes();
        getMailboxes.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(NoMailboxes()), pending.Task);
        var vm = CreateVm(getMailboxes: getMailboxes);
        var activation = vm.Activator.Activate();

        Reopen(vm, activation);

        CanSave(vm).Should().BeFalse();
        pending.SetResult(NoMailboxes());
    }

    [Fact]
    public void Load_Cancelled_KeepsSaveBlocked()
    {
        var getMailboxes = MockGetMailboxes();
        getMailboxes.HandleAsync(Arg.Any<GetMailboxesQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var pending = new TaskCompletionSource<Result<IReadOnlyList<MailboxDto>, Error>>();
                call.Arg<CancellationToken>().Register(() => pending.TrySetCanceled());
                return pending.Task;
            });
        var vm = CreateVm(getMailboxes: getMailboxes);
        var activation = vm.Activator.Activate();

        activation.Dispose();

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public void Reopen_ImporterQueryFails_DropsSelectedImporter()
    {
        var (vm, activation) = Open(ImportersReturning(Importers(MakeImporterDto()), ImportersFailure()));
        vm.SelectedImporter = vm.ImporterItems.Single();

        Reopen(vm, activation);

        vm.SelectedImporter.Should().BeNull();
    }

    [Fact]
    public async Task SaveCommand_EditSavedButReloadFails_KeepsTypedValues()
    {
        var (vm, _) = await EditWithFailedReloadAsync();

        vm.DisplayName.Should().Be("Typed Name");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveCommand_SavedButReloadFails_BlocksSave(bool edit)
    {
        var vm = edit ? (await EditWithFailedReloadAsync()).Vm : await AddWithFailedReloadAsync();

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public async Task SaveCommand_SavedButReloadFails_ShowsListNotice()
    {
        var (vm, _) = await EditWithFailedReloadAsync();

        vm.SaveBlockedNotice.Should().Be(LIST_NOTICE);
    }

    [Fact]
    public async Task SaveCommand_AddedButReloadFails_ClearsForm()
    {
        var vm = await AddWithFailedReloadAsync();

        vm.DisplayName.Should().BeEmpty();
    }

    [Fact]
    public async Task SelectImporter_AfterFailedReload_KeepsSaveBlocked()
    {
        var (vm, _) = await EditWithFailedReloadAsync();

        vm.SelectedImporter = vm.ImporterItems[1];
        vm.SelectedImporter = vm.ImporterItems[0];

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteCommand_DeletedButReloadFails_BlocksSave()
    {
        var vm = await DeleteWithFailedReloadAsync();

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteCommand_DeletedButReloadFails_ShowsListNotice()
    {
        var vm = await DeleteWithFailedReloadAsync();

        vm.SaveBlockedNotice.Should().Be(LIST_NOTICE);
    }

    [Fact]
    public async Task AddNew_AfterFailedReload_KeepsSaveBlocked()
    {
        var (vm, _) = await EditWithFailedReloadAsync();

        await vm.AddNewCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public async Task AddNew_AfterFailedReload_KeepsListNotice()
    {
        var (vm, _) = await EditWithFailedReloadAsync();

        await vm.AddNewCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.SaveBlockedNotice.Should().Be(LIST_NOTICE);
    }

    [Fact]
    public async Task DeleteCommand_ReloadSucceedsWhileBlocked_KeepsSaveBlocked()
    {
        var (vm, _) = await EditWithFailedReloadAsync(Importers());

        await vm.DeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public async Task Reopen_AfterFailedReload_AllowsSave()
    {
        var (vm, activation) = await EditWithFailedReloadAsync(Importers());

        Reopen(vm, activation);

        CanSave(vm).Should().BeTrue();
    }

    [Fact]
    public async Task Reopen_AfterFailedReload_ClearsNotice()
    {
        var (vm, activation) = await EditWithFailedReloadAsync(Importers());

        Reopen(vm, activation);

        vm.SaveBlockedNotice.Should().BeNull();
    }

    [Fact]
    public async Task Reopen_ImporterQueryFailsAgain_KeepsSaveBlocked()
    {
        var (vm, activation) = await EditWithFailedReloadAsync(ImportersFailure());

        Reopen(vm, activation);

        CanSave(vm).Should().BeFalse();
    }

    private static async Task<ImporterSettingsViewModel> DeleteWithFailedReloadOnLookupBlockedPageAsync()
    {
        var vm = CreateVm(
            getImporters: ImportersReturning(Importers(MakeImporterDto("To Delete")), ImportersFailure()),
            getMailboxes: MailboxesReturning(MailboxesFailure("Lookup failed")),
            delete: SucceedingDelete());
        vm.Activator.Activate();
        vm.SelectedImporter = vm.ImporterItems.Single();
        await vm.DeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        return vm;
    }

    [Fact]
    public async Task DeleteCommand_ReloadFailsWhileLookupBlocked_KeepsLookupNotice()
    {
        var vm = await DeleteWithFailedReloadOnLookupBlockedPageAsync();

        vm.SaveBlockedNotice.Should().Be(LOOKUP_NOTICE);
    }

    [Fact]
    public async Task DeleteCommand_ReloadFailsWhileLookupBlocked_KeepsSaveBlocked()
    {
        var vm = await DeleteWithFailedReloadOnLookupBlockedPageAsync();

        CanSave(vm).Should().BeFalse();
    }
}
