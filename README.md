# Wi-fana

Monitoramento de rede Wi-Fi com dashboard web para análise de qualidade de rede.

## Ideia do produto

Serviço local de monitoramento de rede em C# que coleta dados sobre a conexão Wi-Fi da máquina — ping, jitter, perda de pacote, TTL e largura de banda — e os exibe em um dashboard web com gráficos históricos.

Levanta dados de picos e quedas de consumo, consumo médio e necessidade de trocas ou melhorias de rede.

## Tecnologias

- C# / .NET 10
- SQLite (persistência local, um banco por rede)
- mDNS (publica `wifana.local` na rede local)
- HTML + Chart.js + Anime.js + flatpickr (dashboard web, em `Servico/wwwroot`, sem depender de CDN)
- Docker

## Arquitetura

- **Dominio** — regras de negócio e interfaces
- **Infraestrutura** — acesso ao banco, terminal da máquina e coleta de métricas
- **Servico** — host da aplicação, worker de coleta e endpoints HTTP

## Regras técnicas

- DDD
- Arquitetura em cebola
- Inversão de dependência
- Injeção de dependência

## Como rodar

```bash
docker compose up -d --build
```

O Docker compila o projeto; não precisa do .NET instalado. Funciona em PC e em Raspberry Pi com sistema de 64 bits.

No Raspberry Pi, copie a pasta do projeto e rode o mesmo comando. Os containers voltam sozinhos quando ele reinicia, e `wifana.local` é anunciado pelo próprio serviço, qualquer que seja o hostname do Pi. A porta 80 precisa estar livre.

Dashboard disponível em `http://localhost:8080` e, para os outros aparelhos da mesma rede, em `http://wifana.local`.

O próprio serviço anuncia o nome na rede; não é preciso mudar o hostname da máquina nem instalar nada nos clientes. Se o nome não abrir em algum aparelho (Android antigo, rede de convidados ou roteador que bloqueia multicast), use o IP da máquina (`hostname -I`). Redes com isolamento de clientes bloqueiam também o acesso por IP.

| Variável | Padrão | Uso |
|---|---|---|
| `WIFANA_NOME` | `wifana` | Nome publicado: `<nome>.local` |
| `WIFANA_DB_PATH` | `wifana.db` ao lado do executável | Caminho do banco único antigo; os bancos por rede ficam em `redes/`, no mesmo diretório |

### Dados do roteador

- **Aparelhos na rede**: varredura ARP a cada minuto (inclui esta máquina, não conta o roteador). Celular em repouso pode ficar de fora.
- **Roteador** (Folgado, Lento, No limite): estimativa pela resposta e perda de ping do próprio roteador. Sinal Wi-Fi fraco também piora esse indicador; por cabo ele é mais confiável.

### Dados por rede

Cada SSID tem o seu arquivo SQLite em `redes/`, e nenhuma consulta cruza redes. Um `wifana.db` da versão antiga é separado automaticamente na primeira execução, e o original fica guardado como `wifana.db.migrado`.

### Intervalo dos gráficos

O espaçamento dos pontos acompanha o período, com no máximo 48 intervalos: 30 min → 1 min, 1 h → 2 min, 6 h → 10 min, 1 dia → 30 min, 1 semana → 4 h.

## Proibições

- Alto acoplamento de código
- Decisões de domínio fora do Dominio
- God classes e pastas/métodos "helpers"
