using System.Net;
using System.Net.Sockets;

namespace Infraestrutura.Terminal;

/// <summary>
/// Conta os aparelhos da rede local pela tabela ARP: todo aparelho ligado precisa responder ARP,
/// mesmo os que bloqueiam ping. O custo é de um pacote mínimo por endereço.
/// </summary>
public static class VarreduraLan
{
    private const int PortaDescarte = 9;

    // o kernel leva até ~8 s para confirmar ou descartar um endereço que já conhecia
    private static readonly TimeSpan TempoDeResposta = TimeSpan.FromSeconds(10);

    /// <summary>Total de aparelhos, incluindo esta máquina e sem contar o roteador.</summary>
    public static async Task<int> ContarAsync(RotaPadrao rota, CancellationToken cancellationToken)
    {
        var ip = rota.ObterIpv4() ?? throw new InvalidOperationException("Placa sem endereço IPv4.");

        using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            foreach (var destino in EnderecosVizinhos(ip, rota.ObterPrefixo()))
            {
                try { await socket.SendToAsync(new byte[1], new IPEndPoint(destino, PortaDescarte), cancellationToken); }
                catch (SocketException) { } // endereço sem dono: é o resultado esperado para a maioria
                await Task.Delay(5, cancellationToken);
            }
        }

        await Task.Delay(TempoDeResposta, cancellationToken);

        // colunas: IP, tipo, flags (0x2 = respondeu), MAC, máscara, placa
        var gateway = rota.Gateway.ToString();
        var vizinhos = File.ReadAllLines("/proc/net/arp").Skip(1)
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(c => c.Length >= 6 && c[5] == rota.Interface && c[0] != gateway
                     && (Convert.ToInt32(c[2], 16) & 0x2) != 0)
            .Select(c => c[3])
            .Distinct()
            .Count();
        return vizinhos + 1;
    }

    // em redes maiores que /24 olha só o bloco de 254 endereços desta máquina
    private static IEnumerable<IPAddress> EnderecosVizinhos(IPAddress ip, int prefixo)
    {
        var bytes   = ip.GetAddressBytes();
        var proprio = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
        var tamanho = 1u << (32 - Math.Clamp(prefixo, 24, 30));
        var rede    = proprio & ~(tamanho - 1);

        for (var i = 1u; i < tamanho - 1; i++)
        {
            var e = rede + i;
            if (e != proprio) yield return new IPAddress([(byte)(e >> 24), (byte)(e >> 16), (byte)(e >> 8), (byte)e]);
        }
    }
}
