using System.Data.Common;

namespace Dbx.Core.Access;

public sealed record SqlServerLogin(string Name, string Type, string? Sid, bool IsDisabled, string? DefaultDatabase, IReadOnlyList<string> Roles, bool IsProtected);
public sealed record SqlServerUser(string Name, string Type, string? Sid, IReadOnlyList<string> Roles, bool IsProtected, string? LoginName);
public sealed record SqlServerDatabase(string Name, string State, bool IsAccessible, IReadOnlyList<SqlServerUser> Users, IReadOnlyList<string> Roles, string? Warning);
public sealed record SqlServerInventory(IReadOnlyList<SqlServerLogin> Logins, IReadOnlyList<string> ServerRoles, IReadOnlyList<SqlServerDatabase> Databases, IReadOnlyList<string> Warnings)
{
    // The caller supplies a dedicated open connection; USE changes its database context.
    public static async Task<SqlServerInventory> LoadAsync(DbConnection connection, CancellationToken token)
    {
        var logins = new List<SqlServerLogin>();
        var serverRoles = new List<string>();
        var databases = new List<SqlServerDatabase>();
        var warnings = new List<string> { "Catalog results are subject to SQL Server metadata visibility permissions and may be incomplete." };
        var loginRoles = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT name, type_desc, sid, is_disabled, default_database_name, principal_id
            FROM sys.server_principals
            WHERE type IN ('S','U','G','E','X','C','K')
            ORDER BY name
            """;
        await using (var r = await cmd.ExecuteReaderAsync(token))
            while (await r.ReadAsync(token))
            {
                var roles = new List<string>();
                loginRoles.Add(r.GetString(0), roles);
                logins.Add(new(r.GetString(0), r.GetString(1), Sid(r, 2), r.GetBoolean(3), r.IsDBNull(4) ? null : r.GetString(4), roles, ProtectedLogin(r.GetString(0), r.GetString(1), r.GetInt32(5))));
            }
        cmd.CommandText = """
            SELECT name
            FROM sys.server_principals
            WHERE type = 'R'
            ORDER BY name
            """;
        await using (var r = await cmd.ExecuteReaderAsync(token))
            while (await r.ReadAsync(token)) serverRoles.Add(r.GetString(0));
        cmd.CommandText = """
            SELECT member.name, role.name
            FROM sys.server_role_members m
            JOIN sys.server_principals member ON member.principal_id=m.member_principal_id
            JOIN sys.server_principals role ON role.principal_id=m.role_principal_id
            ORDER BY role.name
            """;
        await using (var r = await cmd.ExecuteReaderAsync(token))
            while (await r.ReadAsync(token)) if (loginRoles.TryGetValue(r.GetString(0), out var roles)) roles.Add(r.GetString(1));
        cmd.CommandText = """
            SELECT name, state_desc, HAS_DBACCESS(name)
            FROM sys.databases
            ORDER BY name
            """;
        var dbs = new List<(string Name, string State, bool Accessible)>();
        await using (var r = await cmd.ExecuteReaderAsync(token))
            while (await r.ReadAsync(token)) dbs.Add((r.GetString(0), r.GetString(1), !r.IsDBNull(2) && Convert.ToInt32(r.GetValue(2)) == 1));
        foreach (var db in dbs)
            databases.Add(await LoadDatabaseAsync(cmd, db, logins, token));
        return new(logins, serverRoles, databases, warnings);
    }

    private static async Task<SqlServerDatabase> LoadDatabaseAsync(
        DbCommand cmd, (string Name, string State, bool Accessible) db,
        IReadOnlyList<SqlServerLogin> logins, CancellationToken token)
    {
        if (db.State != "ONLINE" || !db.Accessible)
        {
            return new(db.Name, db.State, false, [], [], "Database is offline or inaccessible.");
        }
        var users = new List<SqlServerUser>();
        var roles = new List<string>();
        var userRoles = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        try
        {
            cmd.CommandText = "USE [" + db.Name.Replace("]", "]]") + "]";
            await cmd.ExecuteNonQueryAsync(token);
            cmd.CommandText = """
                SELECT name, type_desc, sid, principal_id, authentication_type_desc
                FROM sys.database_principals
                WHERE type IN ('S','U','G','E','X','C','K')
                ORDER BY name
                """;
            await using (var r = await cmd.ExecuteReaderAsync(token))
                while (await r.ReadAsync(token))
                {
                    var sid = Sid(r, 2);
                    var auth = r.IsDBNull(4) ? "" : r.GetString(4);
                    var mapped = auth is "INSTANCE" or "WINDOWS" ? logins.FirstOrDefault(x => sid != null && x.Sid == sid)?.Name : null;
                    var memberships = new List<string>();
                    userRoles.Add(r.GetString(0), memberships);
                    users.Add(new(r.GetString(0), r.GetString(1), sid, memberships, r.GetInt32(3) <= 4 || r.GetString(1) is "CERTIFICATE_MAPPED_USER" or "ASYMMETRIC_KEY_MAPPED_USER", mapped));
                }
            cmd.CommandText = """
                SELECT name
                FROM sys.database_principals
                WHERE type='R'
                ORDER BY name
                """;
            await using (var r = await cmd.ExecuteReaderAsync(token))
                while (await r.ReadAsync(token)) roles.Add(r.GetString(0));
            cmd.CommandText = """
                SELECT member.name, role.name
                FROM sys.database_role_members m
                JOIN sys.database_principals member ON member.principal_id=m.member_principal_id
                JOIN sys.database_principals role ON role.principal_id=m.role_principal_id
                ORDER BY role.name
                """;
            await using (var r = await cmd.ExecuteReaderAsync(token))
                while (await r.ReadAsync(token)) if (userRoles.TryGetValue(r.GetString(0), out var memberships)) memberships.Add(r.GetString(1));
            return new(db.Name, db.State, true, users, roles, null);
        }
        catch (DbException)
        {
            return new(db.Name, db.State, false, users, roles, "Database could not be loaded.");
        }
    }

    private static bool ProtectedLogin(string name, string type, int id) => id == 1 || name.StartsWith("##", StringComparison.OrdinalIgnoreCase) || name.StartsWith("NT AUTHORITY\\", StringComparison.OrdinalIgnoreCase) || name.StartsWith("NT SERVICE\\", StringComparison.OrdinalIgnoreCase) || type is "CERTIFICATE_MAPPED_LOGIN" or "ASYMMETRIC_KEY_MAPPED_LOGIN";

    private static string? Sid(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : Convert.ToHexString((byte[])reader.GetValue(ordinal));
}
