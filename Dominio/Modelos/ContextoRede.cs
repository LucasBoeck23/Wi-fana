namespace Dominio.Modelos;

/// <summary>Rede em que a máquina está agora. Nula enquanto estiver desconectada.</summary>
public sealed class ContextoRede
{
    private volatile Rede? _atual;

    public Rede? Atual => _atual;

    /// <summary>Troca o contexto e informa se a rede realmente mudou.</summary>
    public bool Trocar(Rede? nova)
    {
        if (_atual?.Ssid == nova?.Ssid) return false;
        _atual = nova;
        return true;
    }
}
