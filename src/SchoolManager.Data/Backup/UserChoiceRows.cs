using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Backup;

/// <summary>Each user's theme and sidebar, in the school's data or in the practice school.</summary>
internal static class UserChoiceRows
{
    public static UserChoices Read(DbConnectionFactory? database, long userId)
    {
        var plain = new UserChoices(Dark: false, SidebarFolded: false);

        if (database is null)
        {
            return plain;
        }

        var read = DatabaseGuard.Run(() =>
        {
            using var connection = database.Open();
            var row = connection.QuerySingleOrDefault<(string? Theme, long Folded)>(
                "SELECT theme, sidebar_folded FROM app_user WHERE id = @userId;", new { userId });

            return Result.Success(new UserChoices(row.Theme == "DARK", row.Folded == 1));
        });

        return read.IsSuccess ? read.Value : plain;
    }

    public static Result Save(DbConnectionFactory? database, long userId, UserChoices choices)
    {
        ArgumentNullException.ThrowIfNull(choices);

        if (database is null)
        {
            return Result.Success();
        }

        return DatabaseGuard.Run(() =>
        {
            using var connection = database.Open();
            connection.Execute(
                "UPDATE app_user SET theme = @theme, sidebar_folded = @folded WHERE id = @userId;",
                new { theme = choices.Dark ? "DARK" : "LIGHT", folded = choices.SidebarFolded ? 1 : 0, userId });

            return Result.Success(true);
        });
    }
}
