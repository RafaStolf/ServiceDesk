namespace ServiceDesk.Services;

public sealed record ConfiguracaoChatwoot(string BaseUrl, string Token, long ContaId, long? UsuarioId, long? InboxId);

public static class CarregadorConfiguracaoChatwoot
{
    public static ConfiguracaoChatwoot Carregar()
    {
        var propriedades = ConfiguracaoLocal.CarregarPropriedades();

        propriedades.TryGetValue("chatwoot.base-url", out var baseUrl);
        propriedades.TryGetValue("chatwoot.api-access-token", out var token);
        propriedades.TryGetValue("chatwoot.account-id", out var conta);
        propriedades.TryGetValue("chatwoot.user-id", out var usuario);
        propriedades.TryGetValue("chatwoot.inbox-id", out var inbox);

        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(token) || !long.TryParse(conta, out var contaId))
            throw new InvalidOperationException("Preencha chatwoot.base-url, chatwoot.api-access-token e chatwoot.account-id em application.properties.");

        if (!EnderecoSeguro(baseUrl.Trim(), out var endereco))
            throw new InvalidOperationException("chatwoot.base-url precisa ser um endereço HTTPS, sem usuário ou senha na URL.");

        return new ConfiguracaoChatwoot(endereco.TrimEnd('/'), token, contaId,
            long.TryParse(usuario, out var usuarioId) ? usuarioId : null,
            long.TryParse(inbox, out var inboxId) ? inboxId : null);
    }

    /// <summary>Aceita somente HTTPS; HTTP apenas em loopback, para os testes locais com API simulada.</summary>
    internal static bool EnderecoSeguro(string valor, out string endereco)
    {
        endereco = valor;
        if (!Uri.TryCreate(valor, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo)) return false;
        return uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
    }
}
