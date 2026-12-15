using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using FluentAssertions;
using Rentier.Tests.Common.Globalization;
using Rentier.Application.DTOs;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using ReactiveUI.Primitives;
using Xunit;

namespace Rentier.UnitTests;

public class FilingRowViewModelTests
{
    private static FilingRowDto MakeDto(
        FilingStatus status = FilingStatus.Init,
        DateOnly? deadline = null,
        decimal taxPayable = 100m,
        string? paymentReference = null) =>
        new(
            Id: Guid.NewGuid(),
            Status: status,
            IncomeType: IncomeType.Dividend,
            PayingEntity: "ACME Corp",
            FilingDeadline: deadline ?? new DateOnly(2024, 4, 30),
            TaxPayable: taxPayable,
            PaymentReference: paymentReference);

    private static FilingRowViewModel MakeRowVm(FilingStatus status = FilingStatus.Init)
    {
        var dto = MakeDto(status: status);
        return FilingRowViewModel.From(dto, delegate { }, _ => { }, _ => { });
    }

    [Theory]
    [InlineData("en-US", "4/30/2025")]
    [InlineData("sr-Latn-RS", "30.4.2025.")]
    public void DeadlineDisplay_UserRegionFormat_ShowsDateInThatFormat(string culture, string expected)
    {
        using var _ = new CultureScope(culture);
        var dto = MakeDto(deadline: new DateOnly(2025, 4, 30));
        var vm = FilingRowViewModel.From(dto, delegate { }, _ => { }, _ => { });

        vm.DeadlineDisplay.Should().Be(expected);
    }

    [Fact]
    public void DeadlineDisplay_SerbianRegionFormat_ShowsTwoDigitDayAndMonth()
    {
        using var _ = new CultureScope(DesktopTestDoubles.RegionFormat().CultureFor(RegionFormatPreference.Serbian));
        var dto = MakeDto(deadline: new DateOnly(2025, 4, 3));
        var vm = FilingRowViewModel.From(dto, delegate { }, _ => { }, _ => { });

        vm.DeadlineDisplay.Should().Be("03.04.2025.");
    }

    [Fact]
    public void DeadlineDisplay_NonGregorianOsCulture_ShowsGregorianIsoDate()
    {
        // Under ar-SA (Umm al-Qura calendar) year, month and day would all differ from the real deadline.
        using var _ = new CultureScope("ar-SA");
        var dto = MakeDto(deadline: new DateOnly(2026, 4, 14));
        var vm = FilingRowViewModel.From(dto, delegate { }, _ => { }, _ => { });

        vm.DeadlineDisplay.Should().Be("2026-04-14");
    }

    [Theory]
    [InlineData("en-US", "1,234.50 RSD")]
    [InlineData("sr-Latn-RS", "1.234,50 RSD")]
    public void TaxPayableDisplay_UserNumberFormat_FormatsInThatFormatWithRsdSuffix(string culture, string expected)
    {
        var dto = MakeDto(taxPayable: 1234.50m);
        var vm = FilingRowViewModel.From(dto, delegate { }, _ => { }, _ => { });
        using var _ = new CultureScope(culture);

        vm.TaxPayableDisplay.Should().Be(expected);
    }

    [Theory]
    [InlineData(FilingStatus.Init)]
    [InlineData(FilingStatus.Filed)]
    [InlineData(FilingStatus.Paid)]
    public void StatusDisplayText_ReturnsNonEmptyStringForEachStatus(FilingStatus status)
    {
        var vm = MakeRowVm(status);

        vm.StatusDisplayText.Should().NotBeNullOrEmpty();
    }

    // Issue #65: Paid stays editable so a reference forgotten while Filed can still be
    // recorded. Init is locked — nothing is submitted yet, so no payment slip exists.
    [Theory]
    [InlineData(FilingStatus.Init, false)]
    [InlineData(FilingStatus.Filed, true)]
    [InlineData(FilingStatus.Paid, true)]
    public void IsPaymentReferenceEditable_ByStatus_IsTrueForFiledAndPaid(
        FilingStatus status, bool expected)
    {
        var vm = MakeRowVm(status);

        vm.IsPaymentReferenceEditable.Should().Be(expected);
    }

    [Fact]
    public void AvailableNextStatuses_FromInit_ContainsFiled()
    {
        var vm = MakeRowVm(FilingStatus.Init);

        vm.AvailableNextStatuses.Should().BeEquivalentTo([FilingStatus.Filed]);
    }

    [Fact]
    public void AvailableNextStatuses_FromFiled_ContainsPaid()
    {
        var vm = MakeRowVm(FilingStatus.Filed);

        vm.AvailableNextStatuses.Should().BeEquivalentTo([FilingStatus.Paid]);
    }

    [Fact]
    public void AvailableNextStatuses_FromPaid_IsEmpty()
    {
        var vm = MakeRowVm(FilingStatus.Paid);

        vm.AvailableNextStatuses.Should().BeEmpty();
    }

    [Fact]
    public void From_MapsAllDtoProperties()
    {
        var id = Guid.NewGuid();
        var dto = new FilingRowDto(
            Id: id,
            Status: FilingStatus.Filed,
            IncomeType: IncomeType.Interest,
            PayingEntity: "Test Corp",
            FilingDeadline: new DateOnly(2025, 6, 15),
            TaxPayable: 500.00m,
            PaymentReference: "REF123");

        var vm = FilingRowViewModel.From(dto, delegate { }, _ => { }, _ => { });

        vm.Id.Should().Be(id);
        vm.Status.Should().Be(FilingStatus.Filed);
        vm.IncomeType.Should().Be(IncomeType.Interest);
        vm.PayingEntity.Should().Be("Test Corp");
        vm.FilingDeadline.Should().Be(new DateOnly(2025, 6, 15));
        vm.TaxPayable.Should().Be(500.00m);
        vm.PaymentReference.Should().Be("REF123");
    }

