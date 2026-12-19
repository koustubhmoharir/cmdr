using System.Data.Common;
using Oracle.ManagedDataAccess.Client;

namespace Dbx.Core.Access;

public sealed record OracleUser(string Name, string AccountStatus, bool IsProtected, IReadOnlyList<string> Roles, IReadOnlyList<string> SystemPrivileges);
public sealed record OracleRole(string Name);
public sealed record OracleAccessInventory(string Container, bool LimitedVisibility, IReadOnlyList<OracleUser> Users, IReadOnlyList<OracleRole> Roles);

public static class OracleAccess
{
    private static string Identifier(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        if (value.Any(char.IsControl)) throw new ArgumentException("Identifiers cannot contain control characters.", nameof(value));
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
    private static bool IsProtected(string user) =>
        new[] { "SYS", "SYSTEM", "PDBADMIN" }.Contains(user, StringComparer.OrdinalIgnoreCase);

    private static string MutableUser(string user)
    {
        if (IsProtected(user))
            throw new ArgumentException("This account is protected.", nameof(user));
        return Identifier(user);
    }
    private static string Secret(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Any(char.IsControl) || password.Contains('"'))
            throw new ArgumentException("Invalid password.", nameof(password));
        return "\"" + password + "\"";
    }
    public static string CreateUser(string user, string password) => $"CREATE USER {MutableUser(user)} IDENTIFIED BY {Secret(password)}";
    public static string CreateRole(string role) => $"CREATE ROLE {Identifier(role)}";
    public static string Password(string user, string password) => $"ALTER USER {MutableUser(user)} IDENTIFIED BY {Secret(password)}";
    public static string Lock(string user, bool locked) => $"ALTER USER {MutableUser(user)} ACCOUNT {(locked ? "LOCK" : "UNLOCK")}";
    public static string Session(string user, bool grant) => $"{(grant ? "GRANT" : "REVOKE")} CREATE SESSION {(grant ? "TO" : "FROM")} {MutableUser(user)}";
    public static string Role(string user, string role, bool grant) => $"{(grant ? "GRANT" : "REVOKE")} {Identifier(role)} {(grant ? "TO" : "FROM")} {MutableUser(user)}";
    public static async Task ExecuteAsync(DbConnection connection, string sql, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(token);
    }
    private static async Task<List<string[]>> Query(DbConnection connection, string sql, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(token);
        var rows = new List<string[]>();
        while (await reader.ReadAsync(token))
        {
            var row = new string[reader.FieldCount];
            for (var i = 0; i < row.Length; i++) row[i] = reader.IsDBNull(i) ? "" : reader.GetString(i);
            rows.Add(row);
        }
        return rows;
    }
    public static async Task<OracleAccessInventory> LoadAsync(DbConnection connection, CancellationToken token)
    {
        var container = (await Query(connection, "SELECT SYS_CONTEXT('USERENV', 'CON_NAME') FROM DUAL", token))[0][0];
        List<string[]> users, memberships, privileges, roles;
        var limited = false;
        try
        {
            users = await Query(connection, "SELECT USERNAME, ACCOUNT_STATUS FROM DBA_USERS WHERE ORACLE_MAINTAINED = 'N' ORDER BY USERNAME", token);
            memberships = await Query(connection, "SELECT GRANTEE, GRANTED_ROLE FROM DBA_ROLE_PRIVS ORDER BY GRANTEE, GRANTED_ROLE", token);
            roles = await Query(connection, "SELECT ROLE FROM DBA_ROLES ORDER BY ROLE", token);
            privileges = await Query(connection, "SELECT GRANTEE, PRIVILEGE FROM DBA_SYS_PRIVS ORDER BY GRANTEE, PRIVILEGE", token);
        }
        catch (OracleException ex) when (ex.Number is 942 or 1031)
        {
            limited = true;
            users = await Query(connection, "SELECT USERNAME, ACCOUNT_STATUS FROM USER_USERS", token);
            memberships = await Query(connection, "SELECT USER, GRANTED_ROLE FROM USER_ROLE_PRIVS ORDER BY GRANTED_ROLE", token);
            privileges = await Query(connection, "SELECT USER, PRIVILEGE FROM USER_SYS_PRIVS ORDER BY PRIVILEGE", token);
            roles = new List<string[]>();
        }
        var rolesByUser = memberships.ToLookup(x => x[0], x => x[1]);
        var privilegesByUser = privileges.ToLookup(x => x[0], x => x[1]);
        var result = users.Select(row => new OracleUser(row[0], row[1], IsProtected(row[0]),
            rolesByUser[row[0]].ToArray(), privilegesByUser[row[0]].ToArray())).ToArray();
        return new(container, limited, result, roles.Select(x => new OracleRole(x[0])).ToArray());
    }
}
