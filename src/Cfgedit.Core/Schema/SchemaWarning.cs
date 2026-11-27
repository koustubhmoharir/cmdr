namespace Cfgedit.Core.Schema;

/// <summary>
/// A problem in a schema that does not stop it from being used: a keyword that is skipped, or a <c>$schema</c> that no source has. It is
/// collected in <see cref="JsonSchemaSet.Warnings"/>.
/// </summary>
/// <param name="Location">The URI of the keyword in its document: the document's URI with the keyword's JSON pointer as the fragment.</param>
/// <param name="Line">The 1-based line of the keyword in its document, or null when it is not known.</param>
/// <param name="Column">The 1-based column of the keyword in its document, or null when it is not known.</param>
/// <param name="Message">The message for the user.</param>
public sealed record SchemaWarning(Uri Location, int? Line, int? Column, string Message);
