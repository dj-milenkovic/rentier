using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Microsoft.Extensions.Logging.Abstractions;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Xunit;

namespace Rentier.UnitTests.Application;

public class GetTaxpayerProfileQueryHandlerTests
{
    private readonly ITaxpayerProfileRepository _repo = Substitute.For<ITaxpayerProfileRepository>();
    private readonly GetTaxpayerProfileQueryHandler _handler;

    public GetTaxpayerProfileQueryHandlerTests()
    {
        _handler = new GetTaxpayerProfileQueryHandler(_repo, NullLogger<GetTaxpayerProfileQueryHandler>.Instance);
    }

    [Fact]
    public async Task HandleAsync_ExistingProfile_ReturnsMappedDto()
    {
        var id = Guid.NewGuid();
        var profile = new TaxpayerProfile(id, "1234567890123", "Marko", "Knez 1", "049",
            phoneNumber: "+381641234567", email: "m@test.com");
        _repo.GetAsync(TestContext.Current.CancellationToken).Returns(profile);

        var result = await _handler.HandleAsync(new GetTaxpayerProfileQuery(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.Id.Should().Be(id);
        result.Value.Jmbg.Should().Be("1234567890123");
        result.Value.PhoneNumber.Should().Be("+381641234567");
        result.Value.Email.Should().Be("m@test.com");
    }

    [Fact]
    public async Task HandleAsync_NoProfile_ReturnsSuccessWithNullDto()
    {
        _repo.GetAsync(TestContext.Current.CancellationToken).Returns((TaxpayerProfile?)null);

        var result = await _handler.HandleAsync(new GetTaxpayerProfileQuery(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task HandleAsync_RepositoryThrows_ReturnsInfrastructureFailure()
    {
        _repo.GetAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Database is locked"));

        var result = await _handler.HandleAsync(new GetTaxpayerProfileQuery(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be(ErrorCodes.INFRASTRUCTURE_ERROR);
        result.Error.Message.Should().Be("Database is locked");
    }
}
