using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Queryable.DynamicFilter.Extensions;

/// <summary>
/// <see cref="IExceptionHandler"/> que transforma erro de entrada da biblioteca
/// (<see cref="QueryableException"/>, direto ou dentro de uma <see cref="BadHttpRequestException"/>
/// vinda do binding) em <c>400</c> com <see cref="ProblemDetails"/>, incluindo as extensões
/// <c>errorCode</c> (<see cref="QueryableErrorCodes"/>) e <c>field</c>. Outras exceções passam adiante.
/// </summary>
/// <remarks>
/// Registre com <c>services.AddQueryableProblemDetails()</c> e ligue <c>app.UseExceptionHandler()</c>.
/// </remarks>
public sealed class QueryableExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    /// <summary>Título do <see cref="ProblemDetails"/> devolvido.</summary>
    public const string Title = "Consulta inválida";

    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        QueryableException? error = exception as QueryableException
                                    ?? (exception as BadHttpRequestException)?.InnerException as QueryableException;
        if (error is null)
            return false;

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = Title,
            Detail = error.Message,
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        };
        problem.Extensions["errorCode"] = error.ErrorCode;
        problem.Extensions["field"] = error.Field;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }
}
