namespace Dbx.Core.Connections;

/// <summary>
/// What a successful connection test reports: the server's version, the data source and the database the connection reached, and
/// how long the test took from the start of the open to the close.
/// </summary>
/// <param name="ServerVersion">The version the server reports, as the provider gives it.</param>
/// <param name="DataSource">The data source the connection reports (the server or host).</param>
/// <param name="Database">The database the connection is in.</param>
/// <param name="Elapsed">The time from the start of the open to the close.</param>
public sealed record ConnectionTestResult(string ServerVersion, string DataSource, string Database, TimeSpan Elapsed);
