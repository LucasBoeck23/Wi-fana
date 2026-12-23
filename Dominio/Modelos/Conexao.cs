namespace Dominio.Modelos;

public class Conexao
{
    public Maquina Maquina { get; private set; }
    public Rede Rede { get; private set; }

    // ping externo (8.8.8.8)
    public int Ttl { get; private set; }
    public int Ping { get; private set; }
    public float PerdaPacote { get; private set; }
    public float LarguraBanda { get; private set; }

    // ping gateway (roteador local)
    public int PingGateway { get; private set; }
    public float PerdaGateway { get; private set; }

    // sinal Wi-Fi
    public int Rssi { get; private set; }        // dBm  ex: -70
    public int Ruido { get; private set; }       // dBm  ex: -90
    public int LinkRate { get; private set; }    // Mbps negociado com o AP
    public float Frequencia { get; private set; } // GHz  ex: 5.765
    public int TxPower { get; private set; }     // dBm  ex: 30

    public Conexao(Maquina maquina, Rede rede)
    {
        Maquina = maquina;
        Rede    = rede;
    }

    public void AtualizarMetricas(
        int ttl, int ping, float perdaPacote, float larguraBanda,
        int pingGateway, float perdaGateway,
        int rssi, int ruido, int linkRate, float frequencia, int txPower)
    {
        Ttl          = ttl;
        Ping         = ping;
        PerdaPacote  = perdaPacote;
        LarguraBanda = larguraBanda;
        PingGateway  = pingGateway;
        PerdaGateway = perdaGateway;
        Rssi         = rssi;
        Ruido        = ruido;
        LinkRate     = linkRate;
        Frequencia   = frequencia;
        TxPower      = txPower;
    }
}
