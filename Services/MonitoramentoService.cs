using ServiceDesk.Models;

namespace ServiceDesk.Services;

public sealed record ResultadoMonitoramento(IReadOnlyList<AtendimentoMonitorado> Atendimentos);

/// <summary>Orquestra somente leituras da fila atribuída no Chatwoot.</summary>
public sealed class MonitoramentoService
{
    // Vive enquanto a janela existir: sincronizações seguidas só releem conversas com atividade nova.
    private readonly CacheInteracoes _cache = new();
    private ConfiguracaoChatwoot? _configuracaoDoCache;

    public async Task<ResultadoMonitoramento> SincronizarAsync(CancellationToken cancellationToken)
    {
        var configuracao = CarregadorConfiguracaoChatwoot.Carregar();
        if (configuracao != _configuracaoDoCache)
        {
            // Outra conta, chave ou caixa: nada do cache anterior vale.
            _cache.Limpar();
            _configuracaoDoCache = configuracao;
        }
        using var chatwoot = new ChatwootSyncService(configuracao);
        var atendimentos = await chatwoot.SincronizarAsync(_cache, cancellationToken);
        return new ResultadoMonitoramento(atendimentos);
    }
}
