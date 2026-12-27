using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>UI-09: students and receipts for a few typed letters, in one read.</summary>
public sealed class SearchRepository(DbConnectionFactory connections, IClock clock) : ISearchQueries
{
    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<SearchResult> Find(SearchQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        var words = StudentSearch.Words(question.Text);

        return words.Count == 0
            ? Result.Success(new SearchResult(SearchGroup<StudentRow>.None, SearchGroup<ReceiptRow>.None))
            : _work.Run(work => StudentRepository.TeacherBlocked((UnitOfWork)work, question.TeacherId)
                ? Result.Failure<SearchResult>(TeacherScope.Off())
                : Result.Success(new SearchResult(
                StudentRepository.Best((UnitOfWork)work, words, question.TeacherId, question.Most),
                question.Receipts
                    ? ReceiptRepository.Best((UnitOfWork)work, words, question.Most)
                    : SearchGroup<ReceiptRow>.None)));
    }
}
