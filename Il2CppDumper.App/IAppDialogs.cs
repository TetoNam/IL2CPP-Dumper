namespace Il2CppDumper.App;

/// <summary>Questions the app asks the user. Implementations must be callable from any thread.</summary>
public interface IAppDialogs
{
    /// <summary>Yes/no.</summary>
    bool Confirm(string message);

    /// <summary>Folder picker; null when cancelled.</summary>
    string? PickFolder(string title);

    /// <summary>Pick GameAssembly.dll and global-metadata.dat by hand; null when cancelled.</summary>
    (string Binary, string Metadata)? PickFilesManually();

    /// <summary>Pick one item; null when cancelled.</summary>
    int? Choose(string title, IReadOnlyList<string> items);

    /// <summary>Free text (hex addresses for <see cref="GuiPrompts"/>); null when cancelled.</summary>
    string? AskText(string title, string prompt);

    /// <summary>Save-file picker; null when cancelled.</summary>
    string? PickSaveFile(string title, string defaultName);

    void ShowError(string message);

    /// <summary>Multi-line text editor showing the original; null when cancelled.</summary>
    string? EditText(string title, string original, string current);

    /// <summary>One value (number, true/false); null when cancelled.</summary>
    string? AskValue(string title, string prompt, string initial);

    /// <summary>Open-file picker; null when cancelled.</summary>
    string? PickOpenFile(string title, string filter);
}
