using System.Data.Common;
using Dbx.Core.Templates;

namespace Dbx.Core.Providers;

/// <summary>
/// What dbx knows about an ADO.NET provider: its invariant name (the name a connection's <c>provider</c> member gives), a display
/// name for messages, the keywords of its connection string that hold a password, the SQL dialect its templates are rendered
/// for and the factory that creates its connections. The dialect is null for a provider that runs plain SQL only.
/// </summary>
/// <param name="InvariantName">The ADO.NET provider invariant name, such as <c>Npgsql</c>.</param>
/// <param name="DisplayName">The name shown to the user, such as <c>PostgreSQL</c>.</param>
/// <param name="PasswordKeywords">The connection string keywords that set the password, as the provider's builder names them.</param>
/// <param name="Dialect">The SQL dialect of the provider, or null when templates are not supported for it.</param>
/// <param name="Factory">The provider's factory, which creates its connections.</param>
public sealed record ProviderInfo(string InvariantName, string DisplayName, IReadOnlyList<string> PasswordKeywords, ISqlDialect? Dialect, DbProviderFactory Factory);
