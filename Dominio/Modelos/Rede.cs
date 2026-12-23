namespace Dominio.Modelos;

public class Rede
{
    public string Ssid { get; private set; }

    public Rede(string ssid)
    {
        Ssid = ssid;
    }
}