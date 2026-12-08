using System.Text;

namespace Il2CppDumper.App;

public enum DumpStage { Metadata, Binary, Searching, Dumping, Struct, DummyDll, Done }

/// <summary>Collects the engine's console output line by line and reports the dump stage it announces.</summary>
public sealed class LogCapture : TextWriter
{
    private readonly StringBuilder all = new();
    private readonly StringBuilder line = new();
    private readonly object gate = new();

    public event Action<string>? Line;
    public event Action<DumpStage>? Stage;

    public override Encoding Encoding => Encoding.UTF8;

    public string Text
    {
        get { lock (gate) { return all.ToString(); } }
    }

    public override void Write(char value)
    {
        string? done = null;
        lock (gate)
        {
            all.Append(value);
            if (value == '\n')
            {
                done = line.ToString().TrimEnd('\r');
                line.Clear();
            }
            else
            {
                line.Append(value);
            }
        }
        if (done != null)
        {
            Line?.Invoke(done);
            if (StageOf(done) is { } s)
            {
                Stage?.Invoke(s);
            }
        }
    }

    /// <summary>The stage a console line starts, or null.</summary>
    public static DumpStage? StageOf(string line) => line.Trim() switch
    {
        "Initializing metadata..." => DumpStage.Metadata,
        "Initializing il2cpp file..." => DumpStage.Binary,
        "Searching..." => DumpStage.Searching,
        "Dumping..." => DumpStage.Dumping,
        "Generate struct..." => DumpStage.Struct,
        "Generate dummy dll..." => DumpStage.DummyDll,
        _ => null,
    };

    /// <summary>Sends Console output to <paramref name="capture"/> until disposed, then restores the previous writer.</summary>
    public static IDisposable Redirect(LogCapture capture)
    {
        var previous = Console.Out;
        Console.SetOut(capture);
        return new Restore(previous);
    }

    private sealed class Restore(TextWriter previous) : IDisposable
    {
        public void Dispose() => Console.SetOut(previous);
    }
}
