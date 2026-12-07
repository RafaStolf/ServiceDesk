using System.Collections.Concurrent;

namespace ServiceDesk.Services;

/// <summary>
/// Guarda, por conversa, as interações já calculadas a partir do histórico de mensagens.
/// Toda mensagem nova (pública, privada ou evento) atualiza <c>last_activity_at</c> no Chatwoot,
/// então uma conversa com a mesma atividade e o mesmo agente não precisa ser relida.
/// </summary>
internal sealed class CacheInteracoes
{
    internal readonly record struct Versao(DateTimeOffset? UltimaAtividade, long? AgenteAtribuido);

    // Rede de segurança para casos que não mudam last_activity_at (ex.: mensagem editada ou apagada).
    internal static readonly TimeSpan Validade = TimeSpan.FromMinutes(30);
    private readonly ConcurrentDictionary<long, (Versao Versao, ChatwootSyncService.InteracoesDaConversa Interacoes, DateTimeOffset GuardadoEm)> _itens = new();
    private readonly Func<DateTimeOffset> _agora;

    public CacheInteracoes(Func<DateTimeOffset>? agora = null) => _agora = agora ?? (() => DateTimeOffset.UtcNow);

    public int Quantidade => _itens.Count;

    public ChatwootSyncService.InteracoesDaConversa? Obter(long conversaId, Versao versao) =>
        // Sem last_activity_at não há como saber se mudou: sempre relê.
        versao.UltimaAtividade is not null && _itens.TryGetValue(conversaId, out var item) && item.Versao == versao
            && _agora() - item.GuardadoEm < Validade
            ? item.Interacoes : null;

    public void Guardar(long conversaId, Versao versao, ChatwootSyncService.InteracoesDaConversa interacoes) =>
        _itens[conversaId] = (versao, interacoes, _agora());

    /// <summary>Descarta conversas que saíram da fila (resolvidas, transferidas).</summary>
    public void ManterSomente(IEnumerable<long> conversas)
    {
        var atuais = conversas.ToHashSet();
        foreach (var id in _itens.Keys)
            if (!atuais.Contains(id)) _itens.TryRemove(id, out _);
    }

    public void Limpar() => _itens.Clear();
}
