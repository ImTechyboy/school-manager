using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// The history (RULE-42). Each row holds a SHA-256 of all its fields, including the hash of the row
/// before it, so a changed or removed row shows. Rows removed from the very end cannot be seen.
/// </summary>
internal sealed partial class AuditRepository(UnitOfWork unit, IClock clock) : IHistory
{
    // Hindi is kept as it is, not as \u codes.
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public long Add(CurrentUser user, HistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(entry);
        unit.EnsureOpen();

        var last = unit.Connection.QuerySingleOrDefault<Row>(
            "SELECT id, row_hash FROM audit_log ORDER BY id DESC LIMIT 1;",
            transaction: unit.Transaction);
        var row = new Row
        {
            id = (last?.id ?? 0) + 1,
            at = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            user_id = user.Id,
            user_name = user.Name,
            action = entry.Action,
            entity = entry.Entity,
            entity_id = entry.EntityId,
            reason = entry.Reason,
            old_json = WithoutSecrets(entry.OldValues),
            new_json = WithoutSecrets(entry.NewValues),
            prev_hash = last?.row_hash ?? "",
        };
        row.row_hash = Hash(row);

        unit.Connection.Execute(
            """
            INSERT INTO audit_log
                (id, at, user_id, user_name, action, entity, entity_id, reason, old_json, new_json, prev_hash, row_hash)
            VALUES
                (@id, @at, @user_id, @user_name, @action, @entity, @entity_id, @reason, @old_json, @new_json, @prev_hash, @row_hash);
            """,
            row,
            unit.Transaction);

        return row.id;
    }

    public long? FirstBadRow()
    {
        unit.EnsureOpen();
        var previous = "";

        foreach (var row in unit.Connection.Query<Row>(
            "SELECT * FROM audit_log ORDER BY id;",
            transaction: unit.Transaction,
            buffered: false))
        {
            if (row.prev_hash != previous || row.row_hash != Hash(row))
            {
                return row.id;
            }

            previous = row.row_hash;
        }

        return null;
    }

    // Each field is written with its length, so that text cannot move from one field to the next.
    private static string Hash(Row row)
    {
        var text = new StringBuilder();

        foreach (var field in new[]
        {
            row.id.ToString(CultureInfo.InvariantCulture), row.at, row.user_id.ToString(CultureInfo.InvariantCulture),
            row.user_name, row.action, row.entity, row.entity_id?.ToString(CultureInfo.InvariantCulture), row.reason,
            row.old_json, row.new_json, row.prev_hash,
        })
        {
            if (field is null)
            {
                text.Append("-;");
            }
            else
            {
                text.Append(CultureInfo.InvariantCulture, $"{field.Length}:{field};");
            }
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static string? WithoutSecrets(object? values)
    {
        if (values is null)
        {
            return null;
        }

        var node = JsonSerializer.SerializeToNode(values, Json) as JsonObject
            ?? throw new ArgumentException("History values are names with their values.", nameof(values));
        Remove(node);

        return node.ToJsonString(Json);
    }

    private static void Remove(JsonNode? node)
    {
        if (node is JsonObject named)
        {
            foreach (var name in named.Select(pair => pair.Key).ToArray())
            {
                if (IsSecret(name))
                {
                    named.Remove(name);
                }
                else
                {
                    Remove(named[name]);
                }
            }
        }
        else if (node is JsonArray list)
        {
            foreach (var item in list)
            {
                Remove(item);
            }
        }
    }

    // Passwords, PINs, codes and keys, by name. "udise_code" and the "key" of a setting are not secrets.
    private static bool IsSecret(string name)
    {
        var words = Word().Matches(name).Select(match => match.Value.ToLowerInvariant()).ToArray();
        var whole = string.Concat(words);

        return words.Any(word => word is "password" or "passwords" or "pin" or "pins" or "hash" or "secret")
            || whole is "code" or "codes" or "keys"
            || (words.Any(word => word is "code" or "codes") && words.Any(word => word is "recovery" or "reset"))
            || (words.Any(word => word is "key" or "keys")
                && words.Any(word => word is "recovery" or "data" or "licence" or "license" or "private" or "backup"));
    }

    // The words of password_hash, PinHash or RecoveryKey.
    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")]
    private static partial Regex Word();

    // Named as the columns are.
    private sealed class Row
    {
        public long id { get; set; }

        public string at { get; set; } = "";

        public long user_id { get; set; }

        public string user_name { get; set; } = "";

        public string action { get; set; } = "";

        public string entity { get; set; } = "";

        public long? entity_id { get; set; }

        public string? reason { get; set; }

        public string? old_json { get; set; }

        public string? new_json { get; set; }

        public string prev_hash { get; set; } = "";

        public string row_hash { get; set; } = "";
    }
}
