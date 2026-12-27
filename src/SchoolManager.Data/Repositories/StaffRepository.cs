using System.Globalization;
using Dapper;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>TBL-66. A staff row is never deleted (the database refuses it).</summary>
internal sealed class StaffRepository(UnitOfWork unit) : IStaff
{
    private const string Select = """
        SELECT s.id, s.staff_no, s.full_name, s.name_hindi, s.designation, s.phone, s.address, s.date_of_birth,
               s.joined_on, s.left_on, s.row_version, u.id AS user_id, u.username, u.role, u.is_active
        FROM staff s LEFT JOIN app_user u ON u.staff_id = s.id
        """;

    public IReadOnlyList<StaffRow> List()
    {
        unit.EnsureOpen();

        return unit.Connection
            .Query<Row>($"{Select} ORDER BY s.full_name COLLATE NOCASE, s.id;", transaction: unit.Transaction)
            .Select(Make)
            .ToList();
    }

    public StaffRow? Get(long id)
    {
        unit.EnsureOpen();

        return unit.Connection
            .Query<Row>($"{Select} WHERE s.id = @id;", new { id }, unit.Transaction)
            .Select(Make)
            .FirstOrDefault();
    }

    public StaffBank Bank(long id)
    {
        unit.EnsureOpen();

        return unit.Connection.QuerySingle<StaffBank>(
            """
            SELECT bank_name AS BankName, bank_account AS BankAccount, bank_ifsc AS BankIfsc,
                   pan AS Pan, uan AS Uan, esi_no AS EsiNo
            FROM staff WHERE id = @id;
            """,
            new { id },
            unit.Transaction);
    }

    public long Add(string staffNo, StaffDetails details, StaffBank bank, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO staff
                (staff_no, full_name, name_hindi, designation, phone, address, date_of_birth, joined_on,
                 bank_name, bank_account, bank_ifsc, pan, uan, esi_no, created_at, created_by)
            VALUES
                (@staffNo, @FullName, @NameHindi, @Designation, @Phone, @Address, @born, @joined,
                 @BankName, @BankAccount, @BankIfsc, @Pan, @Uan, @EsiNo, @at, @by)
            RETURNING id;
            """,
            Values(details, bank, new { staffNo, by, at = Text(at) }),
            unit.Transaction);
    }

    public void Change(long id, StaffDetails details, StaffBank? bank, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();

        unit.Connection.Execute(
            """
            UPDATE staff SET full_name = @FullName, name_hindi = @NameHindi, designation = @Designation,
                phone = @Phone, address = @Address, date_of_birth = @born, joined_on = @joined,
                updated_at = @at, updated_by = @by, row_version = row_version + 1
            WHERE id = @id;
            """,
            Values(details, new StaffBank(null, null, null, null, null, null), new { id, by, at = Text(at) }),
            unit.Transaction);

        if (bank is not null)
        {
            unit.Connection.Execute(
                """
                UPDATE staff SET bank_name = @BankName, bank_account = @BankAccount, bank_ifsc = @BankIfsc,
                    pan = @Pan, uan = @Uan, esi_no = @EsiNo WHERE id = @id;
                """,
                new { id, bank.BankName, bank.BankAccount, bank.BankIfsc, bank.Pan, bank.Uan, bank.EsiNo },
                unit.Transaction);
        }
    }

    public void SetLeft(long id, DateOnly leftOn, long by, DateTimeOffset at) => Run(
        "UPDATE staff SET left_on = @day, updated_at = @at, updated_by = @by, row_version = row_version + 1 WHERE id = @id;",
        new { id, day = Text(leftOn), by, at = Text(at) });

    public void Rejoin(long id, DateOnly joinedOn, long by, DateTimeOffset at) => Run(
        "UPDATE staff SET left_on = NULL, joined_on = @day, updated_at = @at, updated_by = @by, "
            + "row_version = row_version + 1 WHERE id = @id;",
        new { id, day = Text(joinedOn), by, at = Text(at) });

    public IReadOnlyList<LoginChoice> Logins()
    {
        unit.EnsureOpen();

        return unit.Connection
            .Query<(long Id, string Username, string Name, string Role, long? StaffId)>(
                """
                SELECT id, username, display_name, role, staff_id FROM app_user
                WHERE role <> 'SYSTEM' ORDER BY display_name COLLATE NOCASE, id;
                """,
                transaction: unit.Transaction)
            .Select(row => new LoginChoice(row.Id, row.Username, row.Name, RoleOf(row.Role), row.StaffId))
            .ToList();
    }

    private static object Values(StaffDetails details, StaffBank bank, object more)
    {
        var parameters = new DynamicParameters(new
        {
        details.FullName,
        details.NameHindi,
        details.Designation,
        details.Phone,
        details.Address,
        born = details.DateOfBirth is { } born ? Text(born) : null,
        joined = details.JoinedOn is { } joined ? Text(joined) : null,
        bank.BankName,
        bank.BankAccount,
        bank.BankIfsc,
        bank.Pan,
        bank.Uan,
        bank.EsiNo,
        });
        parameters.AddDynamicParams(more);
        return parameters;
    }

    private void Run(string sql, object values)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(sql, values, unit.Transaction);
    }

    private static StaffRow Make(Row row) => new(
        row.id,
        row.staff_no,
        new StaffDetails(
            row.full_name, row.name_hindi, row.designation, row.phone, row.address,
            row.date_of_birth is null ? null : Day(row.date_of_birth), Day(row.joined_on)),
        row.left_on is null ? null : Day(row.left_on),
        row.row_version,
        row.user_id,
        row.username,
        row.role is null ? null : RoleOf(row.role),
        row.is_active == 1);

    private static Role RoleOf(string text) => text switch
    {
        "PRINCIPAL" => Role.Principal,
        "ADMIN" => Role.Admin,
        "ACCOUNTANT" => Role.Accountant,
        "ADMISSION" => Role.AdmissionClerk,
        "RECEPTION" => Role.Receptionist,
        "TEACHER" => Role.Teacher,
        _ => Role.System,
    };

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Text(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    // Named as the columns are.
    private sealed class Row
    {
        public long id { get; set; }

        public string staff_no { get; set; } = "";

        public string full_name { get; set; } = "";

        public string? name_hindi { get; set; }

        public string designation { get; set; } = "";

        public string? phone { get; set; }

        public string? address { get; set; }

        public string? date_of_birth { get; set; }

        public string joined_on { get; set; } = "";

        public string? left_on { get; set; }

        public long row_version { get; set; }

        public long? user_id { get; set; }

        public string? username { get; set; }

        public string? role { get; set; }

        public long? is_active { get; set; }
    }
}
