using Dominio.Infraestrutura.Terminal;
using Dominio.Infraestrutura.Persistencia;
using Dominio.Modelos;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Infraestrutura.Worker;

public sealed class MonitoramentoWorker : BackgroundService
{
    private readonly ITerminal             _terminal;
    private readonly IMedicaoRepositorio   _repositorio;
    private readonly ContextoRede          _contexto;
    private readonly IContadorAparelhos    _contador;
    private readonly ILogger<MonitoramentoWorker> _logger;
    private readonly TimeSpan _intervalo = TimeSpan.FromSeconds(5);

    public MonitoramentoWorker(
        ITerminal terminal,
        IMedicaoRepositorio repositorio,
        ContextoRede contexto,
        IContadorAparelhos contador,
        ILogger<MonitoramentoWorker> logger)
    {
        _terminal    = terminal;
        _repositorio = repositorio;
        _contexto    = contexto;
        _contador    = contador;
        _logger      = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var maquina = _terminal.ColetarInformacoesDaMaquina();
        using var timer = new PeriodicTimer(_intervalo);

        try
        {
            do
            {
                // uma falha pontual (rede caindo no meio da troca) não pode encerrar o monitoramento
                try { await Task.Run(() => MedirAsync(maquina, stoppingToken), stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Falha na medição; nova tentativa no próximo ciclo.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("MonitoramentoWorker encerrado.");
        }
    }

    private async Task MedirAsync(Maquina maquina, CancellationToken cancellationToken)
    {
        var rede = AtualizarContexto();
        if (rede is null) return;

        var conexao = new Conexao(maquina, rede);
        _terminal.MonitorarConexao(conexao);
        var aparelhos = _contador.Contar(rede, cancellationToken);

        // a medição leva alguns segundos: se a rede mudou no meio, ela mistura as duas
        if (AtualizarContexto()?.Ssid != rede.Ssid)
        {
            _logger.LogInformation("Medição descartada: a rede mudou durante a coleta.");
            return;
        }

        var medicao = Medicao.DaConexao(conexao, aparelhos);
        await _repositorio.SalvarAsync(medicao, cancellationToken);

        _logger.LogInformation(
            "{Maquina} ({Rede}) | Ping: {Ping}ms | GW: {Gw}ms | Perda: {Perda:F1}% | RSSI: {Rssi} dBm | Aparelhos: {Aparelhos}",
            medicao.Hostname, medicao.Rede,
            medicao.PingMs, medicao.PingGateway,
            medicao.PerdaPacote, medicao.Rssi,
            medicao.Aparelhos);
    }

    private Rede? AtualizarContexto()
    {
        var anterior = _contexto.Atual?.Ssid ?? "(sem rede)";
        var atual    = _terminal.ProcurarRedeConectada();

        if (_contexto.Trocar(atual))
            _logger.LogInformation("Rede alterada: {Antiga} → {Nova}", anterior, atual?.Ssid ?? "(sem rede)");

        return atual;
    }
}
