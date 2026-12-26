using System.Windows.Input;

namespace SchoolManager.Desktop.Common;

/// <summary>What a key does anywhere in the main window.</summary>
public enum Shortcut
{
    None,
    Search,
    MainButton,
    NewItem,
    Print,
    CollectFee,
    Lock,
    Close,
}

/// <summary>The keys of UI_GUIDE.md section 8. F1 comes with its help pages in TASK-079.</summary>
public static class Shortcuts
{
    public static Shortcut Of(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.K, ModifierKeys.Control) => Shortcut.Search,
        (Key.S, ModifierKeys.Control) => Shortcut.MainButton,
        (Key.N, ModifierKeys.Control) => Shortcut.NewItem,
        (Key.P, ModifierKeys.Control) => Shortcut.Print,
        (Key.F, ModifierKeys.Alt) => Shortcut.CollectFee,
        (Key.L, ModifierKeys.Control) => Shortcut.Lock,
        (Key.Escape, _) => Shortcut.Close,
        _ => Shortcut.None,
    };
}
