using System.Net;
using ServiceDesk.Services;

internal static class SegurancaTests
{
    public static async Task ExecutarAsync()
    {
        VerificarConfiguracaoCifrada();
        VerificarEndereco();
        VerificarMensagensDeFalha();
        await VerificarCabecalhosAsync();
    }

    private static void VerificarConfiguracaoCifrada()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "ServiceDesk-Seguranca-Test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        var arquivo = Path.Combine(pasta, "application.properties");
        try
        {
            const string token = "TOKEN-FICTICIO==com=iguais";
            ConfiguracaoLocal.Gravar(arquivo, new Dictionary<string, string>
            {
                ["chatwoot.base-url"] = "https://chatwoot.invalid",
                ["chatwoot.api-access-token"] = token
            });
            var texto = File.ReadAllText(arquivo);
            var bruto = ConfiguracaoLocal.LerArquivo(arquivo);
            var revelado = ConfiguracaoLocal.Revelar(bruto, tolerante: false);
            Verificar(revelado["chatwoot.api-access-token"] == token && !revelado.ContainsKey("chatwoot.api-access-token.dpapi"),
                "chave da API é lida de volta sem expor a entrada cifrada");
            if (ProtecaoSegredo.Disponivel)
            {
                Verificar(!texto.Contains("TOKEN-FICTICIO") && bruto.ContainsKey("chatwoot.api-access-token.dpapi")
                    && !ConfiguracaoLocal.TemSegredoEmTextoPuro(bruto), "chave da API é gravada cifrada com DPAPI");
                var legado = new Dictionary<string, string>(bruto) { ["chatwoot.api-access-token"] = "NOVO-TOKEN-MANUAL" };
                Verificar(ConfiguracaoLocal.TemSegredoEmTextoPuro(legado)
                    && ConfiguracaoLocal.Revelar(legado, tolerante: false)["chatwoot.api-access-token"] == "NOVO-TOKEN-MANUAL",
                    "chave em texto puro editada à mão prevalece e é marcada para migração");
                var corrompido = new Dictionary<string, string> { ["chatwoot.api-access-token.dpapi"] = "AAAA" };
                Verificar(!ConfiguracaoLocal.Revelar(corrompido, tolerante: true).ContainsKey("chatwoot.api-access-token"),
                    "chave cifrada ilegível não impede salvar uma nova");
                try { ConfiguracaoLocal.Revelar(corrompido, tolerante: false); throw new Exception("chave ilegível foi aceita"); }
                catch (InvalidOperationException) { Verificar(true, "chave cifrada ilegível pede nova configuração"); }
            }
        }
        finally { Directory.Delete(pasta, recursive: true); }
    }

    private static void VerificarEndereco()
    {
        Verificar(CarregadorConfiguracaoChatwoot.EnderecoSeguro("https://chatwoot.invalid", out _), "HTTPS é aceito");
        Verificar(CarregadorConfiguracaoChatwoot.EnderecoSeguro("http://127.0.0.1:5000", out _), "HTTP só em loopback, para testes locais");
        Verificar(!CarregadorConfiguracaoChatwoot.EnderecoSeguro("http://chatwoot.invalid", out _), "HTTP remoto é recusado");
        Verificar(!CarregadorConfiguracaoChatwoot.EnderecoSeguro("https://usuario:senha@chatwoot.invalid", out _), "credenciais na URL são recusadas");
        Verificar(!CarregadorConfiguracaoChatwoot.EnderecoSeguro("chatwoot.invalid", out _), "endereço sem esquema é recusado");
    }

    private static void VerificarMensagensDeFalha()
    {
        Verificar(ChatwootSyncService.DescreverFalha(HttpStatusCode.Unauthorized, null).Contains("chave da API"), "401 orienta a revisar a chave");
        Verificar(ChatwootSyncService.DescreverFalha(HttpStatusCode.TooManyRequests, null).Contains("Aguarde"), "429 orienta a aguardar");
        Verificar(ChatwootSyncService.DescreverFalha(HttpStatusCode.MovedPermanently, null).Contains("redirecionou"), "redirecionamento não é seguido nem silenciado");
        Verificar(ChatwootSyncService.DescreverFalha(HttpStatusCode.BadGateway, null).Contains("indisponível"), "5xx informa indisponibilidade");
    }

    private static async Task VerificarCabecalhosAsync()
    {
        var api = new ApiCabecalhos();
        using var sync = new ChatwootSyncService(new("https://chatwoot.invalid", "TOKEN-FICTICIO", 1, 42, 1), new HttpClient(api));
        await sync.SincronizarAsync(CancellationToken.None);
        Verificar(api.Requisicoes > 0 && !api.RecebeuAuthorization && api.RecebeuToken, "chave enviada só em api_access_token, sem Authorization");
    }

    private sealed class ApiCabecalhos : HttpMessageHandler
    {
        public int Requisicoes;
        public bool RecebeuAuthorization;
        public bool RecebeuToken = true;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requisicoes++;
            RecebeuAuthorization |= request.Headers.Authorization is not null;
            RecebeuToken &= request.Headers.TryGetValues("api_access_token", out var valores) && valores.Single() == "TOKEN-FICTICIO";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":{"payload":[]}}""", System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private static void Verificar(bool condicao, string descricao)
    {
        if (!condicao) throw new InvalidOperationException(descricao);
        Console.WriteLine("OK: " + descricao);
    }
}
