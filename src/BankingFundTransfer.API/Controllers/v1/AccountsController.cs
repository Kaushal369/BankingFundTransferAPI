using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.DTOs.Accounts;
using BankingFundTransfer.Application.DTOs.Transactions;
using BankingFundTransfer.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BankingFundTransfer.API.Controllers.v1;

[ApiController]
[Authorize]
[Route("api/v1/accounts")]
public sealed class AccountsController : ControllerBase
{
    private readonly IAccountService _accountService;
    private readonly ITransactionService _transactionService;

    public AccountsController(
        IAccountService accountService,
        ITransactionService transactionService)
    {
        _accountService = accountService;
        _transactionService = transactionService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAccounts(
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        var result = await _accountService.GetAccountsAsync(new AccountListQuery(status), cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        return Ok(result.Value);
    }

    [HttpGet("{accountId}")]
    public async Task<IActionResult> GetAccountDetails(
        string accountId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(accountId, out var parsedAccountId))
        {
            return ToProblem(new AppError(400, "INVALID_ACCOUNT_ID", "Account identifier must be a valid GUID."));
        }

        var result = await _accountService.GetAccountDetailsAsync(parsedAccountId, cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        return Ok(result.Value);
    }

    [HttpGet("{accountId}/balance")]
    public async Task<IActionResult> GetAccountBalance(
        string accountId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(accountId, out var parsedAccountId))
        {
            return ToProblem(new AppError(400, "INVALID_ACCOUNT_ID", "Account identifier must be a valid GUID."));
        }

        var result = await _accountService.GetAccountBalanceAsync(parsedAccountId, cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        return Ok(result.Value);
    }

    [HttpGet("{accountId}/transactions")]
    public async Task<IActionResult> GetAccountTransactions(
        string accountId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        [FromQuery] string? transactionType = null,
        [FromQuery] string? status = null,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(accountId, out var parsedAccountId))
        {
            return ToProblem(new AppError(400, "INVALID_ACCOUNT_ID", "Account identifier must be a valid GUID."));
        }

        var query = new TransactionHistoryQuery(pageNumber, pageSize, startDate, endDate, transactionType, status);
        var result = await _transactionService.GetAccountTransactionsAsync(parsedAccountId, query, cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        return Ok(result.Value);
    }

    private ObjectResult ToProblem(AppError error)
    {
        var problem = new ProblemDetails
        {
            Status = error.StatusCode,
            Title = error.ErrorCode,
            Detail = error.Message
        };
        problem.Extensions["errorCode"] = error.ErrorCode;

        if (error.ValidationErrors is not null)
        {
            problem.Extensions["errors"] = error.ValidationErrors;
        }

        return StatusCode(error.StatusCode, problem);
    }
}
