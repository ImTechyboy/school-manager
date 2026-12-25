using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>Typed values from <c>app_setting</c> (TBL-03).</summary>
internal sealed class SettingsRepository(UnitOfWork unit, IClock clock) : ISettings
{
    public T Get<T>(Setting<T> setting)
    {
        ArgumentNullException.ThrowIfNull(setting);

        var text = Stored(setting.Key)
            ?? throw new InvalidOperationException($"The setting {setting.Key} is missing.");

        return setting.TryRead(text, out var value)
            ? value
            : throw new InvalidOperationException($"The setting {setting.Key} holds a value that is not allowed.");
    }

    public Result Set<T>(Setting<T> setting, T value, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(user);

        var text = value is null ? "" : setting.Write(value);
        var isStartDate = setting.Key == Settings.FeesStartDate.Key;

        // An empty start date means "not set up". It can be read, but never saved.
        if (!setting.TryRead(text, out _) || (isStartDate && text.Length == 0))
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "That value is not allowed."));
        }

        // RULE-26: fixed once any student has a fee or previous dues. Both are rows in charge.
        if (isStartDate && text != Stored(setting.Key)
            && unit.Connection.ExecuteScalar<bool>("SELECT EXISTS (SELECT 1 FROM charge);", transaction: unit.Transaction))
        {
            return Result.Failure(new AppError(
                AppErrorKind.Rule,
                "The fees start date cannot be changed once a student has a fee."));
        }

        unit.Connection.Execute(
            """
            INSERT INTO app_setting (key, value, updated_at, updated_by) VALUES (@Key, @Text, @Now, @User)
            ON CONFLICT (key) DO UPDATE SET value = @Text, updated_at = @Now, updated_by = @User;
            """,
            new
            {
                setting.Key,
                Text = text,
                Now = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                User = user.Id,
            },
            unit.Transaction);

        return Result.Success();
    }

    private string? Stored(string key)
    {
        unit.EnsureOpen();

        return unit.Connection.QuerySingleOrDefault<string>(
            "SELECT value FROM app_setting WHERE key = @Key;",
            new { Key = key },
            unit.Transaction);
    }
}
