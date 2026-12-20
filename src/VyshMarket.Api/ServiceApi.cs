using System.Data.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using KestrelServerOptions = Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions;

namespace VyshMarket.Api;

public static class ServiceApi
{
    private const int MaxKeyLength = 100;
    private const int MaxBodyBytes = 16 * 1024;

    public static void AddServiceApi(this IServiceCollection services)
    {
        services.Configure<KestrelServerOptions>(options => options.Limits.MaxRequestBodySize = MaxBodyBytes);
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen();
        services.AddProblemDetails();
        services.AddSingleton(TimeProvider.System);
    }

    public static void UseServiceApi(this WebApplication app)
    {
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            StatusCodeSelector = error => error switch
            {
                BadHttpRequestException badRequest => badRequest.StatusCode,
                DbException { IsTransient: true } => StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status500InternalServerError
            }
        });
        app.UseStatusCodePages();
        app.UseSwagger();
        app.UseSwaggerUI();
        app.MapGet("/health", () => Results.Ok()).ExcludeFromDescription();
    }

    public static RouteGroupBuilder UserGroup(this WebApplication app, string path) =>
        app.MapGroup(path).AddEndpointFilter(ValidateHeadersAsync);

    private static ValueTask<object?> ValidateHeadersAsync(EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var headers = context.HttpContext.Request.Headers;
        if (!Guid.TryParse(headers["X-User-Id"], out Guid user) || user == Guid.Empty)
        {
            return ValueTask.FromResult<object?>(Results.Problem(
                "X-User-Id must be a non-empty UUID.", statusCode: 400));
        }

        if (headers.TryGetValue("Idempotency-Key", out var keys))
        {
            string key = keys.ToString();
            if (keys.Count != 1 || key.Length is < 1 or > MaxKeyLength || key.Any(c => c is < '!' or > '~'))
            {
                return ValueTask.FromResult<object?>(Results.Problem(
                    $"Idempotency-Key must have 1–{MaxKeyLength} printable ASCII characters without spaces.",
                    statusCode: 400));
            }
        }
        return next(context);
    }
}
