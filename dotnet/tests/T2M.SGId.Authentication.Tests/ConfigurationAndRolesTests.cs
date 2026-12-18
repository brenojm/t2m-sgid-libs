using Microsoft.Extensions.Configuration;

namespace T2M.SGId.Authentication.Tests;

public class ConfigurationTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => v.Value))
            .Build();

    [Fact]
    public void Le_a_secao_nova_sem_avisos()
    {
        var result = SGIdConfiguration.Read(Config(
            ("SGId:ClientId", TestTokens.SystemId),
            ("SGId:PublicKey", TestTokens.PublicKeyBase64)));

        Assert.Equal(TestTokens.SystemId, result.Options.ClientId);
        Assert.Equal(30, result.Options.ClockSkewSeconds);
        Assert.Equal("t2m_sso", result.Options.Session.CookieName);
        Assert.True(result.Options.Session.HttpOnly);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Aceita_a_chave_publica_com_cabecalho_pem()
    {
        var result = SGIdConfiguration.Read(Config(
            ("SGId:ClientId", TestTokens.SystemId),
            ("SGId:PublicKey", TestTokens.PublicKeyPem)));

        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData("JwtSettings:SystemId")]
    [InlineData("JwtSettings:SistemaId")]
    public void Aceita_o_id_do_sistema_pelas_chaves_antigas(string legacyKey)
    {
        var result = SGIdConfiguration.Read(Config(
            (legacyKey, TestTokens.SystemId),
            ("SGId:PublicKey", TestTokens.PublicKeyBase64)));

        Assert.Equal(TestTokens.SystemId, result.Options.ClientId);
        Assert.Contains(legacyKey, Assert.Single(result.Warnings));
    }

    [Fact]
    public void Chave_antiga_igual_a_nova_nao_gera_aviso_nem_erro()
    {
        var result = SGIdConfiguration.Read(Config(
            ("SGId:ClientId", TestTokens.SystemId),
            ("JwtSettings:SystemId", TestTokens.SystemId.ToUpperInvariant()),
            ("SGId:PublicKey", TestTokens.PublicKeyBase64)));

        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Recusa_ids_divergentes_entre_a_chave_nova_e_a_antiga()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => SGIdConfiguration.Read(Config(
            ("SGId:ClientId", TestTokens.SystemId),
            ("JwtSettings:SystemId", TestTokens.OtherSystemId),
            ("SGId:PublicKey", TestTokens.PublicKeyBase64))));

        Assert.Contains("valores diferentes", exception.Message);
    }

    [Fact]
    public void Le_o_cookie_de_sessao_da_secao_antiga()
    {
        var result = SGIdConfiguration.Read(Config(
            ("SGId:ClientId", TestTokens.SystemId),
            ("SGId:PublicKey", TestTokens.PublicKeyBase64),
            ("Session:CookieName", "legado"),
            ("Session:CookieDomain", ".t2mlab.com"),
            ("Session:SecureCookie", "false")));

        Assert.Equal("legado", result.Options.Session.CookieName);
        Assert.Equal(".t2mlab.com", result.Options.Session.CookieDomain);
        Assert.False(result.Options.Session.Secure);
        Assert.True(result.Options.Session.HttpOnly);
        Assert.Contains("Session:*", Assert.Single(result.Warnings));
    }

    [Fact]
    public void Secao_nova_de_sessao_prevalece_sobre_a_antiga()
    {
        var result = SGIdConfiguration.Read(Config(
            ("SGId:ClientId", TestTokens.SystemId),
            ("SGId:PublicKey", TestTokens.PublicKeyBase64),
            ("SGId:Session:CookieName", "novo"),
            ("Session:CookieName", "legado")));

        Assert.Equal("novo", result.Options.Session.CookieName);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Sem_client_id_falha_dizendo_a_chave()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            SGIdConfiguration.Read(Config(("SGId:PublicKey", TestTokens.PublicKeyBase64))));

        Assert.Contains("'SGId:ClientId'", exception.Message);
    }

    [Fact]
    public void Sem_chave_publica_falha_dizendo_a_chave()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            SGIdConfiguration.Read(Config(("SGId:ClientId", TestTokens.SystemId))));

        Assert.Contains("'SGId:PublicKey'", exception.Message);
    }

    [Theory]
    [InlineData("isto não é base64")]
    [InlineData("aGVsbG8gd29ybGQ=")]
    public void Chave_publica_invalida_falha_com_mensagem_clara(string publicKey)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => SGIdConfiguration.Read(Config(
            ("SGId:ClientId", TestTokens.SystemId),
            ("SGId:PublicKey", publicKey))));

        Assert.Contains("não é uma chave pública RSA válida", exception.Message);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("301")]
    public void Tolerancia_fora_da_faixa_e_recusada(string clockSkew)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => SGIdConfiguration.Read(Config(
            ("SGId:ClientId", TestTokens.SystemId),
            ("SGId:PublicKey", TestTokens.PublicKeyBase64),
            ("SGId:ClockSkewSeconds", clockSkew))));

        Assert.Contains("ClockSkewSeconds", exception.Message);
    }
}

public class RolesTests
{
    private const string Id = TestTokens.SystemId;

    [Fact]
    public void Extrai_as_roles_do_sistema()
    {
        var roles = SGIdRoles.Extract([$"{Id}:A_ADMIN,A_GESTOR"], Id);

        Assert.Equal(["A_ADMIN", "A_GESTOR"], roles);
    }

    [Fact]
    public void Ignora_outros_sistemas()
    {
        var roles = SGIdRoles.Extract([$"{TestTokens.OtherSystemId}:B_ADMIN", $"{Id}:A_GESTOR"], Id);

        Assert.Equal(["A_GESTOR"], roles);
    }

    [Fact]
    public void Compara_o_id_sem_diferenciar_maiusculas_e_ignora_espacos()
    {
        var roles = SGIdRoles.Extract([$" {Id.ToUpperInvariant()} : A_ADMIN , A_GESTOR ,"], Id);

        Assert.Equal(["A_ADMIN", "A_GESTOR"], roles);
    }

    [Fact]
    public void Junta_entradas_repetidas_do_mesmo_sistema_sem_duplicar()
    {
        var roles = SGIdRoles.Extract([$"{Id}:A_ADMIN", $"{Id}:A_ADMIN,A_GESTOR"], Id);

        Assert.Equal(["A_ADMIN", "A_GESTOR"], roles);
    }

    [Theory]
    [InlineData("sem-separador")]
    [InlineData("")]
    [InlineData(TestTokens.SystemId + ":")]
    public void Entrada_malformada_ou_vazia_nao_gera_role(string claim)
    {
        Assert.Empty(SGIdRoles.Extract([claim], Id));
    }

    [Fact]
    public void Id_do_sistema_vazio_nao_casa_com_nada()
    {
        Assert.Empty(SGIdRoles.Extract([":A_ADMIN"], ""));
    }

    [Fact]
    public void Nome_de_role_diferencia_maiusculas()
    {
        var roles = SGIdRoles.Extract([$"{Id}:a_admin,A_ADMIN"], Id);

        Assert.Equal(["a_admin", "A_ADMIN"], roles);
    }
}
