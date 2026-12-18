using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using T2M.SGId.Authentication;

namespace T2M.SGId.Client;

/// <summary>Encadeia o registro dos clientes de integração.</summary>
public sealed class SGIdClientBuilder
{
    internal SGIdClientBuilder(IServiceCollection services, IConfiguration configuration)
    {
        Services = services;
        Configuration = configuration;
    }

    /// <summary>Serviços da aplicação.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Configuração da aplicação.</summary>
    public IConfiguration Configuration { get; }
}

/// <summary>Registro da integração entre sistemas.</summary>
public static class SGIdClientExtensions
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Registra o token de sistema do SGId (<see cref="ISGIdTokenProvider"/>).
    /// </summary>
    /// <remarks>
    /// Exige <c>SGId:ClientId</c>, <c>SGId:ClientSecret</c> e <c>SGId:ApiBaseUrl</c>. O
    /// cadastro usado é o mesmo do login do sistema; não há credencial separada por provedor.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A configuração está incompleta ou inválida.</exception>
    public static SGIdClientBuilder AddSGIdClient(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSGIdConfiguration(configuration, SGIdRequirements.ClientCredentials);

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(SGIdTokenProvider.HttpClientName, client => client.Timeout = DefaultTimeout);
        services.TryAddSingleton<ISGIdTokenProvider, SGIdTokenProvider>();
        services.TryAddTransient<SGIdClientCredentialsHandler>();

        return new SGIdClientBuilder(services, configuration);
    }

    /// <summary>
    /// Registra <see cref="IDataCoreClient"/>. Exige <c>DataCore:BaseUrl</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">A configuração está incompleta ou inválida.</exception>
    public static SGIdClientBuilder AddDataCoreClient(this SGIdClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = builder.Configuration.GetSection(DataCoreOptions.SectionName).Get<DataCoreOptions>()
            ?? new DataCoreOptions();

        options.BaseUrl = options.BaseUrl.Trim().TrimEnd('/');

        if (options.BaseUrl.Length == 0)
            throw new InvalidOperationException(
                $"'{DataCoreOptions.SectionName}:BaseUrl' não está configurado. " +
                "Informe a raiz do DataCore do ambiente, sem o /api.");

        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                $"'{DataCoreOptions.SectionName}:BaseUrl' deve ser uma URL http ou https completa.");
        }

        if (options.CacheMinutes < 0)
            throw new InvalidOperationException(
                $"'{DataCoreOptions.SectionName}:CacheMinutes' não pode ser negativo. Use 0 para desligar o cache.");

        builder.Services.TryAddSingleton(Options.Create(options));
        builder.Services.AddMemoryCache();

        builder.Services
            .AddHttpClient<IDataCoreClient, DataCoreClient>(client => client.Timeout = DefaultTimeout)
            .AddSGIdClientCredentials();

        return builder;
    }

    /// <summary>
    /// Registra <see cref="ISGIdDirectoryClient"/>, a consulta de e-mails por role no SGId.
    /// </summary>
    public static SGIdClientBuilder AddSGIdDirectoryClient(this SGIdClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services
            .AddHttpClient<ISGIdDirectoryClient, SGIdDirectoryClient>(client => client.Timeout = DefaultTimeout)
            .AddSGIdClientCredentials();

        return builder;
    }

    /// <summary>
    /// Faz um <see cref="HttpClient"/> da aplicação enviar o token de sistema do SGId.
    /// Requer <see cref="AddSGIdClient"/>.
    /// </summary>
    /// <remarks>
    /// Serve para consumir rotas de integração que ainda não têm cliente tipado neste pacote.
    /// </remarks>
    public static IHttpClientBuilder AddSGIdClientCredentials(this IHttpClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.AddHttpMessageHandler<SGIdClientCredentialsHandler>();
    }
}
