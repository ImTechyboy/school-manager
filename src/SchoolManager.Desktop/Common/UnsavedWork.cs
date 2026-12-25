using System.Windows;
using System.Windows.Media;

namespace SchoolManager.Desktop.Common;

/// <summary>A part that can hold changes not yet saved. Closing the app asks first.</summary>
public interface IUnsavedWork
{
    bool HasUnsavedWork { get; }
}

public static class UnsavedWork
{
    /// <summary>Whether anything on the screen holds unsaved changes.</summary>
    public static bool In(DependencyObject root)
    {
        ArgumentNullException.ThrowIfNull(root);

        if (root is IUnsavedWork { HasUnsavedWork: true })
        {
            return true;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (In(VisualTreeHelper.GetChild(root, i)))
            {
                return true;
            }
        }

        return false;
    }
}
