using ReactiveUI.Primitives;
using FluentAssertions;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests.Desktop;

public class TextFilterFlyoutViewModelTests
{
    [Fact]
    public void DefaultState_WorkingTextNull_IsActiveFalse_IsOpenFalse()
    {
        var vm = new TextFilterFlyoutViewModel();

        vm.WorkingText.Should().BeNull();
        vm.IsActive.Should().BeFalse();
        vm.IsOpen.Should().BeFalse();
        vm.GetCommittedValue().Should().BeNull();
    }

    [Fact]
    public void Apply_WithNonEmptyText_CommitsTextAndIsActiveTrue()
    {
        var vm = new TextFilterFlyoutViewModel { WorkingText = "ACME" };

        vm.ApplyCommand.Execute().Subscribe();

        vm.GetCommittedValue().Should().Be("ACME");
        vm.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Apply_WithEmptyText_ClearsCommittedAndIsActiveFalse()
    {
        var vm = new TextFilterFlyoutViewModel();
        vm.WorkingText = "ACME";
        vm.ApplyCommand.Execute().Subscribe();

        vm.IsOpen = true;
        vm.WorkingText = "";
        vm.ApplyCommand.Execute().Subscribe();

        vm.GetCommittedValue().Should().BeNull();
        vm.IsActive.Should().BeFalse();
    }

    [Fact]
    public void Apply_WithNullText_ClearsCommittedAndIsActiveFalse()
    {
        var vm = new TextFilterFlyoutViewModel();
        vm.WorkingText = "ACME";
        vm.ApplyCommand.Execute().Subscribe();

        vm.IsOpen = true;
        vm.WorkingText = null;
        vm.ApplyCommand.Execute().Subscribe();

        vm.GetCommittedValue().Should().BeNull();
        vm.IsActive.Should().BeFalse();
    }

    [Fact]
    public void Apply_FiresAppliedObservable()
    {
        var vm = new TextFilterFlyoutViewModel { WorkingText = "Test" };
        var appliedCount = 0;
        vm.Applied.Subscribe(_ => appliedCount++);

        vm.ApplyCommand.Execute().Subscribe();

        appliedCount.Should().Be(1);
    }

    [Fact]
    public void Apply_ClosesPopup()
    {
        var vm = new TextFilterFlyoutViewModel { WorkingText = "ACME" };
        vm.IsOpen = true;

        vm.ApplyCommand.Execute().Subscribe();

        vm.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void OpenFlyout_WhenFilterActive_SyncsWorkingTextFromCommitted()
    {
        var vm = new TextFilterFlyoutViewModel { WorkingText = "ACME" };
        vm.ApplyCommand.Execute().Subscribe();

        vm.WorkingText = "Changed";

        vm.IsOpen = true;

        vm.WorkingText.Should().Be("ACME");
    }

    [Fact]
    public void OpenFlyout_WhenNoFilter_WorkingTextIsNull()
    {
        var vm = new TextFilterFlyoutViewModel();
        vm.WorkingText = "Pending";

        vm.IsOpen = true;

        vm.WorkingText.Should().BeNull("no committed value, working text resets");
    }

    [Fact]
    public void DismissWithoutApply_DoesNotChangeCommittedValue()
    {
        var vm = new TextFilterFlyoutViewModel { WorkingText = "ACME" };
        vm.ApplyCommand.Execute().Subscribe();

        vm.IsOpen = true;
        vm.WorkingText = "Different";
        vm.IsOpen = false;

        vm.GetCommittedValue().Should().Be("ACME");
        vm.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Clear_ResetsCommittedAndWorkingTextAndIsActive()
    {
        var vm = new TextFilterFlyoutViewModel { WorkingText = "ACME" };
        vm.ApplyCommand.Execute().Subscribe();

        vm.Clear();

        vm.GetCommittedValue().Should().BeNull();
        vm.WorkingText.Should().BeNull();
        vm.IsActive.Should().BeFalse();
    }

    [Fact]
    public void Clear_DoesNotFireApplied()
    {
        var vm = new TextFilterFlyoutViewModel();
        var appliedCount = 0;
        vm.Applied.Subscribe(_ => appliedCount++);

        vm.Clear();

        appliedCount.Should().Be(0);
    }

    [Fact]
    public void ToggleOpenCommand_TogglesIsOpen()
    {
        var vm = new TextFilterFlyoutViewModel();

        vm.ToggleOpenCommand.Execute().Subscribe();
        vm.IsOpen.Should().BeTrue();

        vm.ToggleOpenCommand.Execute().Subscribe();
        vm.IsOpen.Should().BeFalse();
    }
}
