using System.Data.Common;
using Dbx.Core.Access;

namespace Dbx.Tui;

internal sealed class PostgresAccessView : ManagementList
{
    private IReadOnlyList<PostgresRole> roles = Array.Empty<PostgresRole>();

    public PostgresAccessView(BuiltInTabContext context) : base(context, "PostgreSQL roles", "Create role")
        => RefreshData();

    protected override async Task<Action> LoadAsync(DbConnection connection, CancellationToken token)
    {
        var loaded = await PostgresAccess.LoadAsync(connection, token);
        return () =>
        {
            roles = loaded;
            ShowRows(roles.Select(r => $"{r.Name} ({(r.Login ? "LOGIN" : "NOLOGIN")})").ToArray(), Details);
        };
    }

    private string Details(int index)
    {
        var role = roles[index];
        var members = roles.Where(r => r.Memberships.Contains(role.Name)).Select(r => r.Name);
        var databases = role.Databases.Select(d =>
            $"  {d.Database}:\n" +
            $"    Effective CONNECT: {d.Effective}\n" +
            $"    Direct CONNECT: {d.Direct}\n" +
            $"    PUBLIC CONNECT: {d.Public}\n" +
            $"    Inherited or other access possible: {d.Effective && !d.Direct}");

        return $"Role: {role.Name}\n" +
            $"LOGIN: {role.Login}\n" +
            $"Superuser: {role.Superuser}\n" +
            $"Create role: {role.CreateRole}\n" +
            $"Create database: {role.CreateDatabase}\n" +
            $"Replication: {role.Replication}\n" +
            $"Bypass RLS: {role.BypassRls}\n" +
            $"Memberships: {string.Join(", ", role.Memberships)}\n" +
            $"Direct members: {string.Join(", ", members)}\n" +
            "Databases:\n" + string.Join("\n", databases);
    }

    protected override void CreateNew()
    {
        var name = Prompt("Create role", "Role name");
        if (name is null)
            return;

        var kind = Pick("Role type", new[] { "Login with password", "Group role" });
        if (kind is null)
            return;

        var password = kind == 0 ? Password("Password") : null;
        if (kind == 0 && password is null)
            return;

        Change($"Create role {name}?",
            (c, t) => PostgresAccess.ExecuteAsync(c, PostgresAccess.Create(name, password), t),
            sensitive: password is not null);
    }

    protected override void OpenRow(int index)
    {
        var role = roles[index];
        if (role.Name.StartsWith("pg_", StringComparison.OrdinalIgnoreCase))
        {
            Notice("Built-in PostgreSQL roles cannot be changed.");
            return;
        }

        var choice = Pick(role.Name, new[]
        {
            "Change password", role.Login ? "Disable LOGIN" : "Enable LOGIN",
            "Grant membership", "Revoke membership", "Grant CONNECT", "Revoke CONNECT"
        });

        switch (choice)
        {
            case 0:
                ChangePassword(role);
                break;
            case 1:
                ChangeLogin(role);
                break;
            case 2:
                ChangeMembership(role, true);
                break;
            case 3:
                ChangeMembership(role, false);
                break;
            case 4:
                ChangeConnect(role, true);
                break;
            case 5:
                ChangeConnect(role, false);
                break;
        }
    }

    private void ChangePassword(PostgresRole role)
    {
        var password = Password("New password");
        if (password is null)
            return;

        Change($"Change password for {role.Name}?",
            (c, t) => PostgresAccess.ExecuteAsync(c, PostgresAccess.SetPassword(role.Name, password), t),
            sensitive: true);
    }

    private void ChangeLogin(PostgresRole role)
    {
        Change($"{(role.Login ? "Disable" : "Enable")} LOGIN for {role.Name}?",
            (c, t) => PostgresAccess.ExecuteAsync(c, PostgresAccess.SetLogin(role.Name, !role.Login), t));
    }

    private void ChangeMembership(PostgresRole role, bool grant)
    {
        var options = roles.Where(r => r.Name != role.Name && (grant || role.Memberships.Contains(r.Name)))
            .Select(r => r.Name).ToArray();
        var selected = Pick("Membership role", options);
        if (selected is null)
            return;

        var target = options[selected.Value];
        Change($"{(grant ? "Grant" : "Revoke")} membership of {role.Name} in {target}?",
            (c, t) => PostgresAccess.ExecuteAsync(c, PostgresAccess.Membership(target, role.Name, grant), t));
    }

    private void ChangeConnect(PostgresRole role, bool grant)
    {
        var databases = role.Databases.Where(d => grant || d.Direct).Select(d => d.Database).ToArray();
        var selected = Pick("Database", databases);
        if (selected is null)
            return;

        var database = databases[selected.Value];
        Change($"{(grant ? "Grant" : "Revoke")} CONNECT for {role.Name} on {database}?",
            (c, t) => PostgresAccess.ExecuteAsync(c, PostgresAccess.Connect(role.Name, database, grant), t));
    }
}
