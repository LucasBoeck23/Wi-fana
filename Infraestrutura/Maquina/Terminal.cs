using System.Diagnostics;
using System.Text.RegularExpressions;
using Dominio.Infraestrutura.Terminal;
using Dominio.Modelos;

namespace Infraestrutura.Terminal;

public class Terminal : ITerminal
{
    private long?    _ultimoTotalBytes;
    private DateTime _ultimaMedicaoUtc;
    private string?  _origemUltimaMedicao;

    public Maquina ColetarInformacoesDaMaquina() => new(Environment.MachineName);

    public void MonitorarConexao(Conexao conexao)
    {
        var ping    = ExecutarPingNativo("8.8.8.8", tentativas: 5);
        var rota    = RotaPadrao.Ler();
        var pingGw  = rota is not null ? ExecutarPingNativo(rota.Gateway.ToString(), tentativas: 3) : new ResultadoPing(0, 0, 100f);
        var wifi    = ColetarDadosWifi();
        var banda   = CalcularBandaDeltaMbps(rota, conexao.Rede);

        conexao.AtualizarMetricas(
            ping.Ttl, ping.PingMedio, ping.PerdaPacote, banda,
            pingGw.PingMedio, pingGw.PerdaPacote,
            wifi.Rssi, wifi.Ruido, wifi.LinkRate, wifi.Frequencia, wifi.TxPower);
    }

    // ── ping nativo ──────────────────────────────────────────────────
    private static ResultadoPing ExecutarPingNativo(string host, int tentativas)
    {
        try
        {
            using var proc = new Process();
            proc.StartInfo = new ProcessStartInfo
            {
                FileName               = "ping",
                Arguments              = $"-c {tentativas} -W 1 {host}",
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                UseShellExecute        = false,
                CreateNoWindow         = true
            };
            proc.Start();
            string saida = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();

            return new ResultadoPing(
                ExtrairTtl(saida),
                ExtrairPingMedio(saida),
                ExtrairPerdaPacote(saida));
        }
        catch { return new ResultadoPing(0, 0, 100f); }
    }

    private static int   ExtrairTtl(string s)         { var m = Regex.Match(s, @"ttl=(\d+)", RegexOptions.IgnoreCase); return m.Success ? int.Parse(m.Groups[1].Value) : 0; }
    private static int   ExtrairPingMedio(string s)   { var m = Regex.Match(s, @"min/avg/max/[a-z]+ = [\d.]+/([\d.]+)/"); return m.Success ? Math.Max(1, (int)MathF.Round(float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))) : 0; } // 0 = sem resposta
    private static float ExtrairPerdaPacote(string s) { var m = Regex.Match(s, @"([\d.]+)% packet loss"); return m.Success ? float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 100f; }

    // ── dados Wi-Fi via iwconfig ─────────────────────────────────────
    private static DadosWifi ColetarDadosWifi()
    {
        try
        {
            using var proc = new Process();
            proc.StartInfo = new ProcessStartInfo
            {
                FileName               = "iwconfig",
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                UseShellExecute        = false,
                CreateNoWindow         = true
            };
            proc.Start();
            string saida = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();

            // Signal level=-70 dBm
            var rssiMatch  = Regex.Match(saida, @"Signal level=(-?\d+)");
            // Noise level não vem no iwconfig padrão, usa /proc/net/wireless
            var ruidoMatch = Regex.Match(saida, @"Noise level=(-?\d+)");
            // Bit Rate=234 Mb/s
            var rateMatch  = Regex.Match(saida, @"Bit Rate=(\d+)");
            // Frequency:5.765 GHz
            var freqMatch  = Regex.Match(saida, @"Frequency:([\d.]+)");
            // Tx-Power=30 dBm
            var txMatch    = Regex.Match(saida, @"Tx-Power=(\d+)");

            int rssi      = rssiMatch.Success  ? int.Parse(rssiMatch.Groups[1].Value)   : 0;
            int ruido     = ruidoMatch.Success ? int.Parse(ruidoMatch.Groups[1].Value)  : LerRuidoProcNet();
            int linkRate  = rateMatch.Success  ? int.Parse(rateMatch.Groups[1].Value)   : 0;
            float freq    = freqMatch.Success  ? float.Parse(freqMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0f;
            int txPower   = txMatch.Success    ? int.Parse(txMatch.Groups[1].Value)     : 0;

            return new DadosWifi(rssi, ruido, linkRate, freq, txPower);
        }
        catch { return new DadosWifi(0, 0, 0, 0f, 0); }
    }

    private static int LerRuidoProcNet()
    {
        try
        {
            // /proc/net/wireless: "wlp2s0: 0000   40.  -70.  -256"
            // colunas: interface, status, link, level, noise (-256 = placa não informa)
            foreach (var linha in File.ReadAllLines("/proc/net/wireless").Skip(2))
            {
                var parts = linha.Trim().Split(new[]{' ', '\t'}, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 5)
                {
                    var noiseStr = parts[4].TrimEnd('.');
                    if (int.TryParse(noiseStr, out int noise) && noise is < 0 and > -256)
                        return noise;
                }
            }
        }
        catch { }
        return 0;
    }

    // ── largura de banda ─────────────────────────────────────────────
    private float CalcularBandaDeltaMbps(RotaPadrao? rota, Rede rede)
    {
        var iface = rota?.ObterInterface();
        if (iface is null) return 0f;

        var stats      = iface.GetIPv4Statistics();
        long totalAtual = stats.BytesReceived + stats.BytesSent;
        DateTime agora  = DateTime.UtcNow;

        // trocou de rede ou de placa: os bytes anteriores não pertencem a esta rede
        var origem = $"{iface.Name}|{rede.Ssid}";
        if (_ultimoTotalBytes is null || _origemUltimaMedicao != origem)
        {
            _origemUltimaMedicao = origem;
            _ultimoTotalBytes = totalAtual;
            _ultimaMedicaoUtc = agora;
            return 0f;
        }

        double segundos  = (agora - _ultimaMedicaoUtc).TotalSeconds;
        long   delta     = totalAtual - _ultimoTotalBytes.Value;

        _ultimoTotalBytes = totalAtual;
        _ultimaMedicaoUtc = agora;

        if (segundos <= 0 || delta < 0) return 0f;
        return (float)((delta * 8.0) / segundos / 1_000_000.0);
    }

    public Rede? ProcurarRedeConectada()
    {
        var rota = RotaPadrao.Ler();
        if (rota is null) return null;
        if (!rota.EhWifi) return new Rede(rota.Interface);

        // Wi-Fi sem SSID é uma troca em andamento: ainda não há rede para medir
        var ssid = ObterSsidWifi(rota.Interface);
        return ssid is null ? null : new Rede(ssid);
    }

    private static string? ObterSsidWifi(string nomeInterface)
    {
        using var proc = new Process();
        proc.StartInfo = new ProcessStartInfo
        {
            FileName               = "iwgetid",
            ArgumentList           = { nomeInterface, "--raw" },
            RedirectStandardOutput = true,
            UseShellExecute        = false,
            CreateNoWindow         = true
        };
        proc.Start();
        string saida = proc.StandardOutput.ReadToEnd().TrimEnd('\n');
        proc.WaitForExit();
        return string.IsNullOrWhiteSpace(saida) ? null : saida;
    }

    private readonly record struct ResultadoPing(int Ttl, int PingMedio, float PerdaPacote);
    private readonly record struct DadosWifi(int Rssi, int Ruido, int LinkRate, float Frequencia, int TxPower);
}
