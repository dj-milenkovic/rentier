namespace Rentier.Application.Commands;

/// <summary>
/// Imports from the web the Serbian public holidays of the current and next year when they are
/// not imported yet. Run at startup; a failure is retried at the next start, and any year a
/// calculation needs is imported on demand anyway.
/// </summary>
public sealed record EnsureHolidaysImportedCommand;
