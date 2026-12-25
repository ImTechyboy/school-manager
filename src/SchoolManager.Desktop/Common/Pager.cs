using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SchoolManager.Application.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Common;

/// <summary>"51 to 100 of 5,000", with Previous and Next. It takes no room while there are no rows.</summary>
public sealed class Pager : Control
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(IPagedRows), typeof(Pager),
        new PropertyMetadata(null, (sender, e) => ((Pager)sender).UseSource((IPagedRows?)e.OldValue)));

    private TextBlock? _count;
    private ButtonBase? _previous;
    private ButtonBase? _next;

    public IPagedRows? Source
    {
        get => (IPagedRows?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _count = GetTemplateChild("PART_Count") as TextBlock;
        _previous = GetTemplateChild("PART_Previous") as ButtonBase;
        _next = GetTemplateChild("PART_Next") as ButtonBase;

        if (_previous is not null)
        {
            _previous.Click += (_, _) => Source!.Page--;
        }

        if (_next is not null)
        {
            _next.Click += (_, _) => Source!.Page++;
        }

        Refresh();
    }

    private void UseSource(IPagedRows? old)
    {
        if (old is not null)
        {
            old.Changed -= OnRowsChanged;
        }

        if (Source is not null)
        {
            Source.Changed += OnRowsChanged;
        }

        Refresh();
    }

    private void OnRowsChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        Visibility = Source is { Count: > 0 } ? Visibility.Visible : Visibility.Hidden;

        if (Source is not { Count: > 0 } rows || _count is null || _previous is null || _next is null)
        {
            return;
        }

        var first = ((rows.Page - 1) * rows.PageSize) + 1;
        var last = Math.Min(rows.Page * rows.PageSize, rows.Count);
        _count.Text = $"{IndianFormat.Count(first)} to {IndianFormat.Count(last)} of {IndianFormat.Count(rows.Count)}";
        _previous.IsEnabled = rows.Page > 1;
        _next.IsEnabled = rows.Page < rows.PageCount;
    }
}
