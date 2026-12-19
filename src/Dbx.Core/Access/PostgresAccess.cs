using System.Data.Common;
using System.Text;

namespace Dbx.Core.Access;

public sealed record PostgresDatabaseAccess(string Database, bool Effective, bool Direct, bool Public);
public sealed record PostgresRole(string Name, bool Login, bool Superuser, bool CreateRole, bool CreateDatabase, bool Replication, bool BypassRls, IReadOnlyList<string> Memberships, IReadOnlyList<PostgresDatabaseAccess> Databases);

public static class PostgresAccess
{
    public static string Identifier(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        if (value.Contains('\0')) throw new ArgumentException("Identifiers cannot contain NUL.", nameof(value));
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
    public static string Literal(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0')) throw new ArgumentException("Values cannot contain NUL.", nameof(value));
        return "E'" + value.Replace("\\", "\\\\").Replace("'", "''") + "'";
    }
    private static string Role(string value)
    {
        if (value.StartsWith("pg_", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Built-in PostgreSQL roles cannot be changed.");
        return Identifier(value);
    }
    private static string PasswordLiteral(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Any(char.IsControl))
            throw new ArgumentException("Password must not be empty or contain control characters.", nameof(password));
        return Literal(password);
    }

    public static string Create(string role, string? password)
    {
        if (Encoding.UTF8.GetByteCount(role) > 63)
            throw new ArgumentException("Role names cannot exceed 63 UTF-8 bytes.", nameof(role));
        return password is null
            ? $"CREATE ROLE {Role(role)} NOLOGIN"
            : $"CREATE ROLE {Role(role)} LOGIN PASSWORD {PasswordLiteral(password)}";
    }
    public static string SetPassword(string role, string password) => $"ALTER ROLE {Role(role)} PASSWORD {PasswordLiteral(password)}";
    public static string SetLogin(string role, bool enabled) => $"ALTER ROLE {Role(role)} {(enabled ? "LOGIN" : "NOLOGIN")}";
    public static string Membership(string role, string member, bool grant) => $"{(grant ? "GRANT" : "REVOKE")} {Identifier(role)} {(grant ? "TO" : "FROM")} {Role(member)}";
    public static string Connect(string role, string database, bool grant) => $"{(grant ? "GRANT" : "REVOKE")} CONNECT ON DATABASE {Identifier(database)} {(grant ? "TO" : "FROM")} {Role(role)}";
    public static async Task ExecuteAsync(DbConnection connection, string sql, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(token);
    }
    public static async Task<IReadOnlyList<PostgresRole>> LoadAsync(DbConnection connection, CancellationToken token)
    {
        var roles = new List<PostgresRole>();
        var grants = new Dictionary<string, List<PostgresDatabaseAccess>>();
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT r.rolname, r.rolcanlogin, r.rolsuper, r.rolcreaterole, r.rolcreatedb, r.rolreplication, r.rolbypassrls,
              ARRAY(SELECT p.rolname FROM pg_auth_members m JOIN pg_roles p ON p.oid=m.roleid WHERE m.member=r.oid ORDER BY p.rolname)
            FROM pg_roles r ORDER BY r.rolname
            """;
        await using (var reader = await cmd.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token))
            {
                var name = reader.GetString(0);
                var databases = new List<PostgresDatabaseAccess>();
                grants.Add(name, databases);
                roles.Add(new(name, reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3),
                    reader.GetBoolean(4), reader.GetBoolean(5), reader.GetBoolean(6),
                    (string[])reader.GetValue(7), databases));
            }
        cmd.CommandText = """
            SELECT r.rolname, d.datname, has_database_privilege(r.oid,d.oid,'CONNECT'),
              EXISTS (SELECT 1 FROM aclexplode(coalesce(d.datacl,acldefault('d',d.datdba))) a WHERE a.grantee=r.oid AND a.privilege_type='CONNECT'),
              EXISTS (SELECT 1 FROM aclexplode(coalesce(d.datacl,acldefault('d',d.datdba))) a WHERE a.grantee=0 AND a.privilege_type='CONNECT')
            FROM pg_roles r CROSS JOIN pg_database d WHERE d.datallowconn ORDER BY r.rolname,d.datname
            """;
        await using (var reader = await cmd.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token))
                if (grants.TryGetValue(reader.GetString(0), out var databases))
                    databases.Add(new(reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3), reader.GetBoolean(4)));
        return roles;
    }
}
