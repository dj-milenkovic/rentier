using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;

namespace Rentier.Desktop.ViewModels;

/// <summary>
/// Bundles the Application-layer handlers <see cref="ManualFilingViewModel"/> depends on.
/// Keeps the ViewModel constructor within the 7-parameter limit (Sonar S107) without
/// hiding any dependency: every member is resolved from DI exactly as before.
/// </summary>
public sealed record ManualFilingHandlers(
    ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>> Calculate,
    ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>> Create,
    IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> GetProfile);
