namespace ServiceDesk.Services;

/// <summary>
/// Conexões HTTP compartilhadas pelo processo. Cada serviço cria um <see cref="HttpClient"/> leve,
/// com seus próprios cabeçalhos, sobre o mesmo handler: o pool de conexões e o TLS são reaproveitados
/// entre sincronizações, sem esgotar sockets e respeitando mudanças de DNS.
/// </summary>
internal static class ConexaoHttp
{
    // Chatwoot: sem redirecionamento automático, para não reenviar api_access_token a outro host.
    private static readonly SocketsHttpHandler Chatwoot = new()
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
        MaxConnectionsPerServer = 8
    };

    // Downloads públicos (anexos, GitHub Releases): seguem redirecionamentos para CDNs e nunca levam a chave.
    private static readonly SocketsHttpHandler Publico = new()
    {
        AllowAutoRedirect = true,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2)
    };

    public static HttpClient NovoClienteChatwoot() => new(Chatwoot, disposeHandler: false);

    public static HttpClient NovoClientePublico(TimeSpan timeout) => new(Publico, disposeHandler: false) { Timeout = timeout };
}
