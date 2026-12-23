using System.Diagnostics;
using Dominio.Infraestrutura.Terminal;
using Dominio.Modelos;
using Microsoft.Extensions.Logging;

namespace Infraestrutura.Terminal;

/// <summary>Varre a rede uma vez por minuto, em paralelo, sem atrasar as medições (a varredura leva ~10 s).</summary>
public sealed class ContadorAparelhos(ILogger<ContadorAparelhos> logger) : IContadorAparelhos
{
    private static readonly TimeSpan Intervalo = TimeSpan.FromSeconds(60);

    private readonly Stopwatch _relogio = Stopwatch.StartNew();
    private string?    _origem;
    private Task<int>? _varredura;
    private int?       _aparelhos;
    private TimeSpan   _proxima;

    public int? Contar(Rede rede, CancellationToken cancellationToken = default)
    {
        var rota = RotaPadrao.Ler();
        if (rota is null) return null;

        var origem = $"{rede.Ssid}|{rota.Interface}|{rota.Gateway}";
        if (_origem != origem)
        {
            // rede nova: a contagem da anterior não vale
            _origem = origem;
            (_varredura, _aparelhos, _proxima) = (null, null, TimeSpan.Zero);
        }

        if (_varredura is { IsCompleted: true } pronta)
        {
            _aparelhos = pronta.IsCompletedSuccessfully ? pronta.Result : null;
            if (_aparelhos is null) logger.LogWarning(pronta.Exception, "Falha ao contar os aparelhos da rede.");
            _varredura = null;
        }

        if (_varredura is null && _relogio.Elapsed >= _proxima)
        {
            _proxima   = _relogio.Elapsed + Intervalo;
            _varredura = VarreduraLan.ContarAsync(rota, cancellationToken);
        }

        return _aparelhos;
    }
}
