using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dominio.Infraestrutura.Persistencia;
using Dominio.Modelos;
using Microsoft.Data.Sqlite;

namespace Infraestrutura.Persistencia;

/// <summary>Um arquivo SQLite por rede, dentro de um diretório.</summary>
public sealed class MedicaoRepositorioSqlite : IMedicaoRepositorio
{
    private const string Esquema = """
        CREATE TABLE IF NOT EXISTS rede (nome TEXT NOT NULL PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS medicoes (
            id           INTEGER PRIMARY KEY AUTOINCREMENT,
            timestamp    TEXT    NOT NULL,
            hostname     TEXT    NOT NULL,
            ttl          INTEGER NOT NULL,
            ping_ms      INTEGER NOT NULL,
            perda_pacote REAL    NOT NULL,
            banda_mbps   REAL    NOT NULL,
            ping_gateway INTEGER NOT NULL,
            rssi         INTEGER NOT NULL,
            ruido        INTEGER NOT NULL,
            link_rate    INTEGER NOT NULL,
            frequencia   REAL    NOT NULL,
            tx_power     INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_medicoes_timestamp ON medicoes (timestamp);
        INSERT OR IGNORE INTO rede (nome) VALUES ($rede);
        """;

    // acrescentadas depois da primeira versão por rede; nulas quando não há leitura
    private static readonly string[] ColunasDoRoteador =
        ["perda_gateway REAL", "aparelhos INTEGER"];

    private readonly string _diretorio;
    private readonly ConcurrentDictionary<string, string> _bancos = new(); // rede → connection string

    public MedicaoRepositorioSqlite(string diretorio)
    {
        _diretorio = diretorio;
        Directory.CreateDirectory(diretorio);

        foreach (var arquivo in Directory.EnumerateFiles(diretorio, "*.db"))
        {
            var conexaoTexto = ConexaoPara(arquivo);
            using var conexao = new SqliteConnection(conexaoTexto);
            conexao.Open();
            using var cmd = conexao.CreateCommand();
            cmd.CommandText = "SELECT nome FROM rede LIMIT 1";
            if (cmd.ExecuteScalar() is not string rede) continue;
            GarantirColunas(conexao, ColunasDoRoteador);
            _bancos[rede] = conexaoTexto;
        }
    }

    /// <summary>
    /// Separa o banco único antigo em um banco por rede. O original é preservado com a
    /// extensão .migrado. Pode ser repetido sem duplicar dados se for interrompido.
    /// </summary>
    public void ImportarBancoUnico(string caminhoAntigo)
    {
        if (!File.Exists(caminhoAntigo)) return;

        var antigo = ConexaoPara(caminhoAntigo);
        var redes  = new List<string>();
        using (var conexao = new SqliteConnection(antigo))
        {
            conexao.Open();
            GarantirColunas(conexao, new[] { "ping_gateway", "rssi", "ruido", "link_rate", "frequencia", "tx_power" }
                .Select(c => $"{c} NUMERIC NOT NULL DEFAULT 0"));
            using var cmd = conexao.CreateCommand();
            cmd.CommandText = "SELECT DISTINCT rede FROM medicoes";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) redes.Add(reader.GetString(0));
        }

