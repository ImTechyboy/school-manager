using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using SchoolManager.Application.Common;

namespace SchoolManager.Desktop.Common;

public enum ListState
{
    Rows,
    Loading,
    Empty,
    NoMatch,
    Error,
}

/// <summary>
/// The List pattern (UI_GUIDE.md section 7): filters in one row, the table, then the footer. The screen
/// sets <see cref="State"/>; the words for no match and for an error are the same on every list.
/// </summary>
public sealed class ListPage : Control
{
    /// <summary>Nothing is said about waiting before this (UI_GUIDE.md section 6).</summary>
    public static readonly TimeSpan WaitBeforeLoadingText = TimeSpan.FromMilliseconds(300);

    public static readonly DependencyProperty FiltersProperty = Register<object?>(nameof(Filters), null);
    public static readonly DependencyProperty TableProperty = Register<object?>(nameof(Table), null);
    public static readonly DependencyProperty SourceProperty = Register<IPagedRows?>(nameof(Source), null);
    public static readonly DependencyProperty EmptyTextProperty = Register(nameof(EmptyText), string.Empty);
    public static readonly DependencyProperty EmptyActionsProperty = Register<object?>(nameof(EmptyActions), null);
    public static readonly DependencyProperty LoadingTextProperty = Register(nameof(LoadingText), "Loading...");
    public static readonly DependencyProperty ActionsProperty = Register<object?>(nameof(Actions), null);
    public static readonly DependencyProperty CanExportProperty = Register(nameof(CanExport), false);

    public static readonly DependencyProperty IsExportOnProperty = Register(nameof(IsExportOn), true);

    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(ListState), typeof(ListPage),
        new PropertyMetadata(ListState.Rows, (sender, _) => ((ListPage)sender).Wait()));

    private static readonly DependencyPropertyKey IsWaitingKey = DependencyProperty.RegisterReadOnly(
        nameof(IsWaiting), typeof(bool), typeof(ListPage), new PropertyMetadata(false));

    public static readonly DependencyProperty IsWaitingProperty = IsWaitingKey.DependencyProperty;

    private readonly DispatcherTimer _wait = new() { Interval = WaitBeforeLoadingText };

    public ListPage() => _wait.Tick += (_, _) =>
    {
        _wait.Stop();
        SetValue(IsWaitingKey, true);
    };

    public event EventHandler? ClearFiltersClicked;

    public event EventHandler? RetryClicked;

    public event EventHandler? ExcelClicked;

    public event EventHandler? PrintClicked;

    public object? Filters
    {
        get => GetValue(FiltersProperty);
        set => SetValue(FiltersProperty, value);
    }

    public object? Table
    {
        get => GetValue(TableProperty);
        set => SetValue(TableProperty, value);
    }

    /// <summary>The same rows as the table's, for the pager.</summary>
    public IPagedRows? Source
    {
        get => (IPagedRows?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public ListState State
    {
        get => (ListState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    public object? EmptyActions
    {
        get => GetValue(EmptyActionsProperty);
        set => SetValue(EmptyActionsProperty, value);
    }

    public string LoadingText
    {
        get => (string)GetValue(LoadingTextProperty);
        set => SetValue(LoadingTextProperty, value);
    }

    /// <summary>The page's own footer buttons, on the right.</summary>
    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    /// <summary>Shows Excel and Print. False unless the role allows exporting.</summary>
    public bool CanExport
    {
        get => (bool)GetValue(CanExportProperty);
        set => SetValue(CanExportProperty, value);
    }

    /// <summary>False while the list is being printed or saved.</summary>
    public bool IsExportOn
    {
        get => (bool)GetValue(IsExportOnProperty);
        set => SetValue(IsExportOnProperty, value);
    }

    public Button? PrintButton => GetTemplateChild("PART_Print") as Button;

    public Button? ExcelButton => GetTemplateChild("PART_Excel") as Button;

    /// <summary>Loading has taken long enough to say so.</summary>
    public bool IsWaiting => (bool)GetValue(IsWaitingProperty);

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Wire("PART_ClearFilters", () => ClearFiltersClicked?.Invoke(this, EventArgs.Empty));
        Wire("PART_Retry", () => RetryClicked?.Invoke(this, EventArgs.Empty));
        Wire("PART_Excel", () => ExcelClicked?.Invoke(this, EventArgs.Empty));
        Wire("PART_Print", () => PrintClicked?.Invoke(this, EventArgs.Empty));
    }

    private static DependencyProperty Register<T>(string name, T start) =>
        DependencyProperty.Register(name, typeof(T), typeof(ListPage), new PropertyMetadata(start));

    private void Wire(string part, Action click)
    {
        if (GetTemplateChild(part) is ButtonBase button)
        {
            button.Click += (_, _) => click();
        }
    }

    private void Wait()
    {
        _wait.Stop();
        SetValue(IsWaitingKey, false);

        if (State == ListState.Loading)
        {
            _wait.Start();
        }
    }
}
