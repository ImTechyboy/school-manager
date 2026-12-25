using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>The receipts of the quick search (UI-09), found by their number.</summary>
public sealed partial class ReceiptRepository
{
    /// <summary>For "12", receipt 0012 of the newest year comes first, before 0112 and 0120.</summary>
    internal static SearchGroup<ReceiptRow> Best(UnitOfWork unit, IReadOnlyList<string> words, int most)
    {
        // Receipt numbers have no letters, so for a name nothing is read.
        if (words is not [var number] || !number.All(c => char.IsAsciiDigit(c) || c is '-' or '/'))
        {
            return SearchGroup<ReceiptRow>.None;
        }

        var found = Query<(long Id, long All)>(
                unit,
                """
                SELECT id, count(*) OVER () FROM receipt WHERE instr(receipt_no, @number) > 0
                ORDER BY receipt_no <> @number, CAST(substr(receipt_no, instr(receipt_no, '/') + 1) AS INTEGER) <> @plain,
                    receipt_date DESC, id DESC
                LIMIT @most;
                """,
                new
                {
                    number,
                    plain = long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var plain) ? plain : -1,
                    most,
                })
            .ToList();

        if (found.Count == 0)
        {
            return SearchGroup<ReceiptRow>.None;
        }

        var rows = Query<RecordRow>(unit, $"{Columns} WHERE r.id IN ({string.Join(", ", found.Select(one => one.Id))});")
            .Select(Row)
            .ToDictionary(row => row.Id);

        return new SearchGroup<ReceiptRow>(found.Select(one => rows[one.Id]).ToList(), (int)found[0].All - found.Count);
    }
}
