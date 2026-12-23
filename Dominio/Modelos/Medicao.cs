namespace Dominio.Modelos;

public class Medicao
{
    public DateTime TimestampUtc { get; private set; }
    public string   Hostname     { get; private set; }
    public string   Rede         { get; private set; }

    public int   Ttl          { get; private set; }
    public int   PingMs       { get; private set; }
    public float PerdaPacote  { get; private set; }
    public float BandaMbps    { get; private set; }

    public int   PingGateway  { get; private set; }
    public int   Rssi         { get; private set; }
    public int   Ruido        { get; private set; }
    public int   LinkRate     { get; private set; }
    public float Frequencia   { get; private set; }
    public int   TxPower      { get; private set; }

    public float PerdaGateway { get; private set; }
    public int?  Aparelhos    { get; private set; }

    public Medicao(
        DateTime timestampUtc, string hostname, string rede,
        int ttl, int pingMs, float perdaPacote, float bandaMbps,
        int pingGateway, int rssi, int ruido, int linkRate, float frequencia, int txPower,
        float perdaGateway, int? aparelhos)
    {
        TimestampUtc = timestampUtc;
        Hostname     = hostname;
        Rede         = rede;
        Ttl          = ttl;
        PingMs       = pingMs;
        PerdaPacote  = perdaPacote;
        BandaMbps    = bandaMbps;
        PingGateway  = pingGateway;
        Rssi         = rssi;
        Ruido        = ruido;
        LinkRate     = linkRate;
        Frequencia   = frequencia;
        TxPower      = txPower;
        PerdaGateway = perdaGateway;
        Aparelhos    = aparelhos;
    }

    public static Medicao DaConexao(Conexao c, int? aparelhos) =>
        new(DateTime.UtcNow,
            c.Maquina.Hostname, c.Rede.Ssid,
            c.Ttl, c.Ping, c.PerdaPacote, c.LarguraBanda,
            c.PingGateway, c.Rssi, c.Ruido, c.LinkRate, c.Frequencia, c.TxPower,
            c.PerdaGateway, aparelhos);
}
