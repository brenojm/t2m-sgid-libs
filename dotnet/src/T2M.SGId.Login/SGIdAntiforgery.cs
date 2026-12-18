using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using T2M.SGId.Authentication;

namespace T2M.SGId.Login;

/// <summary>
/// Proteção contra CSRF para as operações que alteram estado quando a requisição é
/// autenticada pelo cookie de sessão.
/// </summary>
/// <remarks>
/// CSRF só existe quando o navegador envia a credencial sozinho, que é o caso do cookie.
/// Uma requisição com <c>Authorization: Bearer</c> carrega a credencial de forma explícita
/// e não é forjável por outro site; por isso é dispensada da verificação.
/// </remarks>
public static class SGIdAntiforgery
{
    /// <summary>Header em que o frontend devolve o token.</summary>
    public const string HeaderName = "X-XSRF-TOKEN";

    /// <summary>Cookie legível pelo frontend, de onde o token pode ser lido.</summary>
    public const string CookieName = "XSRF-TOKEN";

    /// <summary>
    /// Confere o token antiforgery. Devolve <c>null</c> quando a requisição pode seguir e a
    /// resposta 400 quando deve ser recusada.
    /// </summary>
    public static async Task<IResult?> ValidateAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);

        // Requisição anônima é problema de autenticação, não de CSRF: quem responde é a
        // autorização, com 401.
        if (http.User.Identity?.IsAuthenticated != true)
            return null;

        if (http.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
            return null;
        }
        catch (AntiforgeryValidationException)
        {
            return Results.Json(
                new SGIdErrorResponse(
                    "Requisição inválida",
                    StatusCodes.Status400BadRequest,
                    "Antiforgery",
                    "Token antiforgery ausente ou inválido.",
                    $"{http.Request.Method} {http.Request.Path}"),
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>
    /// Exige o token antiforgery neste endpoint ou grupo de minimal API.
    /// </summary>
    public static TBuilder RequireSGIdAntiforgery<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new SGIdAntiforgeryRequired());

        return builder.AddEndpointFilter(async (context, next) =>
            await ValidateAsync(context.HttpContext) ?? await next(context));
    }

    /// <summary>Métodos que não alteram estado e por isso dispensam o token.</summary>
    internal static bool IsSafeMethod(string method) =>
        HttpMethods.IsGet(method) || HttpMethods.IsHead(method)
        || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method);

    private sealed class SGIdAntiforgeryRequired : ISGIdAntiforgeryMetadata;
}

/// <summary>
/// Metadado presente nos endpoints que exigem o token antiforgery. Serve para a
/// documentação (Swagger) anunciar o header.
/// </summary>
public interface ISGIdAntiforgeryMetadata;

/// <summary>
/// Exige o token antiforgery na action ou no controller, quando a requisição é autenticada
/// pelo cookie de sessão.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class ValidateSGIdAntiforgeryAttribute : Attribute, IAsyncAuthorizationFilter, ISGIdAntiforgeryMetadata
{
    /// <inheritdoc />
    public Task OnAuthorizationAsync(AuthorizationFilterContext context) =>
        SGIdAntiforgeryFilter.RunAsync(context);
}

/// <summary>
/// Exige o token antiforgery em toda requisição que altera estado (tudo menos GET, HEAD,
/// OPTIONS e TRACE), quando a requisição é autenticada pelo cookie de sessão.
/// </summary>
/// <remarks>
/// Feito para ser registrado como filtro global, para que nenhuma action nova fique sem
/// proteção por esquecimento:
/// <code>builder.Services.AddControllers(o => o.Filters.Add&lt;AutoValidateSGIdAntiforgeryAttribute&gt;());</code>
/// </remarks>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AutoValidateSGIdAntiforgeryAttribute : Attribute, IAsyncAuthorizationFilter
{
    /// <inheritdoc />
    public Task OnAuthorizationAsync(AuthorizationFilterContext context) =>
        SGIdAntiforgery.IsSafeMethod(context.HttpContext.Request.Method)
            ? Task.CompletedTask
            : SGIdAntiforgeryFilter.RunAsync(context);
}

internal static class SGIdAntiforgeryFilter
{
    public static async Task RunAsync(AuthorizationFilterContext context)
    {
        var failure = await SGIdAntiforgery.ValidateAsync(context.HttpContext);

        if (failure is null)
            return;

        context.Result = new ObjectResult(new SGIdErrorResponse(
            "Requisição inválida",
            StatusCodes.Status400BadRequest,
            "Antiforgery",
            "Token antiforgery ausente ou inválido.",
            $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}"))
        {
            StatusCode = StatusCodes.Status400BadRequest,
        };
    }
}
