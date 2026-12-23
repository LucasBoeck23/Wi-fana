using Dominio.Modelos;

namespace Dominio.Infraestrutura.Persistencia;

/// <summary>Cada rede tem o seu próprio armazenamento; nenhuma consulta cruza redes.</summary>
public interface IMedicaoRepositorio
{
    Task SalvarAsync(Medicao medicao, CancellationToken cancellationToken = default);

    /// <param name="deslocamentoFuso">Fuso de quem consulta, para alinhar os pontos à hora local.</param>
    Task<IReadOnlyList<PontoAgregado>> BuscarAgregadoAsync(
        string rede, DateTime de, DateTime ate, int passoSegundos, TimeSpan deslocamentoFuso,
        CancellationToken cancellationToken = default);

    /// <summary>Redes já medidas, da mais recente para a mais antiga.</summary>
    Task<IReadOnlyList<string>> ListarRedesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Média das medições de um intervalo. Nulo significa "sem leitura", não zero.</summary>
public record PontoAgregado(
    long    InicioUnix,
    double? Ping,
    double? Jitter,
    double  Perda,
    double? Ttl,
    double  Banda,
    double? PingGateway,
    double? Rssi,
    double? Ruido,
    double? LinkRate,
    double? Frequencia,
    double? TxPower,
    double? PerdaGateway,
    double? Aparelhos);
