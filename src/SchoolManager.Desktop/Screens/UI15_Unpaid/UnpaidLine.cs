using System.ComponentModel;
using SchoolManager.Application.Fees;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI15_Unpaid;

/// <summary>One line of the table, with its tick box.</summary>
public sealed class UnpaidLine(UnpaidStudent row) : INotifyPropertyChanged
{
    private bool _isTicked;

    public event PropertyChangedEventHandler? PropertyChanged;

    public UnpaidStudent Row => row;

    public string Name => row.Name;

    // Somebody who left still owes, and is reached in another way than a student in class.
    public string Class => !row.HasLeft ? row.ClassName : row.ClassName.Length == 0 ? "Left" : $"{row.ClassName} (left)";

    public string Phone => row.Phone ?? string.Empty;

    public string OldestDue => IndianFormat.Date(row.OldestDue);

    public string DaysLate => IndianFormat.Count(row.DaysLate);

    public string Total => IndianFormat.Rupees(row.Total);

    /// <summary>What a screen reader says for the tick box.</summary>
    public string TickLabel => $"Tick {row.Name}, {Class}";

    public string CollectLabel => $"Collect fee from {row.Name}, {Class}";

    public bool IsTicked
    {
        get => _isTicked;
        set
        {
            if (_isTicked != value)
            {
                _isTicked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsTicked)));
            }
        }
    }
}
