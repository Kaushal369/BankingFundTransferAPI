using MySqlConnector;

namespace BankingFundTransfer.Infrastructure.Persistence;

public static class TransientDbRetryHelper
{
    public const int MySqlDeadlockErrorCode = 1213;
    public const int MySqlLockWaitTimeoutErrorCode = 1205;
    public const int MySqlDuplicateKeyErrorCode = 1062;
    public const int DefaultMaxAttempts = 3;

    public static bool IsRetryableMySqlError(Exception exception)
    {
        var mysqlEx = FindMySqlException(exception);
        return mysqlEx is not null &&
               (mysqlEx.Number == MySqlDeadlockErrorCode || mysqlEx.Number == MySqlLockWaitTimeoutErrorCode);
    }

    public static bool IsDuplicateKeyError(Exception exception)
    {
        var mysqlEx = FindMySqlException(exception);
        return mysqlEx is not null && mysqlEx.Number == MySqlDuplicateKeyErrorCode;
    }

    public static async Task<T> ExecuteWithRetryAsync<T>(
        Func<int, CancellationToken, Task<T>> operation,
        Func<Exception, bool> isRetryable,
        int maxAttempts = DefaultMaxAttempts,
        Func<int, TimeSpan>? delayProvider = null,
        CancellationToken cancellationToken = default)
    {
        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await operation(attempt, cancellationToken);
            }
            catch (Exception ex) when (attempt < maxAttempts && isRetryable(ex))
            {
                var delay = delayProvider is not null
                    ? delayProvider(attempt)
                    : ComputeJitteredBackoff(attempt);

                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, cancellationToken);
                }
            }
        }
    }

    private static TimeSpan ComputeJitteredBackoff(int attempt)
    {
        var baseMs = attempt switch
        {
            1 => 25,
            2 => 75,
            _ => 175
        };

        var jitterMs = Random.Shared.Next(0, 35);
        return TimeSpan.FromMilliseconds(baseMs + jitterMs);
    }

    private static MySqlException? FindMySqlException(Exception? ex)
    {
        while (ex is not null)
        {
            if (ex is MySqlException mysqlEx)
            {
                return mysqlEx;
            }

            ex = ex.InnerException;
        }

        return null;
    }
}
