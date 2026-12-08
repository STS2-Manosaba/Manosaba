using System.Text;

/// <summary>Drops per-turn debug lines that mod code writes straight to Console (e.g. "[Ribbon] ...") unless -vv.</summary>
sealed class ModDebugFilter(TextWriter inner) : TextWriter
{
    static readonly string[] Prefixes = { "[Ribbon]", "Collected power ", "No valid teammates found" };
    readonly StringBuilder line = new();
    public override Encoding Encoding => inner.Encoding;

    public override void Write(char value)
    {
        if (value == '\n') { Flush1(); return; }
        line.Append(value);
    }

    public override void Write(string? value)
    {
        if (value == null) return;
        foreach (var ch in value) Write(ch);
    }

    public override void WriteLine(string? value) { Write(value); Flush1(); }
    public override void WriteLine() => Flush1();

    void Flush1()
    {
        var s = line.ToString().TrimEnd('\r');
        line.Clear();
        foreach (var p in Prefixes)
            if (s.StartsWith(p, StringComparison.Ordinal)) return;
        inner.WriteLine(s);
    }

    public override void Flush() { if (line.Length > 0) Flush1(); inner.Flush(); }
}
