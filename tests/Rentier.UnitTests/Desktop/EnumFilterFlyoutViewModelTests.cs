using ReactiveUI.Primitives;
using FluentAssertions;
using Rentier.Desktop.Models;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using Xunit;

namespace Rentier.UnitTests.Desktop;

public class EnumFilterFlyoutViewModelTests
{
    private static EnumFilterFlyoutViewModel<FilingStatus> CreateVm() =>
        new(new[]
        {
            new CheckableItem<FilingStatus>("Init",  FilingStatus.Init),
            new CheckableItem<FilingStatus>("Filed", FilingStatus.Filed),
            new CheckableItem<FilingStatus>("Paid",  FilingStatus.Paid),
        });

    [Fact]
    public void DefaultState_AllItemsChecked_IsActiveFalse()
    {
        var vm = CreateVm();

        vm.WorkingItems.Should().AllSatisfy(i => i.IsChecked.Should().BeTrue());
        vm.IsActive.Should().BeFalse();
        vm.GetCommittedValues().Should().BeNull();
    }

    [Fact]
    public void DefaultState_IsOpenFalse()
    {
        var vm = CreateVm();

        vm.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void SelectAllCommand_ChecksAllWorkingItems()
    {
        var vm = CreateVm();
        vm.WorkingItems[0].IsChecked = false;
        vm.WorkingItems[1].IsChecked = false;

        vm.SelectAllCommand.Execute().Subscribe();

        vm.WorkingItems.Should().AllSatisfy(i => i.IsChecked.Should().BeTrue());
    }

    [Fact]
    public void ClearAllCommand_UncheckAllWorkingItems()
    {
        var vm = CreateVm();

        vm.ClearAllCommand.Execute().Subscribe();

        vm.WorkingItems.Should().AllSatisfy(i => i.IsChecked.Should().BeFalse());
    }

    [Fact]
    public void SelectAllClearAll_DoNotCommitOrCloseOrFireApplied()
    {
        var vm = CreateVm();
        var appliedCount = 0;
        vm.Applied.Subscribe(_ => appliedCount++);

        vm.ClearAllCommand.Execute().Subscribe();
        vm.SelectAllCommand.Execute().Subscribe();

        appliedCount.Should().Be(0, "SelectAll/ClearAll do not commit");
        vm.IsOpen.Should().BeFalse();
        vm.GetCommittedValues().Should().BeNull("committed state unchanged");
    }

    [Fact]
    public void Apply_WhenAllChecked_CommitsNullAndIsActiveFalse()
    {
        var vm = CreateVm();
        vm.ApplyCommand.Execute().Subscribe();

        vm.GetCommittedValues().Should().BeNull("all checked = no filter");
        vm.IsActive.Should().BeFalse();
    }

    [Fact]
    public void Apply_WhenAllChecked_ClosesPopup()
    {
        var vm = CreateVm();
        vm.IsOpen = true;

        vm.ApplyCommand.Execute().Subscribe();

        vm.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void Apply_WhenSomeChecked_CommitsCheckedValuesAndIsActiveTrue()
    {
        var vm = CreateVm();
        vm.WorkingItems[2].IsChecked = false;

        vm.ApplyCommand.Execute().Subscribe();

        vm.GetCommittedValues().Should().NotBeNull();
        vm.GetCommittedValues()!.Should().Contain(FilingStatus.Init);
        vm.GetCommittedValues()!.Should().Contain(FilingStatus.Filed);
        vm.GetCommittedValues()!.Should().NotContain(FilingStatus.Paid);
        vm.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Apply_FiresAppliedObservable()
    {
        var vm = CreateVm();
        var appliedCount = 0;
        vm.Applied.Subscribe(_ => appliedCount++);

        vm.ApplyCommand.Execute().Subscribe();

        appliedCount.Should().Be(1);
    }

    [Fact]
    public void OpenFlyout_WhenFilterActive_SyncsWorkingFromCommitted()
    {
        var vm = CreateVm();
        vm.WorkingItems[2].IsChecked = false;
        vm.ApplyCommand.Execute().Subscribe();

        vm.WorkingItems[0].IsChecked = false;
        vm.WorkingItems[2].IsChecked = true;

        vm.IsOpen = true;

        vm.WorkingItems[0].IsChecked.Should().BeTrue("Init was in committed set");
        vm.WorkingItems[1].IsChecked.Should().BeTrue("Filed was in committed set");
        vm.WorkingItems[2].IsChecked.Should().BeFalse("Paid was NOT in committed set");
    }

    [Fact]
    public void OpenFlyout_WhenNoFilter_AllItemsChecked()
    {
        var vm = CreateVm();
        vm.ApplyCommand.Execute().Subscribe();

        vm.WorkingItems[0].IsChecked = false;

        vm.IsOpen = true;

        vm.WorkingItems.Should().AllSatisfy(i => i.IsChecked.Should().BeTrue());
    }

    [Fact]
    public void DismissWithoutApply_DoesNotChangeCommittedValues()
    {
        var vm = CreateVm();
        vm.WorkingItems[2].IsChecked = false;
        vm.ApplyCommand.Execute().Subscribe();
        var committedBefore = vm.GetCommittedValues()!.ToHashSet();

        vm.IsOpen = true;
        vm.WorkingItems[0].IsChecked = false;
        vm.IsOpen = false;

        vm.GetCommittedValues().Should().BeEquivalentTo(committedBefore);
        vm.IsActive.Should().BeTrue("committed filter still active");
    }

    [Fact]
    public void Clear_ResetsCommittedToNullAndIsActiveFalse()
    {
        var vm = CreateVm();
        vm.WorkingItems[2].IsChecked = false;
        vm.ApplyCommand.Execute().Subscribe();

        vm.Clear();

        vm.GetCommittedValues().Should().BeNull();
        vm.IsActive.Should().BeFalse();
    }

    [Fact]
    public void Clear_SyncsWorkingItemsToAllChecked()
    {
        var vm = CreateVm();
        vm.WorkingItems[2].IsChecked = false;
        vm.ApplyCommand.Execute().Subscribe();

        vm.Clear();

        vm.WorkingItems.Should().AllSatisfy(i => i.IsChecked.Should().BeTrue());
    }

    [Fact]
    public void Clear_DoesNotFireApplied()
    {
        var vm = CreateVm();
        var appliedCount = 0;
        vm.Applied.Subscribe(_ => appliedCount++);

        vm.Clear();

        appliedCount.Should().Be(0);
    }

    [Fact]
    public void ToggleOpenCommand_TogglesIsOpen()
    {
        var vm = CreateVm();

        vm.ToggleOpenCommand.Execute().Subscribe();
        vm.IsOpen.Should().BeTrue();

        vm.ToggleOpenCommand.Execute().Subscribe();
        vm.IsOpen.Should().BeFalse();
    }
}
