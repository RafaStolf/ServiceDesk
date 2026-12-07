using System.Net;
using System.Text;
using ServiceDesk.Services;

internal static class PerformanceTests
{
    public static async Task ExecutarAsync()
    {
        var api = new ApiContadora();
        var cache = new CacheInteracoes();
        using (var sync = Criar(api))
        {
            var primeira = (await sync.SincronizarAsync(cache, CancellationToken.None)).Single();
            Verificar(api.Listagens == 2 && api.Historicos == 1,
                "página incompleta encerra a listagem sem GET vazio por situação");
            Verificar(primeira.UltimaInteracaoAgenteEm == DateTimeOffset.FromUnixTimeSeconds(1794340000), "primeira leitura calcula a interação");
        }
        using (var sync = Criar(api))
        {
            var segunda = (await sync.SincronizarAsync(cache, CancellationToken.None)).Single();
            Verificar(api.Historicos == 1 && segunda.UltimaInteracaoAgenteEm == DateTimeOffset.FromUnixTimeSeconds(1794340000),
                "conversa sem atividade nova reaproveita o cache sem reler mensagens");
        }
        api.UltimaAtividade = 1794340999;
        using (var sync = Criar(api))
        {
            await sync.SincronizarAsync(cache, CancellationToken.None);
            Verificar(api.Historicos == 2, "last_activity_at diferente relê o histórico");
        }
        api.Agente = 77;
        using (var sync = Criar(api))
        {
            await sync.SincronizarAsync(cache, CancellationToken.None);
            Verificar(api.Historicos == 3, "troca de agente atribuído relê o histórico");
        }
        api.SemConversas = true;
        using (var sync = Criar(api))
        {
            await sync.SincronizarAsync(cache, CancellationToken.None);
            Verificar(cache.Quantidade == 0, "conversa que saiu da fila sai do cache");
        }

        var agora = DateTimeOffset.UnixEpoch;
        var expira = new CacheInteracoes(() => agora);
        var versao = new CacheInteracoes.Versao(DateTimeOffset.UnixEpoch, 42);
        expira.Guardar(1, versao, new ChatwootSyncService.InteracoesDaConversa(null, null, null));
        Verificar(expira.Obter(1, versao) is not null, "cache vale dentro da validade");
        agora += CacheInteracoes.Validade;
        Verificar(expira.Obter(1, versao) is null, "cache expira e força nova leitura periódica");
        Verificar(new CacheInteracoes().Obter(1, new(null, 42)) is null, "sem last_activity_at nada é reaproveitado");
    }

    private static ChatwootSyncService Criar(ApiContadora api) =>
        new(new("https://chatwoot.invalid", "TOKEN-FICTICIO", 1, 42, 1), new HttpClient(api, disposeHandler: false));

    private sealed class ApiContadora : HttpMessageHandler
    {
        public int Listagens, Historicos;
        public long UltimaAtividade = 1794340500;
        public long Agente = 42;
        public bool SemConversas;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Get) throw new InvalidOperationException("Somente GET.");
            var caminho = request.RequestUri!.PathAndQuery;
            string json;
            if (caminho.Contains("/messages"))
            {
                Interlocked.Increment(ref Historicos);
                json = caminho.Contains("before=")
                    ? """{"payload":[]}"""
                    : $$$$"""{"payload":[{"id":1,"created_at":1794340000,"message_type":1,"private":false,"sender":{"id":{{{{Agente}}}},"type":"user"}},{"id":2,"created_at":1794340010,"message_type":0,"private":false,"sender":{"id":20,"type":"contact"}}]}""";
            }
            else if (caminho.Contains("/conversations?"))
            {
                Interlocked.Increment(ref Listagens);
                if (caminho.Contains("page=2")) throw new InvalidOperationException("Página 2 não deveria ser pedida.");
                json = SemConversas || !caminho.Contains("status=open")
                    ? """{"data":{"payload":[]}}"""
                    : $$$$"""{"data":{"payload":[{"id":10,"status":"open","last_activity_at":{{{{UltimaAtividade}}}},"meta":{"assignee":{"id":{{{{Agente}}}},"type":"user"},"sender":{"name":"Contato"}}}]}}""";
            }
            else throw new InvalidOperationException("Caminho inesperado: " + caminho);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private static void Verificar(bool condicao, string descricao)
    {
        if (!condicao) throw new InvalidOperationException(descricao);
        Console.WriteLine("OK: " + descricao);
    }
}
