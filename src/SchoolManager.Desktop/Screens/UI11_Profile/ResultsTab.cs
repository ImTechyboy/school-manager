using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>The finalised results of a student, newest year first, with each exam behind them. Read only (UI-11, TBL-60).</summary>
internal sealed class ResultsTab : UserControl
{
    public const string None = "No results are finalised yet.";

    public ResultsTab(IReadOnlyList<StudentResult> results)
    {
        Focusable = false;
        var page = new StackPanel { MaxWidth = 800, HorizontalAlignment = HorizontalAlignment.Left };

        if (results.Count == 0)
        {
            page.Children.Add(FormParts.Text(None));
        }

        foreach (var result in results)
        {
            var body = new StackPanel();
            var summary = string.Join(
                " · ", new[] { result.Percent is null ? null : $"Overall {result.Percent}", result.Grade is null ? null : $"Grade {result.Grade}", result.Outcome, result.Decision }
                    .Where(part => part is not null));
            body.Children.Add(FormParts.Text(summary, "Label", 8));

            foreach (var paper in result.Papers)
            {
                var line = $"{paper.Subject}, {paper.Exam}: {paper.Marks}{(paper.Percent is null ? string.Empty : $" ({paper.Percent})")}{(paper.Counted ? string.Empty : ", left out")}";
                body.Children.Add(FormParts.Text(line, "Body", 2));
            }

            var card = FormParts.Card($"{result.Year} · {result.Class}", body);
            card.Margin = new Thickness(0, 0, 0, 12);
            page.Children.Add(card);
        }

        Content = page;
    }
}
