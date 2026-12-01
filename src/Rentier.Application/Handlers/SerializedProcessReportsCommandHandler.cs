using Microsoft.Extensions.Logging;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Logging;
using Rentier.Application.Services;

namespace Rentier.Application.Handlers;

/// <summary>
/// Decorates report processing so only one run works at a time across the app. Without it, Sync and
/// Import (both off the UI thread) could process the same <c>Init</c> reports in parallel and file
/// them twice.
/// </summary>
public sealed class SerializedProcessReportsCommandHandler
    : ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>>
{
    private readonly ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>> _inner;
    private readonly ReportProcessingGate _gate;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SerializedProcessReportsCommandHandler> _logger;

    public SerializedProcessReportsCommandHandler(
        ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>> inner,
        ReportProcessingGate gate,
        TimeProvider timeProvider,
        ILogger<SerializedProcessReportsCommandHandler> logger)
    {
        _inner = inner;
        _gate = gate;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<ProcessReportsResult, Error>> HandleAsync(
        ProcessReportsCommand command, CancellationToken ct = default)
    {
        if (!_gate.TryEnter())
        {
            command.Progress?.Report(new SyncProgressEntry(
                _timeProvider.GetLocalNow(),
                "Waiting for another report-processing run to finish...",
                SyncProgressSeverity.Info));
            _logger.ReportProcessingQueued();

            // If this throws (cancelled), the gate was never entered, so it is not exited.
            await _gate.EnterAsync(ct);
        }

        try
        {
            return await _inner.HandleAsync(command, ct);
        }
        finally
        {
            _gate.Exit();
        }
    }
}
