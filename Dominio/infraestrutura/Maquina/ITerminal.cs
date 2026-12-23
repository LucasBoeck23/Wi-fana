using Dominio.Modelos;

namespace Dominio.Infraestrutura.Terminal;

public interface ITerminal
{
    Maquina ColetarInformacoesDaMaquina();

    /// <summary>Rede conectada no momento, ou nulo se a máquina estiver sem rede.</summary>
    Rede? ProcurarRedeConectada();

    void MonitorarConexao(Conexao conexao);
}
