using BankingFundTransfer.API.Extensions;
using BankingFundTransfer.Application.Common.Models;
using BankingFundTransfer.Application.DTOs.Transfers;
using BankingFundTransfer.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BankingFundTransfer.API.Controllers.v1;

[ApiController]
[Authorize]
[EnableRateLimiting(RateLimitingExtensions.TransferPolicy)]
[Route("api/v1/transfers")]
public sealed class TransfersController : ControllerBase
{
    private readonly ITransferService _transferService;

    public TransfersController(ITransferService transferService)
    {
        _transferService = transferService;
    }

    [HttpPost]
    public async Task<IActionResult> InitiateTransfer(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] InitiateTransferRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _transferService.InitiateTransferAsync(idempotencyKey, request, cancellationToken);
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