    [Fact]
    public void HasNextStatus_InitStatus_ReturnsTrue()
    {
        var vm = MakeRowVm(FilingStatus.Init);
        vm.HasNextStatus.Should().BeTrue();
    }

    [Fact]
    public void HasNextStatus_FiledStatus_ReturnsTrue()
    {
        var vm = MakeRowVm(FilingStatus.Filed);
        vm.HasNextStatus.Should().BeTrue();
    }

    [Fact]
    public void HasNextStatus_PaidStatus_ReturnsFalse()
    {
        var vm = MakeRowVm(FilingStatus.Paid);
        vm.HasNextStatus.Should().BeFalse();
    }

    [Fact]
    public void AdvanceStatusTooltip_InitStatus_ReturnsMarkAsFiled()
    {
        var vm = MakeRowVm(FilingStatus.Init);
        vm.AdvanceStatusTooltip.Should().Contain("Filed");
    }

    [Fact]
    public void AdvanceStatusTooltip_FiledStatus_ReturnsMarkAsPaid()
    {
        var vm = MakeRowVm(FilingStatus.Filed);
        vm.AdvanceStatusTooltip.Should().Contain("Paid");
    }

    [Fact]
    public void AdvanceStatusTooltip_InitStatusInSerbian_NamesTranslatedNextStatus()
    {
        var serbian = new LocalizationService();
        serbian.SetCulture("sr-Latn");
        var vm = FilingRowViewModel.From(MakeDto(status: FilingStatus.Init), delegate { }, _ => { }, _ => { }, serbian);

        vm.AdvanceStatusTooltip.Should().Contain(SrLatnStrings.All["FilingStatus_Filed"]);
    }

    [Fact]
    public void AdvanceStatusTooltip_PaidStatus_ReturnsNoFurtherTransitions()
    {
        var vm = MakeRowVm(FilingStatus.Paid);
        vm.AdvanceStatusTooltip.Should().Be("No further transitions");
    }

    [Fact]
    public void AdvanceStatusCommand_InitStatus_IsEnabled()
    {
        var vm = MakeRowVm(FilingStatus.Init);
        bool canExecute = false;
        vm.AdvanceStatusCommand.CanExecute.Take(1).Subscribe(v => canExecute = v);
        canExecute.Should().BeTrue();
    }

    [Fact]
    public void AdvanceStatusCommand_FiledStatus_IsEnabled()
    {
        var vm = MakeRowVm(FilingStatus.Filed);
        bool canExecute = false;
        vm.AdvanceStatusCommand.CanExecute.Take(1).Subscribe(v => canExecute = v);
        canExecute.Should().BeTrue();
    }

    [Fact]
    public void AdvanceStatusCommand_PaidStatus_IsDisabled()
    {
        var vm = MakeRowVm(FilingStatus.Paid);
        bool canExecute = true;
        vm.AdvanceStatusCommand.CanExecute.Take(1).Subscribe(v => canExecute = v);
        canExecute.Should().BeFalse();
    }

    [Fact]
    public void AdvanceStatusCommand_Execute_InvokesAdvanceStatusDelegate()
    {
        (Guid Id, FilingStatus NewStatus)? captured = null;
        var dto = MakeDto(status: FilingStatus.Init);
        var vm = FilingRowViewModel.From(dto, args => captured = args, _ => { }, _ => { });

        vm.AdvanceStatusCommand.Execute().Subscribe();

        captured.Should().NotBeNull();
        captured!.Value.Id.Should().Be(dto.Id);
        captured.Value.NewStatus.Should().Be(FilingStatus.Filed);
    }

    [Theory]
    [InlineData(FilingStatus.Init)]
    [InlineData(FilingStatus.Filed)]
    [InlineData(FilingStatus.Paid)]
    public void ExportCommand_AnyStatus_IsAlwaysEnabled(FilingStatus status)
    {
        var vm = MakeRowVm(status);
        bool canExecute = false;
        vm.ExportCommand.CanExecute.Take(1).Subscribe(v => canExecute = v);
        canExecute.Should().BeTrue();
    }

    [Theory]
    [InlineData(FilingStatus.Init)]
    [InlineData(FilingStatus.Filed)]
    [InlineData(FilingStatus.Paid)]
    public void DeleteCommand_AnyStatus_IsAlwaysEnabled(FilingStatus status)
    {
        var vm = MakeRowVm(status);
        bool canExecute = false;
        vm.DeleteCommand.CanExecute.Take(1).Subscribe(v => canExecute = v);
        canExecute.Should().BeTrue();
    }

    [Fact]
    public void ExportCommand_Execute_InvokesExportDelegate()
    {
        Guid? capturedId = null;
        var dto = MakeDto(status: FilingStatus.Init);
        var vm = FilingRowViewModel.From(dto, delegate { }, id => capturedId = id, _ => { });

        vm.ExportCommand.Execute().Subscribe();

        capturedId.Should().Be(dto.Id);
    }

    [Fact]
    public void DeleteCommand_Execute_InvokesDeleteDelegate()
    {
        Guid? capturedId = null;
        var dto = MakeDto(status: FilingStatus.Init);
        var vm = FilingRowViewModel.From(dto, delegate { }, _ => { }, id => capturedId = id);

        vm.DeleteCommand.Execute().Subscribe();

        capturedId.Should().Be(dto.Id);
    }
}
