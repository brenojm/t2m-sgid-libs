using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using T2M.SGId.Authentication;

namespace T2M.SGId.Login;

/// <summary>Escrita e leitura dos cookies do login.</summary>
/// <remarks>
/// O cookie de sessão segue <c>SGId:Session</c>. O cookie de <c>state</c> é sempre
/// <c>HttpOnly</c> e preso ao host: ele é interno ao início do login e pertence só a esta
/// aplicação, mesmo quando a sessão é compartilhada no domínio-pai.
/// </remarks>
public sealed class SGIdSessionCookies
{
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);

    private readonly SGIdSessionOptions _session;
    private readonly SGIdLoginOptions _login;
    private readonly TimeProvider _time;

    /// <summary>Cria o gerenciador de cookies.</summary>
    public SGIdSessionCookies(IOptions<SGIdOptions> sgid, IOptions<SGIdLoginOptions> login, TimeProvider time)
    {
        _session = sgid.Value.Session;
        _login = login.Value;
        _time = time;
    }

    /// <summary>Guarda o <c>state</c> do login em andamento.</summary>
    public void WriteState(HttpResponse response, string state)
    {
        var options = StateOptions();
        options.Expires = _time.GetUtcNow().Add(StateLifetime);

        response.Cookies.Append(_login.StateCookieName, state, options);
    }

    /// <summary>Lê o <c>state</c> gravado no início do login.</summary>
    public string? ReadState(HttpRequest request) =>
        request.Cookies.TryGetValue(_login.StateCookieName, out var state) ? state : null;

    /// <summary>Apaga o cookie de <c>state</c>.</summary>
    public void ClearState(HttpResponse response) => response.Cookies.Delete(_login.StateCookieName, StateOptions());

    /// <summary>
    /// Grava a sessão. O cookie expira junto com o token: nunca sobrevive a ele.
    /// </summary>
    public void WriteSession(HttpResponse response, string token, DateTimeOffset tokenExpiresAt) =>
        response.Cookies.Append(_session.CookieName, token, SessionOptions(tokenExpiresAt));

    /// <summary>Apaga a sessão, com o mesmo nome, domínio e caminho da criação.</summary>
    public void ClearSession(HttpResponse response) =>
        response.Cookies.Delete(_session.CookieName, SessionOptions(expires: null));

    private CookieOptions StateOptions() => new()
    {
        HttpOnly = true,
        Secure = _session.Secure,
        SameSite = SameSiteMode.Lax,
        Path = "/",
    };

    private CookieOptions SessionOptions(DateTimeOffset? expires) => new()
    {
        HttpOnly = _session.HttpOnly,
        Secure = _session.Secure,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Domain = string.IsNullOrWhiteSpace(_session.CookieDomain) ? null : _session.CookieDomain,
        Expires = expires,
    };
}
