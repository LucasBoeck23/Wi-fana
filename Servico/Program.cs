using Dominio.Infraestrutura.Persistencia;
using Dominio.Infraestrutura.Terminal;
using Dominio.Modelos;
using Infraestrutura.Persistencia;
using Infraestrutura.Terminal;
using Infraestrutura.Worker;

var builder = WebApplication.CreateBuilder(args);

// WIFANA_DB_PATH aponta para o banco único antigo; os bancos por rede ficam em "redes/", ao lado dele
var bancoAntigo = Path.GetFullPath(Environment.GetEnvironmentVariable("WIFANA_DB_PATH")
    ?? Path.Combine(AppContext.BaseDirectory, "wifana.db"));
var nomeNaRede = Environment.GetEnvironmentVariable("WIFANA_NOME") ?? "wifana";

var repositorio = new MedicaoRepositorioSqlite(Path.Combine(Path.GetDirectoryName(bancoAntigo)!, "redes"));
repositorio.ImportarBancoUnico(bancoAntigo);

builder.Services.AddSingleton<ITerminal, Terminal>();
builder.Services.AddSingleton<IContadorAparelhos, ContadorAparelhos>();
builder.Services.AddSingleton<IMedicaoRepositorio>(repositorio);
builder.Services.AddSingleton<ContextoRede>();
builder.Services.AddHostedService<MonitoramentoWorker>();
builder.Services.AddHostedService(sp =>
    new AnuncioMdnsWorker(nomeNaRede, sp.GetRequiredService<ILogger<AnuncioMdnsWorker>>()));

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // o navegador sempre confere a versão, então uma atualização aparece sem limpar o cache
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache"
});

app.MapGet("/api/status", async (IMedicaoRepositorio repo, ContextoRede contexto) => Results.Json(new
{
    redeAtual = contexto.Atual?.Ssid,
    redes     = await repo.ListarRedesAsync()
}));

app.MapGet("/api/medicoes", async (
    IMedicaoRepositorio repo,
    string rede,
    DateTimeOffset de,
    DateTimeOffset ate,
    int fusoMinutos = 0) =>
{
    if (ate <= de) return Results.BadRequest("O fim do período precisa ser depois do início.");
    if (Math.Abs(fusoMinutos) > 14 * 60) return Results.BadRequest("Fuso inválido.");

    var fuso  = TimeSpan.FromMinutes(fusoMinutos);
    var passo = ResolucaoGrafico.PassoPara(ate - de);

    // começa no início de um intervalo cheio, senão o primeiro ponto teria menos medições
    var fusoSeg   = (long)fuso.TotalSeconds;
    var inicio    = (de.ToUnixTimeSeconds() + fusoSeg) / passo * passo - fusoSeg;
    var inicioUtc = DateTimeOffset.FromUnixTimeSeconds(inicio).UtcDateTime;

    var pontos = await repo.BuscarAgregadoAsync(rede, inicioUtc, ate.UtcDateTime, passo, fuso);
    var ultimo = pontos.LastOrDefault();

    return Results.Json(new
    {
        rede,
        inicio,
        fim = ate.ToUnixTimeSeconds(),
        passoSegundos = passo,
        qualidade = ultimo is null
            ? null
            : QualidadeRede.Avaliar(ultimo.Ping, ultimo.Jitter, ultimo.Perda, ultimo.Rssi).ToString(),
        roteador = ultimo is null ? null : AvaliacaoRoteador.Avaliar(ultimo.PingGateway, ultimo.PerdaGateway)?.ToString(),
        pontos
    });
});

await app.RunAsync();
