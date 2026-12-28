using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>How the certificates look, kept in four settings (DEC-121, TASK-081).</summary>
public sealed class CertificateLookStore(DbConnectionFactory connections, IClock clock) : ICertificateLookStore
{
    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<CertificateLook> Read() => _work.Run(work => Result.Success(Look((UnitOfWork)work)));

    public Result Save(CertificateLook look, LetterheadPicture? picture, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var before = Look(unit);

            // A new picture is a new attachment. The old one is kept, because earlier certificates refer to it.
            if (picture is not null)
            {
                var mime = LetterheadRules.Read(picture.Content)!.Value.Mime;
                var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(picture.Content));
                var id = Dapper.SqlMapper.QuerySingle<long>(
                    unit.Connection,
                    "INSERT INTO attachment (kind, file_name, mime_type, sha256, content, created_at, created_by) "
                    + "VALUES ('DOCUMENT', @FileName, @mime, @sha, @Content, @now, @user) RETURNING id;",
                    new
                    {
                        picture.FileName,
                        mime,
                        sha,
                        picture.Content,
                        now = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
                        user = user.Id,
                    },
                    unit.Transaction);
                unit.History.Add(user, new HistoryEntry("ADD", "attachment", id, NewValues: new { kind = "DOCUMENT", fileName = picture.FileName, sha256 = sha }));
                look = look with { LetterheadId = id };
            }

            if (look == before)
            {
                return Result.Success(true);
            }

            // One entry for each setting that changed: who changed it, and the old and new choice.
            var steps = new Func<Result>[]
            {
                () => Change(unit, Settings.CertificateDesign, before.Design, look.Design, user),
                () => Change(unit, Settings.LetterheadId, before.LetterheadId, look.LetterheadId, user),
                () => Change(unit, Settings.LetterheadTopMm, before.TopMm, look.TopMm, user),
                () => Change(unit, Settings.LetterheadBottomMm, before.BottomMm, look.BottomMm, user),
            };
            var saved = Result.Success();

            foreach (var step in steps)
            {
                saved = step();

                if (!saved.IsSuccess)
                {
                    break;
                }
            }

            if (!saved.IsSuccess)
            {
                return Result.Failure<bool>(saved.Error!);
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    public Result<SchoolSnapshot?> School() => _work.Run(work => Result.Success(ReceiptRepository.School((UnitOfWork)work)));

    public Result<bool> HindiNames() => _work.Run(work => Result.Success(((UnitOfWork)work).Settings.Get(Settings.ReceiptHindi)));

    public Result<byte[]?> Logo(long logoId) => _work.Run(work => Result.Success(
        Dapper.SqlMapper.Query<byte[]?>(
            ((UnitOfWork)work).Connection, "SELECT content FROM attachment WHERE id = @logoId;", new { logoId }, ((UnitOfWork)work).Transaction)
            .SingleOrDefault()));

    private static CertificateLook Look(UnitOfWork unit) => new(
        unit.Settings.Get(Settings.CertificateDesign), unit.Settings.Get(Settings.LetterheadId),
        unit.Settings.Get(Settings.LetterheadTopMm), unit.Settings.Get(Settings.LetterheadBottomMm));

    private static Result Change<T>(UnitOfWork unit, Setting<T> setting, T before, T after, CurrentUser user)
    {
        if (EqualityComparer<T>.Default.Equals(before, after))
        {
            return Result.Success();
        }

        var saved = unit.Settings.Set(setting, after, user);

        if (saved.IsSuccess)
        {
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "app_setting",
                OldValues: new { setting = setting.Key, value = setting.Write(before) },
                NewValues: new { setting = setting.Key, value = setting.Write(after) }));
        }

        return saved;
    }
}
