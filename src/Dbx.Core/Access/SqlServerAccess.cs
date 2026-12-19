using System.Data.Common;

namespace Dbx.Core.Access;

public static class SqlServerAccess
{
    private static string Identifier(string value, string name)
    {
        Validate(value, name);
        return "[" + value.Replace("]", "]]") + "]";
    }

    private static string PasswordLiteral(string value)
    {
        Validate(value, "password");
        return "N'" + value.Replace("'", "''") + "'";
    }

    private static void Validate(string value, string name)
    {
        ArgumentNullException.ThrowIfNull(value, name);
        if (value.Length is 0 or > 128 || value.Any(char.IsControl))
            throw new ArgumentException("Value must contain 1 to 128 characters and no control characters.", name);
    }

    public static string CreateLogin(string login, string password) =>
        $"CREATE LOGIN {Identifier(login, nameof(login))} WITH PASSWORD = {PasswordLiteral(password)}";

    public static string Password(string login, string password) =>
        $"ALTER LOGIN {Identifier(login, nameof(login))} WITH PASSWORD = {PasswordLiteral(password)}";

    public static string Enable(string login, bool enabled) =>
        $"ALTER LOGIN {Identifier(login, nameof(login))} {(enabled ? "ENABLE" : "DISABLE")}";

    public static string DefaultDatabase(string login, string database) =>
        $"ALTER LOGIN {Identifier(login, nameof(login))} WITH DEFAULT_DATABASE = {Identifier(database, nameof(database))}";

    public static string ServerRole(string login, string role, bool grant) =>
        $"ALTER SERVER ROLE {Identifier(role, nameof(role))} {(grant ? "ADD" : "DROP")} MEMBER {Identifier(login, nameof(login))}";

    public static string CreateUser(string database, string user, string login) =>
        $"USE {Identifier(database, nameof(database))}; CREATE USER {Identifier(user, nameof(user))} FOR LOGIN {Identifier(login, nameof(login))}";

    public static string Remap(string database, string user, string login) =>
        $"USE {Identifier(database, nameof(database))}; ALTER USER {Identifier(user, nameof(user))} WITH LOGIN = {Identifier(login, nameof(login))}";

    public static string DatabaseRole(string database, string user, string role, bool grant) =>
        $"USE {Identifier(database, nameof(database))}; ALTER ROLE {Identifier(role, nameof(role))} {(grant ? "ADD" : "DROP")} MEMBER {Identifier(user, nameof(user))}";

    public static async Task ExecuteAsync(DbConnection connection, string sql, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(token);
    }
}
