using System.Data.Common;

namespace Dbx.Core.Activity;

/// <summary>Creates the commands of the activity monitors: each with the activity timeout and its parameters of the provider's own type.</summary>
internal static class ActivityCommands
{
    /// <summary>The timeout of each activity command, in seconds. A load of the sessions does not wait longer than this.</summary>
    public const int TimeoutSeconds = 15;

    /// <summary>
    /// A command with the given text and parameters. Parameter names are given without the marker (<c>pid</c> for <c>@pid</c>).
    /// </summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="sql">The command text.</param>
    /// <param name="parameters">The parameters, by name, with a null value sent as NULL.</param>
    public static DbCommand Create(DbConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = TimeoutSeconds;
        foreach ((string name, object? value) in parameters)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }

        return command;
    }
}
