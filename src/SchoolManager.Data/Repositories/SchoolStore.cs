using System.Globalization;
using System.Security.Cryptography;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>The school's details and logo (TBL-02, TBL-07).</summary>
public sealed class SchoolStore(DbConnectionFactory connections, IClock clock) : ISchoolStore
{
    private const string NotSetUp = "The school is not set up yet.";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<SchoolPage> Read() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        return Row(unit) is { } row
            ? Result.Success(new SchoolPage(row.Profile, row.Version, Logo(unit, row.LogoId)))
            : Result.Failure<SchoolPage>(new AppError(AppErrorKind.Rule, NotSetUp));
    });

    public Result<string?> ReadLicenceKey() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        return Result.Success(unit.Connection.QuerySingleOrDefault<string?>(
            "SELECT licence_key FROM school_profile WHERE id = 1;", transaction: unit.Transaction));
    });

    public Result Save(SchoolProfile profile, long version, LogoChange? logo, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Row(unit) is not { } old)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, NotSetUp));
            }

            if (old.Version != version)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, ConcurrentChange.Message));
            }

            if (old.Profile == profile && logo is null)
            {
                return Result.Success(true);
            }

            var now = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            var logoId = old.LogoId;

            if (logo is not null)
            {
                // The old picture stays in the data: nothing saved is deleted.
                logoId = null;

                if (logo.New is { } picture)
                {
                    unit.EnsureOpen();
                    logoId = unit.Connection.ExecuteScalar<long>(
                        """
                        INSERT INTO attachment (kind, file_name, mime_type, sha256, content, created_at, created_by)
                        VALUES ('LOGO', @FileName, @MimeType, @sha, @Content, @now, @user) RETURNING id;
                        """,
                        new
                        {
                            picture.FileName,
                            picture.MimeType,
                            sha = Convert.ToHexStringLower(SHA256.HashData(picture.Content)),
                            picture.Content,
                            now,
                            user = user.Id,
                        },
                        unit.Transaction);
                }
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                """
                UPDATE school_profile SET name = @Name, name_hindi = @NameHindi, address = @Address,
                    address_hindi = @AddressHindi, phone = @Phone, email = @Email, board = @Board,
                    affiliation_no = @AffiliationNo, udise_code = @UdiseCode, registration_no = @RegistrationNo,
                    gstin = @Gstin, logo_id = @logoId, updated_at = @now, updated_by = @user,
                    row_version = row_version + 1
                WHERE id = 1;
                """,
                new
                {
                    profile.Name,
                    profile.NameHindi,
                    profile.Address,
                    profile.AddressHindi,
                    profile.Phone,
                    profile.Email,
                    profile.Board,
                    profile.AffiliationNo,
                    profile.UdiseCode,
                    profile.RegistrationNo,
                    profile.Gstin,
                    logoId,
                    now,
                    user = user.Id,
                },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry(
                "EDIT", "school_profile", 1,
                OldValues: new { school = old.Profile, logoId = old.LogoId },
                NewValues: new { school = profile, logoId }));
            work.Commit();
            return Result.Success(true);
        });
    }

    private static byte[]? Logo(UnitOfWork unit, long? id) => id is null
        ? null
        : unit.Connection.QuerySingleOrDefault<byte[]>(
            "SELECT content FROM attachment WHERE id = @id;", new { id }, unit.Transaction);

    private static (SchoolProfile Profile, long Version, long? LogoId)? Row(UnitOfWork unit)
    {
        var row = unit.Connection.QuerySingleOrDefault(
            """
            SELECT name, name_hindi, address, address_hindi, phone, email, board, affiliation_no, udise_code,
                registration_no, gstin, row_version, logo_id
            FROM school_profile WHERE id = 1;
            """,
            transaction: unit.Transaction);

        if (row is null)
        {
            return null;
        }

        var profile = new SchoolProfile(
            (string)row.name, (string?)row.name_hindi, (string)row.address, (string?)row.address_hindi,
            (string)row.phone, (string?)row.email, (string?)row.board, (string?)row.affiliation_no,
            (string?)row.udise_code, (string?)row.registration_no, (string?)row.gstin);

        return (profile, (long)row.row_version, (long?)row.logo_id);
    }
}
