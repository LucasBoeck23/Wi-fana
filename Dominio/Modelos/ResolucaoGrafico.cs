namespace Dominio.Modelos;

/// <summary>
/// Define de quanto em quanto tempo o gráfico tem um ponto. O passo cresce junto com o
/// período escolhido e é sempre um intervalo "redondo" (1 min, 2 min, 10 min...).
/// </summary>
public static class ResolucaoGrafico
{
    private const int MaximoDePontos = 48;

    private static readonly int[] PassosEmSegundos =
    [
        10, 15, 30,
        60, 2 * 60, 5 * 60, 10 * 60, 15 * 60, 30 * 60,
        3600, 2 * 3600, 4 * 3600, 6 * 3600, 12 * 3600,
        86400, 2 * 86400, 7 * 86400
    ];

    public static int PassoPara(TimeSpan periodo)
    {
        foreach (var passo in PassosEmSegundos)
            if (periodo.TotalSeconds / passo <= MaximoDePontos)
                return passo;

        // períodos muito longos: múltiplos inteiros de uma semana
        const int semana = 7 * 86400;
        return semana * (int)Math.Ceiling(periodo.TotalSeconds / MaximoDePontos / semana);
    }
}