        foreach (var rede in redes)
        {
            using var destino = new SqliteConnection(ObterOuCriarBanco(rede));
            destino.Open();

            using var anexar = destino.CreateCommand();
            anexar.CommandText = "ATTACH DATABASE $antigo AS antigo";
            anexar.Parameters.AddWithValue("$antigo", caminhoAntigo);
            anexar.ExecuteNonQuery();

            // a versão antiga gravava o RSSI, ou o -256 de "não informado", como ruído: não há leitura (0)
            using var copiar = destino.CreateCommand();
            copiar.CommandText = """
                INSERT OR IGNORE INTO medicoes
                    (id, timestamp, hostname, ttl, ping_ms, perda_pacote, banda_mbps,
                     ping_gateway, rssi, ruido, link_rate, frequencia, tx_power)
                SELECT id, timestamp, hostname, ttl, ping_ms, perda_pacote, banda_mbps,
                       ping_gateway, rssi, CASE WHEN ruido = rssi OR ruido <= -256 THEN 0 ELSE ruido END,
                       link_rate, frequencia, tx_power
                FROM antigo.medicoes WHERE rede = $rede
                """;
            copiar.Parameters.AddWithValue("$rede", rede);
            copiar.ExecuteNonQuery();

            using var soltar = destino.CreateCommand();
            soltar.CommandText = "DETACH DATABASE antigo";
            soltar.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        File.Move(caminhoAntigo, caminhoAntigo + ".migrado");
    }

