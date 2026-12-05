using Dbx.Core.Config;
using Dbx.Core.Providers;
using Dbx.Core.Secrets;
using Dbx.Core.Tests.Secrets;

namespace Dbx.Core.Tests.Connections;

/// <summary>Builders for connection specs and configurations used by the connection tests.</summary>
internal static class ConnectionFixtures
{
    /// <summary>The ARN of the test secret that holds the login's username and password as JSON keys.</summary>
    public const string SecretArn = "arn:aws:secretsmanager:us-east-1:123456789012:secret:dbx-test-AbCdEf";

    /// <summary>A connection of the given provider with the given connection string and no variables or queries.</summary>
    public static ConnectionSpec Spec(string name, ProviderInfo provider, string connectionString) =>
        new ConnectionSpec(name, provider.InvariantName, provider, connectionString, [], []);

    /// <summary>A configuration with the given region, holding the given connections, at a path that exists nowhere.</summary>
    public static DbxConfig Config(string? awsRegion, params ConnectionSpec[] connections) =>
        new DbxConfig(Path.Combine(Path.GetTempPath(), "dbx-tests.json"), awsRegion, connections, []);

    /// <summary>The password placeholder for the test secret's password key.</summary>
    public static string PasswordPlaceholder => "${aws-secret:" + SecretArn + "#password}";

    /// <summary>The username placeholder for the test secret's username key.</summary>
    public static string UsernamePlaceholder => "${aws-secret:" + SecretArn + "#username}";

    /// <summary>A secret version holding the test login's username and the given password, as JSON keys.</summary>
    public static AwsSecretVersion LoginVersion(string versionId, string password) =>
        AwsSecretsTestBase.JsonVersion(versionId, ("username", TestDatabases.Login), ("password", password));
}
