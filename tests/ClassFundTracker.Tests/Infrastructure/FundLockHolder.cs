using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace ClassFundTracker.Tests.Infrastructure;

// Holds ONE Subclass row lock on its own connection, exactly the way the application takes it
// (DashboardController.LockFundAsync: "UPDATE Funds SET Status = Status" inside a transaction). While it is held,
// every request that changes that Subclass passes its early checks on the current data and then waits at its own
// lock statement. The test waits until SQL Server itself reports the expected number of waiting sessions, then
// releases the lock, so the requests really overlap and then run one after another.
//
// No timing guesses: readiness is a condition read from sys.dm_tran_locks (the short pause between checks only
// limits polling), with a deadline that fails with a clear message instead of hanging. The lock is released by a
// ROLLBACK, so the holder itself never changes any data. Disposing releases it too, also after a failure.
public sealed class FundLockHolder : IAsyncDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);

    private readonly SqlConnection _connection;
    private SqlTransaction? _transaction;

    private FundLockHolder(SqlConnection connection, SqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public static async Task<FundLockHolder> AcquireAsync(SqlServerTestDatabase database, int fundId)
    {
        var connection = new SqlConnection(database.ConnectionString);
        try
        {
            await connection.OpenAsync();
            var transaction = (SqlTransaction)await connection.BeginTransactionAsync();

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE [Funds] SET [Status] = [Status] WHERE [FundId] = @fundId";
            command.Parameters.AddWithValue("@fundId", fundId);

            if (await command.ExecuteNonQueryAsync() != 1)
            {
                throw new InvalidOperationException($"Subclass {fundId} does not exist, so its row lock can't be held.");
            }

            return new FundLockHolder(connection, transaction);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    // Returns once exactly `expected` other sessions are waiting for a lock in this database. Fails straight away
    // when a request finishes without queueing (it was refused or failed before reaching the lock), and after
    // `timeout` when the requests never queue.
    public async Task WaitUntilQueuedAsync(int expected, IReadOnlyCollection<Task> requests, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        var waiting = 0;

        while (true)
        {
            var finished = requests.FirstOrDefault(r => r.IsCompleted);
            if (finished != null)
            {
                throw new InvalidOperationException(
                    "Setup: a request finished before it queued behind the Subclass row lock, so the requests can't overlap. "
                    + (finished.Exception?.GetBaseException().Message ?? "It returned a result early."));
            }

            waiting = await CountWaitingSessionsAsync();
            if (waiting == expected)
            {
                return;
            }

            if (waiting > expected)
            {
                throw new InvalidOperationException($"Setup: {waiting} sessions are waiting for a lock, but only {expected} requests were started.");
            }

            if (clock.Elapsed > timeout)
            {
                throw new TimeoutException(
                    $"Setup: only {waiting} of {expected} requests queued behind the Subclass row lock within {timeout.TotalSeconds:0} s.");
            }

            await Task.Delay(PollInterval);
        }
    }

    public async Task ReleaseAsync()
    {
        if (_transaction == null)
        {
            return;
        }

        var transaction = _transaction;
        _transaction = null;
        await transaction.RollbackAsync();   // changes nothing; only ends the lock
        await transaction.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await ReleaseAsync();
        }
        finally
        {
            await _connection.DisposeAsync();
        }
    }

    // Sessions (other than this one) with a lock request in state WAIT in this database.
    private async Task<int> CountWaitingSessionsAsync()
    {
        await using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText =
            "SELECT COUNT(DISTINCT request_session_id) FROM sys.dm_tran_locks " +
            "WHERE resource_database_id = DB_ID() AND request_status = 'WAIT' AND request_session_id <> @@SPID";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