    public async Task SalvarAsync(Medicao m, CancellationToken cancellationToken = default)
    {
        await using var conexao = new SqliteConnection(ObterOuCriarBanco(m.Rede));
        await conexao.OpenAsync(cancellationToken);
        await using var cmd = conexao.CreateCommand();
        cmd.CommandText = """
            INSERT INTO medicoes
                (timestamp, hostname, ttl, ping_ms, perda_pacote, banda_mbps,
                 ping_gateway, rssi, ruido, link_rate, frequencia, tx_power,
                 perda_gateway, aparelhos)
            VALUES
                ($timestamp, $hostname, $ttl, $ping_ms, $perda_pacote, $banda_mbps,
                 $ping_gateway, $rssi, $ruido, $link_rate, $frequencia, $tx_power,
                 $perda_gateway, $aparelhos)
            """;
        cmd.Parameters.AddWithValue("$timestamp",    m.TimestampUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$hostname",     m.Hostname);
        cmd.Parameters.AddWithValue("$ttl",          m.Ttl);
        cmd.Parameters.AddWithValue("$ping_ms",      m.PingMs);
        cmd.Parameters.AddWithValue("$perda_pacote", m.PerdaPacote);
        cmd.Parameters.AddWithValue("$banda_mbps",   m.BandaMbps);
        cmd.Parameters.AddWithValue("$ping_gateway", m.PingGateway);
        cmd.Parameters.AddWithValue("$rssi",         m.Rssi);
        cmd.Parameters.AddWithValue("$ruido",        m.Ruido);
        cmd.Parameters.AddWithValue("$link_rate",    m.LinkRate);
        cmd.Parameters.AddWithValue("$frequencia",   m.Frequencia);
        cmd.Parameters.AddWithValue("$tx_power",     m.TxPower);
        cmd.Parameters.AddWithValue("$perda_gateway", m.PerdaGateway);
        cmd.Parameters.AddWithValue("$aparelhos",    (object?)m.Aparelhos ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PontoAgregado>> BuscarAgregadoAsync(
        string rede, DateTime de, DateTime ate, int passoSegundos, TimeSpan deslocamentoFuso,
        CancellationToken cancellationToken = default)
    {
        // consultar uma rede desconhecida não cria banco
        if (!_bancos.TryGetValue(rede, out var banco)) return [];

        await using var conexao = new SqliteConnection(banco);
        await conexao.OpenAsync(cancellationToken);
        await using var cmd = conexao.CreateCommand();

        // Zero significa "sem leitura" (ex.: ping sem resposta): vira NULL e sai da média.
        // Jitter = variação entre medições consecutivas, por isso não depende do tamanho do passo.
        cmd.CommandText = """
            WITH amostras AS (
                SELECT *,
                       CAST(strftime('%s', timestamp) AS INTEGER) AS segundo,
                       NULLIF(ping_ms, 0) AS ping
                FROM medicoes
                WHERE timestamp >= $de AND timestamp <= $ate
            ),
            com_jitter AS (
                SELECT *, ABS(ping - LAG(ping) OVER (ORDER BY timestamp)) AS jitter
                FROM amostras
            )
            SELECT
                ((segundo + $fuso) / $passo) * $passo - $fuso AS inicio,
                AVG(ping), AVG(jitter), AVG(perda_pacote), AVG(NULLIF(ttl, 0)), AVG(banda_mbps),
                AVG(NULLIF(ping_gateway, 0)),
                AVG(NULLIF(rssi, 0)), AVG(NULLIF(ruido, 0)), AVG(NULLIF(link_rate, 0)),
                AVG(NULLIF(frequencia, 0)), AVG(NULLIF(tx_power, 0)),
                AVG(perda_gateway), AVG(aparelhos)
            FROM com_jitter
            GROUP BY inicio
            ORDER BY inicio
            """;
        cmd.Parameters.AddWithValue("$passo", passoSegundos);
        cmd.Parameters.AddWithValue("$fuso",  (long)deslocamentoFuso.TotalSeconds);
        cmd.Parameters.AddWithValue("$de",    de.ToString("O"));
        cmd.Parameters.AddWithValue("$ate",   ate.ToString("O"));

        var pontos = new List<PontoAgregado>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            double? Media(int coluna, int casas) =>
                reader.IsDBNull(coluna) ? null : Math.Round(reader.GetDouble(coluna), casas);

            pontos.Add(new PontoAgregado(
                reader.GetInt64(0),
                Media(1, 1), Media(2, 1), Media(3, 1) ?? 0, Media(4, 0), Media(5, 3) ?? 0,
                Media(6, 1), Media(7, 0), Media(8, 0), Media(9, 0), Media(10, 3), Media(11, 0),
                Media(12, 1), Media(13, 0)));
        }
        return pontos;
    }

    public async Task<IReadOnlyList<string>> ListarRedesAsync(CancellationToken cancellationToken = default)
    {
        var redes = new List<(string Nome, string Ultima)>();
        foreach (var (nome, banco) in _bancos)
        {
            await using var conexao = new SqliteConnection(banco);
            await conexao.OpenAsync(cancellationToken);
            await using var cmd = conexao.CreateCommand();
            cmd.CommandText = "SELECT MAX(timestamp) FROM medicoes";
            if (await cmd.ExecuteScalarAsync(cancellationToken) is string ultima) redes.Add((nome, ultima));
        }
        return redes.OrderByDescending(r => r.Ultima, StringComparer.Ordinal).Select(r => r.Nome).ToList();
    }

    private string ObterOuCriarBanco(string rede) => _bancos.GetOrAdd(rede, nome =>
    {
        // o hash garante um arquivo por SSID mesmo que os nomes fiquem iguais após a limpeza
        var legivel = Regex.Replace(nome, "[^A-Za-z0-9]+", "-").Trim('-');
        var hash    = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(nome)))[..10];
        var banco   = ConexaoPara(Path.Combine(_diretorio, $"{legivel}-{hash}.db"));

        using var conexao = new SqliteConnection(banco);
        conexao.Open();
        using var cmd = conexao.CreateCommand();
        cmd.CommandText = Esquema;
        cmd.Parameters.AddWithValue("$rede", nome);
        cmd.ExecuteNonQuery();
        GarantirColunas(conexao, ColunasDoRoteador);
        return banco;
    });

    private static void GarantirColunas(SqliteConnection conexao, IEnumerable<string> definicoes)
    {
        var existentes = new HashSet<string>();
        using (var info = conexao.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(medicoes)";
            using var reader = info.ExecuteReader();
            while (reader.Read()) existentes.Add(reader.GetString(1));
        }

        foreach (var definicao in definicoes)
        {
            if (existentes.Contains(definicao.Split(' ')[0])) continue;
            using var alter = conexao.CreateCommand();
            alter.CommandText = $"ALTER TABLE medicoes ADD COLUMN {definicao}";
            alter.ExecuteNonQuery();
        }
    }

    private static string ConexaoPara(string arquivo) =>
        new SqliteConnectionStringBuilder { DataSource = arquivo }.ToString();
}
