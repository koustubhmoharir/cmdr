using System.Data.Common;
using Dbx.Core.Access;

namespace Dbx.Tui;

internal sealed class OracleAccessView : ManagementList
{
    private OracleAccessInventory inventory = new("", false, Array.Empty<OracleUser>(), Array.Empty<OracleRole>());

    public OracleAccessView(BuiltInTabContext context) : base(context, "Oracle access", "Create user or role") => RefreshData();

    protected override async Task<Action> LoadAsync(DbConnection connection, CancellationToken token)
    {
        var loaded = await OracleAccess.LoadAsync(connection, token);
        return () =>
        {
            inventory = loaded;
            ShowRows(inventory.Users.Select(u => u.Name).ToArray(), Details);
        };
    }

    private string Details(int index)
    {
        var user = inventory.Users[index];
        return $"Container: {inventory.Container}\nVisibility: {(inventory.LimitedVisibility ? "Limited (current user only)" : "Full")}\nUser: {user.Name}\nAccount status: {user.AccountStatus}\nProtected: {user.IsProtected}\nDirect roles: {string.Join(", ", user.Roles)}\nDirect system privileges: {string.Join(", ", user.SystemPrivileges)}";
    }

    protected override void CreateNew()
    {
        if (inventory.LimitedVisibility)
        {
            Notice("Creation is unavailable with limited visibility.");
            return;
        }
        var choice = Pick("Create", new[] { "Create user", "Create role" });
        if (choice is null)
            return;
        var name = Prompt(choice == 0 ? "Create user" : "Create role", "Name");
        if (name is null)
            return;
        if (choice == 1)
        {
            Change($"Create role {name} in {inventory.Container}?", (c, t) => OracleAccess.ExecuteAsync(c, OracleAccess.CreateRole(name), t));
            return;
        }
        var password = Password("Password");
        if (password is null)
            return;
        Change($"Create user {name} in {inventory.Container}? The user needs CREATE SESSION to log in.",
            (c, t) => OracleAccess.ExecuteAsync(c, OracleAccess.CreateUser(name, password), t), sensitive: true);
    }

    protected override void OpenRow(int index)
    {
        var user = inventory.Users[index];
        if (user.IsProtected)
        {
            Notice("Protected Oracle accounts cannot be changed.");
            return;
        }
        var choices = inventory.LimitedVisibility
            ? new[] { "Change password" }
            : new[] { "Change password", "Lock account", "Unlock account", "Grant CREATE SESSION", "Revoke CREATE SESSION", "Grant role", "Revoke role" };
        var choice = Pick(user.Name, choices);
        if (choice is null)
            return;
        if (choice == 0)
        {
            var password = Password("New password");
            if (password is not null)
                Change($"Change password for {user.Name} in {inventory.Container}?", (c, t) => OracleAccess.ExecuteAsync(c, OracleAccess.Password(user.Name, password), t), sensitive: true);
            return;
        }
        if (choice is 1 or 2)
        {
            bool locked = choice == 1;
            Change($"{(locked ? "Lock" : "Unlock")} account {user.Name} in {inventory.Container}?", (c, t) => OracleAccess.ExecuteAsync(c, OracleAccess.Lock(user.Name, locked), t));
            return;
        }
        if (choice is 3 or 4)
        {
            bool grant = choice == 3;
            Change($"{(grant ? "Grant CREATE SESSION to" : "Revoke CREATE SESSION from")} {user.Name} in {inventory.Container}?", (c, t) => OracleAccess.ExecuteAsync(c, OracleAccess.Session(user.Name, grant), t));
            return;
        }
        bool grantRole = choice == 5;
        var roles = grantRole ? inventory.Roles.Select(r => r.Name).ToArray() : user.Roles.ToArray();
        var selected = Pick("Role", roles);
        if (selected is null)
            return;
        var role = roles[selected.Value];
        Change($"{(grantRole ? "Grant" : "Revoke")} role {role} {(grantRole ? "to" : "from")} {user.Name} in {inventory.Container}?", (c, t) => OracleAccess.ExecuteAsync(c, OracleAccess.Role(user.Name, role, grantRole), t));
    }
}
