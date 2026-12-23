using System.Data.Common;
using Dbx.Core.Access;

namespace Dbx.Tui;

internal sealed class SqlServerAccessView : ManagementList
{
    private SqlServerInventory inventory = new([], [], [], []);
    private List<(SqlServerLogin? Login, SqlServerDatabase? Database, SqlServerUser? User)> rows = [];

    public SqlServerAccessView(BuiltInTabContext context) : base(context, "SQL Server access", "Create login") => RefreshData();

    protected override async Task<Action> LoadAsync(DbConnection connection, CancellationToken token)
    {
        var loaded = await SqlServerInventory.LoadAsync(connection, token);
        return () =>
        {
            inventory = loaded;
            rows = loaded.Logins.Select(l => (Login: (SqlServerLogin?)l, Database: (SqlServerDatabase?)null, User: (SqlServerUser?)null))
                .Concat(loaded.Databases.SelectMany(d => d.Users.Select(u => (Login: (SqlServerLogin?)null, Database: (SqlServerDatabase?)d, User: (SqlServerUser?)u))))
                .Concat(loaded.Databases.Where(d => !d.IsAccessible || d.Warning != null).Select(d => (Login: (SqlServerLogin?)null, Database: (SqlServerDatabase?)d, User: (SqlServerUser?)null))).ToList();
            ShowRows(rows.Select(r => r.Login is { } l ? $"Login: {l.Name} ({(l.IsDisabled ? "disabled" : "enabled")})" : r.User is { } u ? $"User: {r.Database!.Name} / {u.Name}" : $"Database: {r.Database!.Name} (inaccessible)").ToArray(), Details);
        };
    }

    private string Details(int index)
    {
        var (login, db, user) = rows[index];
        var warnings = string.Join("\n", inventory.Warnings.Concat(inventory.Databases.Where(d => d.Warning != null).Select(d => $"{d.Name}: {d.Warning}")));
        if (login != null)
        {
            var mappings = inventory.Databases.SelectMany(d => d.Users.Where(u => u.LoginName == login.Name).Select(u => $"  {d.Name}: {u.Name} (roles: {string.Join(", ", u.Roles)})"));
            return $"Login: {login.Name}\nType: {login.Type}\nDisabled: {login.IsDisabled}\nDefault database: {login.DefaultDatabase}\nServer roles: {string.Join(", ", login.Roles)}\nMappings:\n{string.Join("\n", mappings)}\nWarnings:\n{warnings}";
        }
        if (user != null)
            return $"Database: {db!.Name}\nUser: {user.Name}\nType: {user.Type}\nLogin: {user.LoginName ?? "(unmapped or not visible)"}\nRoles: {string.Join(", ", user.Roles)}\nWarnings:\n{warnings}";
        return $"Database: {db!.Name}\nState: {db.State}\nAccessible: {db.IsAccessible}\nWarning: {db.Warning}\n{warnings}";
    }

    protected override void CreateNew()
    {
        var name = Prompt("Create login", "Login name");
        if (name is null)
            return;
        var password = Password("Password");
        if (password is null)
            return;
        Change($"Create login {name}?", (c, t) => SqlServerAccess.ExecuteAsync(c, SqlServerAccess.CreateLogin(name, password), t), sensitive: true);
    }

    protected override void OpenRow(int index)
    {
        var (login, db, user) = rows[index];
        if (login != null)
            OpenLogin(login);
        else if (user != null)
            OpenUser(db!, user);
        else
            Notice("Database is inaccessible.");
    }

