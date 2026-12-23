using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Infraestrutura.Terminal;

/// <summary>Placa física por onde a máquina sai para a rede local (ignora Docker e VPN).</summary>
public sealed record RotaPadrao(string Interface, IPAddress Gateway)
{
    public bool EhWifi => Directory.Exists($"/sys/class/net/{Interface}/wireless");

    public static RotaPadrao? Ler()
    {
        // colunas: Iface Destination Gateway Flags RefCnt Use Metric Mask ...
        return File.ReadAllLines("/proc/net/route").Skip(1)
            .Select(l => l.Split('\t', StringSplitOptions.TrimEntries))
            .Where(c => c.Length > 7 && c[1] == "00000000" && c[7] == "00000000")
            .OrderByDescending(c => Directory.Exists($"/sys/class/net/{c[0]}/device"))
            .ThenBy(c => int.Parse(c[6], CultureInfo.InvariantCulture))
            .Select(c => new RotaPadrao(c[0], new IPAddress(Convert.ToUInt32(c[2], 16))))
            .FirstOrDefault();
    }

    public NetworkInterface? ObterInterface() =>
        NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == Interface);

    public IPAddress? ObterIpv4() => ObterEndereco()?.Address;

    public int ObterPrefixo() => ObterEndereco()?.PrefixLength ?? 24;

    private UnicastIPAddressInformation? ObterEndereco() =>
        ObterInterface()?.GetIPProperties().UnicastAddresses
            .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
}
