namespace Dominio.Modelos;

public enum CargaRoteador { Folgado, Lento, NoLimite }

public static class AvaliacaoRoteador
{
    /// <summary>
    /// Estimativa pelo comportamento: um roteador sobrecarregado demora a responder ou
    /// descarta pings vindos da própria rede local. Um Wi-Fi fraco causa o mesmo efeito.
    /// </summary>
    public static CargaRoteador? Avaliar(double? pingGateway, double? perdaGateway)
    {
        if (pingGateway is null && perdaGateway is null) return null;
        if (pingGateway > 60 || perdaGateway > 10) return CargaRoteador.NoLimite;
        if (pingGateway > 20 || perdaGateway > 2)  return CargaRoteador.Lento;
        return CargaRoteador.Folgado;
    }
}
