using System.Runtime.InteropServices;
using System.Text;

namespace ServiceDesk.Services;

/// <summary>
/// Cifra segredos locais com a DPAPI do Windows, no escopo do usuário atual.
/// Só o mesmo usuário, no mesmo computador, consegue decifrar o valor gravado.
/// </summary>
internal static class ProtecaoSegredo
{
    // Entropia fixa: impede que outro aplicativo do mesmo usuário decifre o valor por engano com a DPAPI padrão.
    private static readonly byte[] Entropia = Encoding.UTF8.GetBytes("ServiceDesk.application.properties.v1");
    private const int CryptprotectUiForbidden = 0x1;

    public static bool Disponivel => OperatingSystem.IsWindows();

    public static string Proteger(string texto)
    {
        if (!Disponivel) throw new PlatformNotSupportedException("A proteção de segredos exige Windows.");
        return Convert.ToBase64String(Executar(Encoding.UTF8.GetBytes(texto), proteger: true));
    }

    public static string Desproteger(string base64)
    {
        if (!Disponivel) throw new PlatformNotSupportedException("A proteção de segredos exige Windows.");
        byte[] dados;
        try { dados = Convert.FromBase64String(base64); }
        catch (FormatException) { throw new InvalidOperationException("A chave da API salva está corrompida. Informe-a novamente em Configurações → Chatwoot."); }
        return Encoding.UTF8.GetString(Executar(dados, proteger: false));
    }

    private static byte[] Executar(byte[] entrada, bool proteger)
    {
        var dadosEntrada = Alocar(entrada);
        var entropia = Alocar(Entropia);
        var saida = new DataBlob();
        try
        {
            var ok = proteger
                ? CryptProtectData(ref dadosEntrada, null, ref entropia, IntPtr.Zero, IntPtr.Zero, CryptprotectUiForbidden, ref saida)
                : CryptUnprotectData(ref dadosEntrada, IntPtr.Zero, ref entropia, IntPtr.Zero, IntPtr.Zero, CryptprotectUiForbidden, ref saida);
            if (!ok)
                throw new InvalidOperationException(proteger
                    ? "O Windows não conseguiu proteger a chave da API."
                    : "Não foi possível ler a chave da API salva (outro usuário ou computador). Informe-a novamente em Configurações → Chatwoot.");
            var resultado = new byte[saida.Tamanho];
            Marshal.Copy(saida.Dados, resultado, 0, saida.Tamanho);
            return resultado;
        }
        finally
        {
            Liberar(dadosEntrada);
            Liberar(entropia);
            if (saida.Dados != IntPtr.Zero) LocalFree(saida.Dados);
        }
    }

    private static DataBlob Alocar(byte[] dados)
    {
        var ponteiro = Marshal.AllocHGlobal(Math.Max(1, dados.Length));
        Marshal.Copy(dados, 0, ponteiro, dados.Length);
        return new DataBlob { Tamanho = dados.Length, Dados = ponteiro };
    }

    private static void Liberar(DataBlob blob)
    {
        if (blob.Dados == IntPtr.Zero) return;
        // Zera o texto claro antes de devolver a memória.
        Marshal.Copy(new byte[blob.Tamanho], 0, blob.Dados, blob.Tamanho);
        Marshal.FreeHGlobal(blob.Dados);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Tamanho;
        public IntPtr Dados;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob entrada, string? descricao, ref DataBlob entropia,
        IntPtr reservado, IntPtr prompt, int flags, ref DataBlob saida);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob entrada, IntPtr descricao, ref DataBlob entropia,
        IntPtr reservado, IntPtr prompt, int flags, ref DataBlob saida);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memoria);
}
