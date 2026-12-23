namespace Dominio.Modelos;

public enum NivelQualidade { Boa, Regular, Ruim }

public static class QualidadeRede
{
    /// <summary>O pior indicador define o nível. Indicador sem leitura não entra na conta.</summary>
    public static NivelQualidade Avaliar(double? ping, double? jitter, double perda, double? rssi)
    {
        if (ping is null || ping > 150 || jitter > 60 || perda > 5 || rssi < -80) return NivelQualidade.Ruim;
        if (ping > 60 || jitter > 25 || perda > 1 || rssi < -70)                  return NivelQualidade.Regular;
        return NivelQualidade.Boa;
    }
}
