using Dominio.Modelos;

namespace Dominio.Infraestrutura.Terminal;

public interface IContadorAparelhos
{
    /// <summary>Última contagem de aparelhos na rede, ou nulo se ainda não houver uma.</summary>
    int? Contar(Rede rede, CancellationToken cancellationToken = default);
}
