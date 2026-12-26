using BankingFundTransfer.API.Extensions;
using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.DTOs.Deposits;
using BankingFundTransfer.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BankingFundTransfer.API.Controllers.v1;

[ApiController]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting(RateLimitingExtensions.DepositPolicy)]
[Route("api/v1/deposits")]
public sealed class DepositsController : ControllerBase
{
    private readonly IDepositService _depositService;

    public DepositsController(IDepositService depositService)
    {
        _depositService = depositService;
    }

    [HttpPost]
    public async Task<IActionResult> InitiateDeposit(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] InitiateDepositRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _depositService.InitiateDepositAsync(idempotencyKey, request, cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        var execution = result.Value!;
        Response.Headers["X-Idempotent-Replay"] = execution.IsIdempotentReplay ? "true" : "false";

        if (execution.RetryAfterSeconds.HasValue)
        {
            Response.Headers["Retry-After"] = execution.RetryAfterSeconds.Value.ToString();
        }

        return new ContentResult
        {
            StatusCode = execution.StatusCode,
            ContentType = "application/json",
            Content = execution.ResponseBodyJson
        };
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
