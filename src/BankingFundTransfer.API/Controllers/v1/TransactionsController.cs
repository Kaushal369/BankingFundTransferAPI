using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BankingFundTransfer.API.Controllers.v1;

[ApiController]
[Authorize]
[Route("api/v1/transactions")]
public sealed class TransactionsController : ControllerBase
{
    private readonly ITransactionService _transactionService;

    public TransactionsController(ITransactionService transactionService)
    {
        _transactionService = transactionService;
    }

    [HttpGet("{transactionId}")]
    public async Task<IActionResult> GetTransactionDetails(
        string transactionId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(transactionId, out var parsedTransactionId))
        {
            return ToProblem(new AppError(400, "INVALID_TRANSACTION_ID", "Transaction identifier must be a valid GUID."));
        }

        var result = await _transactionService.GetTransactionDetailsAsync(parsedTransactionId, cancellationToken);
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
