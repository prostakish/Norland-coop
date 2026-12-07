namespace Norland.ModLoader.Diagnostics;

public enum DiagnosticLevel
{
    Error,
    Warning,
    Info,
}

public sealed record Diagnostic(DiagnosticLevel Level, string Code, string Message);
