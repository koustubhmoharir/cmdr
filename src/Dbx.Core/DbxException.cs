namespace Dbx.Core;

/// <summary>An expected failure of dbx, with a message for the user.</summary>
public class DbxException : Exception
{
    public DbxException(string message)
        : base(message)
    {
    }

    public DbxException(string message, Exception? inner)
        : base(message, inner)
    {
    }
}
