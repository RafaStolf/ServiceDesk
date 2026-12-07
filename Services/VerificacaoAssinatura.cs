using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace ServiceDesk.Services;

/// <summary>
/// Confere a assinatura Authenticode dos arquivos de uma atualização antes da troca.
/// O SHA-256 da release protege contra download corrompido; a assinatura protege contra
/// um pacote publicado por outra pessoa, porque só o publicador tem a chave privada.
/// </summary>
internal static class VerificacaoAssinatura
{
    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int CertEUntrustedRoot = unchecked((int)0x800B0109);
    private const int CertEChaining = unchecked((int)0x800B010A);

    internal enum Situacao { SemAssinatura, Valida, Invalida }

    /// <summary>
    /// Certificado (SHA-256) que assinou a versão em uso, ou null se ela não for assinada
    /// (desenvolvimento ou anterior à assinatura). Uma assinatura presente mas recusada pelo Windows
    /// interrompe a atualização em vez de desligar as verificações.
    /// </summary>
    public static string? PublicadorAtual(string executavelAtual)
    {
        if (!OperatingSystem.IsWindows()) return null;
        return Verificar(executavelAtual) switch
        {
            Situacao.SemAssinatura => null,
            Situacao.Valida => Certificado(executavelAtual)
                ?? throw new InvalidOperationException("Não foi possível ler o certificado desta versão do ServiceDesk. Reinstale pelo instalador oficial."),
            _ => throw new InvalidOperationException("O Windows recusou a assinatura desta versão do ServiceDesk. Reinstale pelo instalador oficial antes de atualizar.")
        };
    }

    /// <summary>Exige que cada arquivo novo esteja assinado, íntegro e pelo certificado informado.</summary>
    public static void ExigirMesmoPublicador(string certificadoEsperado, params string[] arquivosNovos)
    {
        foreach (var arquivo in arquivosNovos)
        {
            if (Verificar(arquivo) != Situacao.Valida || Certificado(arquivo) is not { } obtido || !MesmoCertificado(obtido, certificadoEsperado))
                throw new InvalidOperationException(
                    $"A atualização não foi instalada: {Path.GetFileName(arquivo)} não está assinado pelo mesmo publicador desta versão.");
        }
    }

    /// <summary>
    /// Autentica a lista SHA256SUMS.txt com a assinatura CMS destacada publicada na release.
    /// Como a lista traz o hash do ZIP, isso cobre todos os arquivos do pacote, inclusive o runtime.
    /// </summary>
    public static void ExigirListaAssinada(byte[] lista, byte[] assinatura, string certificadoEsperado)
    {
        var cms = new SignedCms(new ContentInfo(lista), detached: true);
        try
        {
            cms.Decode(assinatura);
            cms.CheckSignature(verifySignatureOnly: true);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("A atualização não foi instalada: a lista de verificação não tem assinatura válida.");
        }
        if (cms.SignerInfos.Count != 1 || cms.SignerInfos[0].Certificate is not { } certificado
            || !MesmoCertificado(certificado.GetCertHashString(HashAlgorithmName.SHA256), certificadoEsperado))
            throw new InvalidOperationException("A atualização não foi instalada: a lista de verificação não foi assinada pelo publicador desta versão.");
    }

    private static bool MesmoCertificado(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Convert.FromHexString(a), Convert.FromHexString(b));

    /// <summary>
    /// Integridade da assinatura. Um certificado próprio, sem raiz confiável no computador, ainda é aceito aqui:
    /// o Windows só chega a avaliar a cadeia depois de conferir o hash do arquivo, e o publicador é fixado pelo certificado.
    /// </summary>
    internal static Situacao Verificar(string arquivo)
    {
        var caminho = Marshal.StringToHGlobalUni(Path.GetFullPath(arquivo));
        var infoArquivo = new WintrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WintrustFileInfo>(), pcwszFilePath = caminho };
        var ponteiroArquivo = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustFileInfo>());
        var dados = new WintrustData
        {
            cbStruct = (uint)Marshal.SizeOf<WintrustData>(),
            dwUIChoice = 2,                 // WTD_UI_NONE
            fdwRevocationChecks = 0,        // WTD_REVOKE_NONE
            dwUnionChoice = 1,              // WTD_CHOICE_FILE
            dwStateAction = 0,              // WTD_STATEACTION_IGNORE
            dwProvFlags = 0x1000            // WTD_CACHE_ONLY_URL_RETRIEVAL: sem rede durante a verificação
        };
        var ponteiroDados = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustData>());
        try
        {
            Marshal.StructureToPtr(infoArquivo, ponteiroArquivo, false);
            dados.pFile = ponteiroArquivo;
            Marshal.StructureToPtr(dados, ponteiroDados, false);
            var acao = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var resultado = WinVerifyTrust(new IntPtr(-1), ref acao, ponteiroDados);
            return resultado switch
            {
                0 or CertEUntrustedRoot or CertEChaining => Situacao.Valida,
                TrustENoSignature => Situacao.SemAssinatura,
                _ => Situacao.Invalida
            };
        }
        finally
        {
            Marshal.FreeHGlobal(ponteiroDados);
            Marshal.FreeHGlobal(ponteiroArquivo);
            Marshal.FreeHGlobal(caminho);
        }
    }

    private static string? Certificado(string arquivo)
    {
        try
        {
#pragma warning disable CA1416 // Chamado somente após OperatingSystem.IsWindows().
            using var certificado = new X509Certificate2(X509Certificate.CreateFromSignedFile(arquivo));
#pragma warning restore CA1416
            return certificado.GetCertHashString(HashAlgorithmName.SHA256);
        }
        catch (CryptographicException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr janela, ref Guid acao, IntPtr dados);
}
