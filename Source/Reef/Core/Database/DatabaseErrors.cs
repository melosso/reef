using System.Data.Common;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;

namespace Reef.Core.Database;

// Asks the driver first and adds what it leaves out
public static class DatabaseErrors
{
    // A lost connection has severity 20 or higher
    private const int ConnectionLost = 20;

    private static readonly HashSet<int> SqlServer =
    [
        .. SqlConfigurableRetryFactory.BaselineTransientErrors,
        601, 617, 669, 1203, 1221, 1807, // locks and moved data
        3935, 3960, 3966, 41301, 41302, 41305, 41325, 41839, // transaction conflicts
        701, 802, 8628, 8645, 8651, 10922, 10936, // memory and workers
        976, 978, 979, 983, 6005, 17142, 17197, // failover, shutdown and pause
        40549, 40550, 40918, 45156, 45157, 45161, 45319 // Azure SQL limits
    ];

    private static readonly HashSet<MySqlErrorCode> MySql =
    [
        MySqlErrorCode.CommandTimeoutExpired, MySqlErrorCode.QueryInterrupted, MySqlErrorCode.QueryTimeout, MySqlErrorCode.ServerShutdown,
        MySqlErrorCode.TooManyUserConnections, MySqlErrorCode.UserLimitReached, MySqlErrorCode.OutOfMemory, MySqlErrorCode.OutOfResources, MySqlErrorCode.LockTableFull
    ];

    public static bool IsTransient(Exception ex) => IsTimeout(ex) || ex switch
    {
        SqlException sql => sql.Class >= ConnectionLost || sql.Errors.Cast<SqlError>().Any(e => SqlServer.Contains(e.Number)),
        MySqlException mysql => mysql.IsTransient || MySql.Contains(mysql.ErrorCode) || mysql.InnerException is IOException or SocketException,
        SqliteException sqlite => sqlite.SqliteErrorCode is 5 or 6, // busy, locked
        DbException other => other.IsTransient,
        _ => false
    };

    public static bool IsTimeout(Exception ex) => ex switch
    {
        SqlException sql => sql.Number == -2,
        MySqlException mysql => mysql.ErrorCode is MySqlErrorCode.CommandTimeoutExpired or MySqlErrorCode.QueryTimeout,
        PostgresException postgres => postgres.SqlState == PostgresErrorCodes.QueryCanceled,
        DbException other => other.InnerException is TimeoutException,
        _ => false
    };
}
