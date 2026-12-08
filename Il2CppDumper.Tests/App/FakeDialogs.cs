using Il2CppDumper.App;

namespace Il2CppDumper.Tests.App;

/// <summary>Scripted answers for <see cref="IAppDialogs"/>. An unexpected question throws so tests notice it.</summary>
public sealed class FakeDialogs : IAppDialogs
{
    public Queue<bool> Confirms { get; } = new();
    public Queue<string?> Folders { get; } = new();
    public Queue<(string Binary, string Metadata)?> Files { get; } = new();
    public Queue<int?> Choices { get; } = new();
    public Queue<string?> Texts { get; } = new();
    public Queue<string?> SaveFiles { get; } = new();
    public Queue<string?> Edits { get; } = new();
    public Queue<string?> Values { get; } = new();
    public Queue<string?> OpenFiles { get; } = new();

    /// <summary>Every question asked, as "Method: message".</summary>
    public List<string> Asked { get; } = [];
    public List<string> Errors { get; } = [];

    private T Next<T>(Queue<T> q, string what)
    {
        Asked.Add(what);
        return q.Count > 0 ? q.Dequeue() : throw new InvalidOperationException($"unexpected question: {what}");
    }

    public bool Confirm(string message) => Next(Confirms, $"Confirm: {message}");
    public string? PickFolder(string title) => Next(Folders, $"PickFolder: {title}");
    public (string Binary, string Metadata)? PickFilesManually() => Next(Files, "PickFilesManually");
    public int? Choose(string title, IReadOnlyList<string> items) => Next(Choices, $"Choose: {title}: {string.Join(", ", items)}");
    public string? AskText(string title, string prompt) => Next(Texts, $"AskText: {title}");
    public string? PickSaveFile(string title, string defaultName) => Next(SaveFiles, $"PickSaveFile: {title}");
    public string? EditText(string title, string original, string current) => Next(Edits, $"EditText: {title}");
    public string? AskValue(string title, string prompt, string initial) => Next(Values, $"AskValue: {title}: {prompt}");
    public string? PickOpenFile(string title, string filter) => Next(OpenFiles, $"PickOpenFile: {title}");

    public void ShowError(string message)
    {
        Asked.Add($"ShowError: {message}");
        Errors.Add(message);
    }
}
