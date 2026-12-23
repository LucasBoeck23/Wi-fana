using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Infraestrutura.Terminal;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Infraestrutura.Worker;

/// <summary>
/// Publica "nome.local" na rede local via mDNS (RFC 6762), sempre com o IP da placa que está
/// na LAN. Assim o acesso não depende do hostname da máquina nem expõe IPs internos do Docker.
/// </summary>
public sealed class AnuncioMdnsWorker : BackgroundService
{
    private const int  Porta        = 5353;
    private const int  TtlSegundos  = 120;
    private const int  TipoA        = 1, TipoAaaa = 28, TipoNsec = 47, TipoQualquer = 255;
    private static readonly IPAddress Grupo = IPAddress.Parse("224.0.0.251");
    private static readonly TimeSpan  IntervaloVerificacao = TimeSpan.FromSeconds(5);

    private readonly string _host;
    private readonly byte[] _nomeCodificado;
    private readonly ILogger<AnuncioMdnsWorker> _logger;

    public AnuncioMdnsWorker(string nome, ILogger<AnuncioMdnsWorker> logger)
    {
        _host   = $"{nome}.local";
        _logger = logger;
        _nomeCodificado =
            [.. _host.Split('.').SelectMany(p => Encoding.UTF8.GetBytes(p).Prepend((byte)Encoding.UTF8.GetByteCount(p))), 0];
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (LerEndereco() is { } endereco) await AtenderAsync(endereco, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogWarning(ex, "Falha no anúncio mDNS; nova tentativa em instantes."); }

            try { await Task.Delay(IntervaloVerificacao, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Responde consultas enquanto a placa e o IP forem os mesmos.</summary>
    private async Task AtenderAsync(EnderecoLan endereco, CancellationToken cancellationToken)
    {
        using var socket = AbrirSocket(endereco);
        _logger.LogInformation("Anunciando http://{Host} → {Ip} ({Interface})", _host, endereco.Ip, endereco.Interface);

        using var fim = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var escuta = EscutarAsync(socket, endereco, fim.Token);
        try
        {
            var anuncio = MontarResposta(endereco.Ip, id: 0, legado: null);
            for (var ciclo = 0; !escuta.IsCompleted; ciclo++)
            {
                // anuncia ao entrar na rede e renova antes de o TTL vencer
                if (ciclo < 2 || ciclo % 12 == 0)
                    await socket.SendToAsync(anuncio, new IPEndPoint(Grupo, Porta), cancellationToken);

                await Task.Delay(IntervaloVerificacao, cancellationToken);
                if (LerEndereco() != endereco) return;
            }
            await escuta; // só chega aqui se a escuta falhou: propaga o erro
        }
        finally
        {
            await fim.CancelAsync();
            await escuta.ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    private async Task EscutarAsync(Socket socket, EnderecoLan endereco, CancellationToken cancellationToken)
    {
        var buffer = new byte[9000];
        while (true)
        {
            var recebido = await socket.ReceiveMessageFromAsync(
                buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), cancellationToken);

            // o socket também recebe multicast das bridges do Docker
            if (recebido.PacketInformation.Interface != endereco.Indice) continue;

            var pacote  = buffer.AsMemory(0, recebido.ReceivedBytes);
            var origem  = (IPEndPoint)recebido.RemoteEndPoint;
            var consulta = ProcurarConsulta(pacote.Span);
            if (consulta is null) continue;

            // porta diferente de 5353 = resolvedor DNS simples, que espera resposta direta
            var legado   = origem.Port != Porta;
            var resposta = legado
                ? MontarResposta(endereco.Ip, BinaryPrimitives.ReadUInt16BigEndian(pacote.Span), consulta.Value.Tipo)
                : MontarResposta(endereco.Ip, id: 0, legado: null);
            var destino  = legado || consulta.Value.RespostaDireta ? origem : new IPEndPoint(Grupo, Porta);

            try { await socket.SendToAsync(resposta, destino, cancellationToken); }
            catch (SocketException ex) { _logger.LogDebug(ex, "Resposta mDNS não enviada para {Destino}", destino); }
        }
    }

    private static Socket AbrirSocket(EnderecoLan endereco)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            // a porta 5353 é compartilhada com o avahi da máquina, quando existir
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, Porta));
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                new MulticastOption(Grupo, endereco.Indice));
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface,
                endereco.Ip.GetAddressBytes());
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            return socket;
        }
        catch { socket.Dispose(); throw; }
    }

    private static EnderecoLan? LerEndereco()
    {
        var rota = RotaPadrao.Ler();
        if (rota?.ObterIpv4() is not { } ip) return null;
        var indice = rota.ObterInterface()?.GetIPProperties().GetIPv4Properties()?.Index;
        return indice is null ? null : new EnderecoLan(rota.Interface, indice.Value, ip);
    }

    // ── mensagens DNS ────────────────────────────────────────────────

    private Consulta? ProcurarConsulta(ReadOnlySpan<byte> pacote)
    {
        if (pacote.Length < 12 || (pacote[2] & 0x80) != 0) return null; // curto demais ou é resposta

        int perguntas = BinaryPrimitives.ReadUInt16BigEndian(pacote[4..]);
        int posicao   = 12;
        for (var i = 0; i < perguntas; i++)
        {
            var nome = LerNome(pacote, ref posicao);
            if (nome is null || posicao + 4 > pacote.Length) return null;

            int tipo   = BinaryPrimitives.ReadUInt16BigEndian(pacote[posicao..]);
            int classe = BinaryPrimitives.ReadUInt16BigEndian(pacote[(posicao + 2)..]);
            posicao += 4;

            if (tipo is TipoA or TipoAaaa or TipoQualquer
                && nome.Equals(_host, StringComparison.OrdinalIgnoreCase))
                return new Consulta(tipo, RespostaDireta: (classe & 0x8000) != 0);
        }
        return null;
    }

    private static string? LerNome(ReadOnlySpan<byte> pacote, ref int posicao)
    {
        var partes = new List<string>();
        var cursor = posicao;
        var saltou = false;

        for (var saltos = 0; saltos < 32 && cursor < pacote.Length;)
        {
            int tamanho = pacote[cursor];
            if (tamanho == 0)
            {
                if (!saltou) posicao = cursor + 1;
                return string.Join('.', partes);
            }
            if ((tamanho & 0xC0) == 0xC0) // nome comprimido: aponta para outro trecho do pacote
            {
                if (cursor + 1 >= pacote.Length) return null;
                if (!saltou) posicao = cursor + 2;
                saltou = true;
                saltos++;
                cursor = ((tamanho & 0x3F) << 8) | pacote[cursor + 1];
                continue;
            }
            if (tamanho > 63 || cursor + 1 + tamanho > pacote.Length || partes.Count > 127) return null;
            partes.Add(Encoding.UTF8.GetString(pacote.Slice(cursor + 1, tamanho)));
            cursor += 1 + tamanho;
        }
        return null;
    }

    /// <param name="legado">Tipo perguntado por um resolvedor DNS simples; nulo em mDNS normal.</param>
    private byte[] MontarResposta(IPAddress ip, ushort id, int? legado)
    {
        var ehLegado = legado is not null;
        var classe   = ehLegado ? 0x0001 : 0x8001; // bit alto: substitui o que estiver em cache
        var ttl      = ehLegado ? 10 : TtlSegundos;
        var msg      = new List<byte>(128);

        void U16(int v) { msg.Add((byte)(v >> 8)); msg.Add((byte)v); }
        void Registro(int tipo, byte[] dados)
        {
            msg.AddRange(_nomeCodificado);
            U16(tipo); U16(classe); U16(0); U16(ttl); U16(dados.Length);
            msg.AddRange(dados);
        }

        var enderecoNaResposta = legado is not TipoAaaa;
        U16(id); U16(0x8400);
        U16(ehLegado ? 1 : 0);              // perguntas
        U16(enderecoNaResposta ? 1 : 0);    // respostas
        U16(0);
        U16(ehLegado ? 0 : 1);              // adicionais

        if (ehLegado) { msg.AddRange(_nomeCodificado); U16(legado!.Value); U16(1); }
        if (enderecoNaResposta) Registro(TipoA, ip.GetAddressBytes());

        // NSEC: "só existe registro A" — evita que o cliente fique esperando um IPv6
        if (!ehLegado) Registro(TipoNsec, [.. _nomeCodificado, 0, 1, 0x40]);

        return [.. msg];
    }

    private readonly record struct Consulta(int Tipo, bool RespostaDireta);
    private sealed record EnderecoLan(string Interface, int Indice, IPAddress Ip);
}
