using Shared.Core;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// A configurable check: its problems, an exception it throws, and the calls it received (the count, and the path and text of the last call).
/// </summary>
internal sealed class FakeConfigCheck(string schemaId, string name = "fake") : IConfigCheck
{
    /// <inheritdoc/>
    public string SchemaId { get; } = schemaId;

    /// <inheritdoc/>
    public string Name { get; } = name;

    /// <summary>The problems every call returns.</summary>
    public IReadOnlyList<ConfigCheckProblem> Problems { get; set; } = [];

    /// <summary>When set, every call throws it.</summary>
    public Exception? Throw { get; set; }

    /// <summary>The number of calls.</summary>
    public int Calls { get; private set; }

    /// <summary>The path of the last call.</summary>
    public string? LastPath { get; private set; }

    /// <summary>The text of the last call.</summary>
    public string? LastText { get; private set; }

    /// <inheritdoc/>
    public IReadOnlyList<ConfigCheckProblem> Check(string path, string text, CancellationToken cancellationToken)
    {
        Calls++;
        LastPath = path;
        LastText = text;
        if (Throw is not null)
        {
            throw Throw;
        }

        return Problems;
    }
}
