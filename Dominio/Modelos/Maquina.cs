namespace Dominio.Modelos;

public class Maquina
{
    public string Hostname { get; private set; }

    public Maquina(string hostname)
    {
        this.Hostname = hostname;
    }
}