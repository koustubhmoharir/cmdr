using System.Data.Common;
using Dbx.Core.Templates;
using Oracle.ManagedDataAccess.Client;

namespace Dbx.Core.Execution;

/// <summary>Adds the bound values of a query to a command as parameters.</summary>
internal static class ParameterBinder
{
    /// <summary>
    /// Adds one parameter per value, in the order given. A dialect with named parameters (SQL Server <c>@name</c>, Oracle
    /// <c>:name</c>) names each parameter as its SQL text does; a positional dialect (PostgreSQL <c>$n</c>) adds unnamed
    /// parameters, which the provider matches by position. A null value is sent as NULL.
    /// </summary>
    /// <param name="command">The command to add the parameters to.</param>
    /// <param name="dialect">The dialect the query was rendered for.</param>
    /// <param name="values">The bound values, one per SQL parameter, in index order.</param>
    public static void Add(DbCommand command, ISqlDialect dialect, IReadOnlyList<BoundParameter> values)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(values);

        // ODP.NET defaults to positional binding, but a template can reuse a named bind.
        if (command is OracleCommand oracle)
        {
            oracle.BindByName = true;
        }

        foreach (BoundParameter value in values.OrderBy(parameter => parameter.Index))
        {
            DbParameter parameter = command.CreateParameter();
            if (dialect.ParameterStyle == ParameterStyle.Named)
            {
                parameter.ParameterName = dialect.MakeParameter(value.SqlName, value.Index);
            }

            parameter.Value = value.Value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }
    }
}
