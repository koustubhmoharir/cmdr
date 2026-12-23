using Dbx.Core.Catalog;
using Dbx.Core.Execution;
using Dbx.Core.Providers;
using Dbx.Core.Templates;

namespace Dbx.Tui;

internal sealed partial class MainWindow
{
    private void OpenResultDraft()
    {
        if (Workspace.SelectedQueryTab is null || _results.ShownSet is not { } set || Workspace.SelectedConnectionTab is not { } connection)
            return;
        if (Workspace.OpenDraft(ResultDraft(set.Columns, connection.Spec.ProviderInfo)) is not null)
            Refresh();
    }

    internal static TableDraft ResultDraft(IReadOnlyList<ResultColumn> columns, ProviderInfo provider) =>
        new("", "", columns.Select(column => new DraftColumn(column.Name, ResultDraftType(column, provider))).ToArray());

    private static string ResultDraftType(ResultColumn column, ProviderInfo provider)
    {
        string type = column.DataTypeName;
        if (type.Equals("varchar", StringComparison.OrdinalIgnoreCase) || type.Equals("nvarchar", StringComparison.OrdinalIgnoreCase))
            return provider.Dialect switch
            {
                SqlServerDialect => type + "(max)",
                PostgresDialect => "text",
                _ => type
            };
        return type;
    }
}