    private void OpenLogin(SqlServerLogin login)
    {
        if (login.IsProtected)
        {
            Notice("Protected login cannot be changed.");
            return;
        }
        var actions = new List<string> { "Create database user", login.IsDisabled ? "Enable login" : "Disable login", "Set default database", "Grant server role", "Revoke server role" };
        if (login.Type == "SQL_LOGIN")
            actions.Add("Change password");
        var choice = Pick(login.Name, actions);
        if (choice is null)
            return;
        switch (choice.Value)
        {
            case 0:
                CreateUser(login);
                break;
            case 1:
                Change($"{(login.IsDisabled ? "Enable" : "Disable")} login {login.Name}?", (c, t) => SqlServerAccess.ExecuteAsync(c, SqlServerAccess.Enable(login.Name, login.IsDisabled), t));
                break;
            case 2:
                var databases = inventory.Databases.Where(d => d.IsAccessible).Select(d => d.Name).ToArray();
                var db = Pick("Default database", databases);
                if (db is not null)
                    Change($"Set default database for {login.Name} to {databases[db.Value]}?", (c, t) => SqlServerAccess.ExecuteAsync(c, SqlServerAccess.DefaultDatabase(login.Name, databases[db.Value]), t));
                break;
            case 3:
            case 4:
                ServerRole(login, choice == 3);
                break;
            case 5:
                var password = Password("New password");
                if (password is not null)
                    Change($"Change password for {login.Name}?", (c, t) => SqlServerAccess.ExecuteAsync(c, SqlServerAccess.Password(login.Name, password), t), sensitive: true);
                break;
        }
    }

    private void CreateUser(SqlServerLogin login)
    {
        var databases = inventory.Databases.Where(d => d.IsAccessible).Select(d => d.Name).ToArray();
        var selected = Pick("Database", databases);
        if (selected is null)
            return;
        var name = Prompt("Create database user", "User name", login.Name);
        if (name is null)
            return;
        var db = databases[selected.Value];
        Change($"Create user {name} in {db} mapped to {login.Name}?", (c, t) => SqlServerAccess.ExecuteAsync(c, SqlServerAccess.CreateUser(db, name, login.Name), t));
    }

    private void ServerRole(SqlServerLogin login, bool grant)
    {
        var roles = inventory.ServerRoles.Where(r => grant ? !login.Roles.Contains(r) : login.Roles.Contains(r)).ToArray();
        var selected = Pick("Server role", roles);
        if (selected is null)
            return;
        var role = roles[selected.Value];
        Change($"{(grant ? "Grant" : "Revoke")} server role {role} {(grant ? "to" : "from")} {login.Name}?", (c, t) => SqlServerAccess.ExecuteAsync(c, SqlServerAccess.ServerRole(login.Name, role, grant), t));
    }

    private void OpenUser(SqlServerDatabase database, SqlServerUser user)
    {
        if (user.IsProtected)
        {
            Notice("Protected user cannot be changed.");
            return;
        }
        if (!database.IsAccessible)
        {
            Notice("Database is inaccessible.");
            return;
        }
        var choice = Pick($"{database.Name} / {user.Name}", new[] { "Remap login", "Grant database role", "Revoke database role" });
        if (choice is null)
            return;
        if (choice == 0)
        {
            var logins = inventory.Logins.Where(l => !l.IsProtected).Select(l => l.Name).ToArray();
            var selected = Pick("Login", logins);
            if (selected is null)
                return;
            var login = logins[selected.Value];
            Change($"Remap {database.Name} / {user.Name} to {login}?", (c, t) => SqlServerAccess.ExecuteAsync(c, SqlServerAccess.Remap(database.Name, user.Name, login), t));
            return;
        }
        bool grant = choice == 1;
        var roles = database.Roles.Where(r => grant ? !user.Roles.Contains(r) : user.Roles.Contains(r)).ToArray();
        var roleIndex = Pick("Database role", roles);
        if (roleIndex is null)
            return;
        var role = roles[roleIndex.Value];
        Change($"{(grant ? "Grant" : "Revoke")} database role {role} {(grant ? "to" : "from")} {database.Name} / {user.Name}?", (c, t) => SqlServerAccess.ExecuteAsync(c, SqlServerAccess.DatabaseRole(database.Name, user.Name, role, grant), t));
    }
}
