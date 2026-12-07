namespace ServiceDesk.Services;

/// <summary>Lê a configuração privada da instalação sem incorporá-la ao pacote nem ao código-fonte.</summary>
/// <remarks>
/// Segredos (hoje, a chave da API do Chatwoot) são gravados cifrados com a DPAPI do usuário em
/// <c>&lt;chave&gt;.dpapi</c>. Quem chama continua vendo a chave original: a cifragem é transparente.
/// Um valor em texto puro encontrado no perfil é migrado na primeira leitura.
/// </remarks>
public static class ConfiguracaoLocal
{
    internal const string SufixoProtegido = ".dpapi";
    internal static readonly IReadOnlySet<string> ChavesSecretas =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "chatwoot.api-access-token" };

    private static string ArquivoPerfil => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".servicedesk", "application.properties");

    public static IReadOnlyDictionary<string, string> CarregarPropriedades()
    {
        var arquivo = LocalizarArquivo()
            ?? throw new InvalidOperationException("Não localizei application.properties. Use %USERPROFILE%\\.servicedesk\\application.properties ou salve a configuração em Configurações → Chatwoot.");
        var bruto = LerArquivo(arquivo);
        var propriedades = Revelar(bruto, tolerante: false);
        if (string.Equals(arquivo, ArquivoPerfil, StringComparison.OrdinalIgnoreCase) && TemSegredoEmTextoPuro(bruto))
        {
            // Migração única: a próxima leitura já encontra o valor cifrado.
            try { Gravar(arquivo, propriedades); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
        }
        return propriedades;
    }

    public static void SalvarPropriedades(IReadOnlyDictionary<string, string> alteracoes)
    {
        var propriedades = LocalizarArquivo() is { } arquivoExistente
            ? Revelar(LerArquivo(arquivoExistente), tolerante: true)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (chave, valor) in alteracoes) propriedades[chave] = valor.Trim();

        var destino = ArquivoPerfil;
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        Gravar(destino, propriedades);
    }

    internal static Dictionary<string, string> LerArquivo(string arquivo) =>
        File.ReadLines(arquivo)
            .Select(linha => linha.Trim())
            .Where(linha => linha.Length > 0 && !linha.StartsWith('#'))
            .Select(linha => linha.Split('=', 2))
            .Where(partes => partes.Length == 2)
            .GroupBy(partes => partes[0].Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(grupo => grupo.Key, grupo => grupo.Last()[1].Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Devolve as propriedades com os segredos decifrados e sem as entradas <c>.dpapi</c>.</summary>
    internal static Dictionary<string, string> Revelar(IReadOnlyDictionary<string, string> bruto, bool tolerante)
    {
        var resultado = bruto.Where(item => !item.Key.EndsWith(SufixoProtegido, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var chave in ChavesSecretas)
        {
            // Um valor em texto puro editado à mão prevalece sobre o cifrado e será migrado.
            if (resultado.TryGetValue(chave, out var texto) && texto.Length > 0) continue;
            if (!bruto.TryGetValue(chave + SufixoProtegido, out var protegido) || protegido.Length == 0) continue;
            try { resultado[chave] = ProtecaoSegredo.Desproteger(protegido); }
            catch (Exception ex) when (tolerante && ex is InvalidOperationException or PlatformNotSupportedException) { resultado.Remove(chave); }
        }
        return resultado;
    }

    /// <summary>Grava atomicamente, cifrando os segredos quando a DPAPI está disponível.</summary>
    internal static void Gravar(string destino, IReadOnlyDictionary<string, string> propriedades)
    {
        var linhas = new List<string>();
        foreach (var (chave, valor) in propriedades.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (chave.EndsWith(SufixoProtegido, StringComparison.OrdinalIgnoreCase)) continue;
            if (ChavesSecretas.Contains(chave) && valor.Length > 0 && ProtecaoSegredo.Disponivel)
                linhas.Add($"{chave}{SufixoProtegido}={ProtecaoSegredo.Proteger(valor)}");
            else
                linhas.Add($"{chave}={valor}");
        }
        var temporario = destino + ".tmp";
        File.WriteAllLines(temporario, linhas);
        File.Move(temporario, destino, overwrite: true);
    }

    internal static bool TemSegredoEmTextoPuro(IReadOnlyDictionary<string, string> bruto) =>
        ProtecaoSegredo.Disponivel && ChavesSecretas.Any(chave => bruto.TryGetValue(chave, out var valor) && valor.Length > 0);

    private static string? LocalizarArquivo()
    {
        if (File.Exists(ArquivoPerfil)) return ArquivoPerfil;
#if DEBUG
        // Somente em desenvolvimento: procura config/application.properties acima da pasta do executável.
        var diretorio = new DirectoryInfo(AppContext.BaseDirectory);
        while (diretorio is not null)
        {
            var candidato = Path.Combine(diretorio.FullName, "config", "application.properties");
            if (File.Exists(candidato)) return candidato;
            diretorio = diretorio.Parent;
        }
#endif
        return null;
    }
}
