namespace Rentier.Application.Repositories;

/// <summary>A report's stored statement: its file name and the original attachment bytes (null when none was stored).</summary>
public sealed record ReportAttachment(string ReportName, byte[]? Content);
