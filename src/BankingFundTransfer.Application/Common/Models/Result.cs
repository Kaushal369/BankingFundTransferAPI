namespace BankingFundTransfer.Application.Common.Models;

public sealed record AppError(
    int StatusCode,
    string ErrorCode,
    string Message,
    IDictionary<string, string[]>? ValidationErrors = null);

public sealed class Result<T>
{
    private Result(bool isSuccess, T? value, AppError? error)
    {
        IsSuccess = isSuccess;
        Value = value;
        Error = error;
    }

    public bool IsSuccess { get; }
    public T? Value { get; }
    public AppError? Error { get; }

    public static Result<T> Success(T value) => new(true, value, null);
    public static Result<T> Failure(AppError error) => new(false, default, error);
}
