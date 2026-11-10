using CsvHelper;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace DotnetAPI.Infrastructure;

/// <summary>
/// Converts unhandled exceptions into RFC 7807 ProblemDetails responses.
/// Validation-type errors (bad input, unreadable CSV) become 400 with a clear message;
/// everything else becomes a generic 500 without leaking internals.
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(IProblemDetailsService problemDetailsService, ILogger<GlobalExceptionHandler> logger)
    {
        _problemDetailsService = problemDetailsService;
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title, detail) = Map(exception);

        if (status >= 500)
            _logger.LogError(exception, "Unhandled exception for {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        else
            _logger.LogWarning("Request rejected ({Status}): {Detail}", status, detail);

        httpContext.Response.StatusCode = status;

        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = detail
            }
        });
    }

    private static (int Status, string Title, string Detail) Map(Exception exception) => exception switch
    {
        HeaderValidationException hv => (
            StatusCodes.Status400BadRequest,
            "Invalid CSV header",
            "CSV is missing required column(s): "
                + string.Join(", ", hv.InvalidHeaders.SelectMany(h => h.Names).Distinct())
                + ". Expected columns: Date, Description, Amount."),

        CsvHelperException => (
            StatusCodes.Status400BadRequest,
            "Invalid CSV file",
            "The CSV file could not be read. Check that it is a valid comma-separated file."),

        System.ComponentModel.DataAnnotations.ValidationException ve => (
            StatusCodes.Status400BadRequest,
            "Validation failed",
            ve.Message),

        BadHttpRequestException bad => (
            bad.StatusCode,
            "Bad request",
            bad.Message),

        _ => (
            StatusCodes.Status500InternalServerError,
            "An unexpected error occurred",
            "An unexpected error occurred while processing the request.")
    };
}
