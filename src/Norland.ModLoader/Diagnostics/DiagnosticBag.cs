namespace Norland.ModLoader.Diagnostics;

public sealed class DiagnosticBag
{
    private readonly List<Diagnostic> _items = new();

    public IReadOnlyList<Diagnostic> Items => _items;

    public int ErrorCount => _items.Count(d => d.Level == DiagnosticLevel.Error);

    public int WarningCount => _items.Count(d => d.Level == DiagnosticLevel.Warning);

    public bool HasErrors => ErrorCount > 0;

    public void Error(string code, string message)
    {
        _items.Add(new Diagnostic(DiagnosticLevel.Error, code, message));
    }

    public void Warning(string code, string message)
    {
        _items.Add(new Diagnostic(DiagnosticLevel.Warning, code, message));
    }

    public void Info(string code, string message)
    {
        _items.Add(new Diagnostic(DiagnosticLevel.Info, code, message));
    }
}
