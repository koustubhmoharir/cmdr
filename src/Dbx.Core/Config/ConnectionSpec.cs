using System.Collections.ObjectModel;
using Dbx.Core.Providers;

namespace Dbx.Core.Config;

/// <summary>
/// A named connection of the configuration file. The connection string keeps its secret placeholders; they are expanded only when the
/// connection is opened.
/// </summary>
/// <param name="Name">The connection's name, unique in the file.</param>
/// <param name="Provider">The provider name as the file writes it, which may differ in case from the invariant name.</param>
/// <param name="ProviderInfo">The known provider that <paramref name="Provider"/> names.</param>
/// <param name="ConnectionString">The ADO.NET connection string, with any secret placeholders as written.</param>
/// <param name="Variables">The connection's variables in file order. The values of the template's <c>{{.key}}</c> forms.</param>
/// <param name="Queries">The saved queries in file order.</param>
public sealed record ConnectionSpec(
    string Name,
    string Provider,
    ProviderInfo ProviderInfo,
    string ConnectionString,
    IReadOnlyList<KeyValuePair<string, string>> Variables,
    IReadOnlyList<QuerySpec> Queries)
{
    /// <summary>
    /// The variables as a dictionary, looked up ordinally by name. The template renderer takes this form. The file has no duplicate
    /// variable names, so every name is present once.
    /// </summary>
    public IReadOnlyDictionary<string, string> VariableMap { get; } = new ReadOnlyDictionary<string, string>(
        Variables.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));

    /// <summary>
    /// A password typed by the user for this session, used in place of the password the connection string gives when the connection is
    /// opened. It is never written to the file. Null when the connection uses the password its string gives, which is the usual case.
    /// </summary>
    public SessionPassword? Password { get; init; }
}
