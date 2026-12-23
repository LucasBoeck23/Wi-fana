'use strict';

const $ = id => document.getElementById(id);
const semMovimento = matchMedia('(prefers-reduced-motion: reduce)').matches;

// ── o que cada gráfico mostra ───────────────────────────────────────
const METRICAS = [
  { titulo: 'Latência', unidade: 'ms', casas: 0, y: { beginAtZero: true, suggestedMax: 50 },
    series: [{ campo: 'ping', nome: 'Internet', cor: '#338ced' }, { campo: 'pingGateway', nome: 'Roteador', cor: '#e76624' }] },
  { titulo: 'Jitter', unidade: 'ms', casas: 1, y: { beginAtZero: true, suggestedMax: 20 },
    series: [{ campo: 'jitter', nome: 'Jitter', cor: '#00a888' }] },
  { titulo: 'Perda de pacotes', unidade: '%', casas: 1, tipo: 'bar', y: { beginAtZero: true, suggestedMax: 5, afterDataLimits: e => { e.max = Math.min(e.max, 100); } },
    series: [{ campo: 'perda', nome: 'Perda', cor: '#e24d8b' }] },
  { titulo: 'Aparelhos na rede', unidade: '', casas: 0, y: { beginAtZero: true, suggestedMax: 10 }, inteiro: true,
    series: [{ campo: 'aparelhos', nome: 'Aparelhos', cor: '#9887ef' }] },
  { titulo: 'Sinal Wi-Fi (RSSI)', unidade: 'dBm', casas: 0, y: { suggestedMin: -90, suggestedMax: -40 },
    series: [{ campo: 'rssi', nome: 'Sinal', cor: '#d28e05' }] },
  { titulo: 'Velocidade do link Wi-Fi', unidade: 'Mbps', casas: 0, y: { beginAtZero: true, suggestedMax: 100 },
    series: [{ campo: 'linkRate', nome: 'Link', cor: '#0aac23' }] }
];

// ── estado ──────────────────────────────────────────────────────────
const estado = {
  redeEscolhida: null,     // null = acompanha a rede em que a máquina está
  redeAtual: undefined,    // undefined = ainda não consultada; null = desconectada
  redeExibida: null,
  minutos: 30,
  de: null, ate: null,     // intervalo personalizado
  dados: null,             // { inicio, fim, passo, pontos } com os buracos preenchidos
  cursor: null,            // { chart, i }: ponto sob o mouse, só no gráfico apontado
  pedido: 0
};

// ── formatação ──────────────────────────────────────────────────────
const numero = (v, casas) => v == null ? '—' :
  v.toLocaleString('pt-BR', { maximumFractionDigits: casas, minimumFractionDigits: 0 });
const horaCurta = seg => new Date(seg * 1000).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' });
const diaCurto  = seg => new Date(seg * 1000).toLocaleDateString('pt-BR', { day: '2-digit', month: '2-digit' });
const horaComSegundos = seg => new Date(seg * 1000).toLocaleTimeString('pt-BR');

function duracao(seg) {
  if (seg < 60) return `${seg} s`;
  if (seg < 3600) return `${seg / 60} min`;
  if (seg < 86400) return `${seg / 3600} h`;
  return seg === 86400 ? '1 dia' : `${seg / 86400} dias`;
}

function rotuloIntervalo(seg, passo) {
  const hora = passo < 60 ? horaComSegundos : horaCurta;
  if (passo >= 86400) return passo === 86400 ? diaCurto(seg) : `${diaCurto(seg)} a ${diaCurto(seg + passo - 1)}`;
  return `${diaCurto(seg)}, ${hora(seg)} a ${hora(seg + passo)}`;
}

// ── eixo X: marcas em horários redondos, na quantidade que cabe ─────
const PASSOS_EIXO = [60, 120, 300, 600, 900, 1800, 3600, 7200, 10800, 14400, 21600, 43200, 86400, 172800, 604800, 1209600, 2592000];

function marcasDoEixo(escala) {
  const { min, max } = escala;
  const cabem = Math.max(2, Math.floor(escala.width / 48));
  const passo = PASSOS_EIXO.find(p => (max - min) / p <= cabem) ?? Math.ceil((max - min) / cabem / 86400) * 86400;
  const fuso = -new Date(max * 1000).getTimezoneOffset() * 60;
  const marcas = [];
  for (let t = Math.ceil((min + fuso) / passo) * passo - fuso; t <= max; t += passo) marcas.push({ value: t });
  escala.passoMarcas = passo;
  escala.ticks = marcas;
}

function rotuloDoEixo(valor) {
  const passo = this.passoMarcas;
  if (passo >= 86400) return diaCurto(valor);
  return horaCurta(valor) === '00:00' ? diaCurto(valor) : horaCurta(valor);
}

// ── linha guia, só no gráfico sob o mouse ──────────────────────────
const cruzeta = {
  id: 'cruzeta',
  afterDatasetsDraw(chart) {
    if (estado.cursor?.chart !== chart) return;
    const { i } = estado.cursor;
    if (!estado.dados?.pontos[i]) return;
    const { ctx, chartArea: a, scales: { x, y } } = chart;
    const px = x.getPixelForValue(chart.data.datasets[0].data[i].x);
    ctx.save();
    ctx.strokeStyle = '#a3adc2';
    ctx.lineWidth = 1;
    ctx.beginPath(); ctx.moveTo(px, a.top); ctx.lineTo(px, a.bottom); ctx.stroke();
    if (chart.config.type === 'line') for (const ds of chart.data.datasets) {
      const v = ds.data[i].y;
      if (v == null) continue;
      ctx.beginPath(); ctx.arc(px, y.getPixelForValue(v), 4.5, 0, Math.PI * 2);
      ctx.fillStyle = ds.borderColor; ctx.fill();
      ctx.strokeStyle = '#131722'; ctx.lineWidth = 2; ctx.stroke();
    }
    ctx.restore();
  }
};

function criarCartao(m) {
  const el = document.createElement('article');
  el.className = 'cartao';
  el.innerHTML = `
    <header><div><h3></h3><p class="media"></p></div><p class="agora"><span>—</span> <small></small></p></header>
    <div class="legenda" hidden></div>
    <div class="tela"><canvas role="img"></canvas><p class="vazio" hidden></p></div>`;
  el.querySelector('h3').textContent = m.titulo;
  el.querySelector('small').textContent = m.unidade;
  el.querySelector('canvas').setAttribute('aria-label', `${m.titulo} ao longo do período. Valores na tabela.`);
  if (m.series.length > 1) {
    const legenda = el.querySelector('.legenda');
    legenda.hidden = false;
    for (const s of m.series) {
      const item = document.createElement('span');
      item.style.setProperty('--cor', s.cor);
      item.textContent = s.nome;
      legenda.append(item);
    }
  }
  $('graficos').append(el);

  const isolado = c => {
    const d = c.dataset.data, i = c.dataIndex;
    return d[i]?.y != null && d[i - 1]?.y == null && d[i + 1]?.y == null;
  };
  const chart = new Chart(el.querySelector('canvas'), {
    type: m.tipo ?? 'line',
    data: { datasets: m.series.map((s, i) => ({
      data: [], clip: 6, borderColor: s.cor, backgroundColor: m.tipo === 'bar' ? s.cor : s.cor + '1a',
      ...(m.tipo === 'bar'
        ? { maxBarThickness: 18, minBarLength: 0, borderRadius: { topLeft: 4, topRight: 4 }, grouped: false }
        : { borderWidth: 2, borderJoinStyle: 'round', borderCapStyle: 'round', cubicInterpolationMode: 'monotone',
            fill: i === 0 ? 'start' : false, pointRadius: c => isolado(c) ? 4 : 0, pointBackgroundColor: s.cor, pointHitRadius: 0 })
    })) },
    options: {
      responsive: true, maintainAspectRatio: false, parsing: false, events: [],
      animation: { duration: semMovimento ? 0 : 700, easing: 'easeOutQuart' },
      plugins: { legend: { display: false }, tooltip: { enabled: false } },
      scales: {
        x: { type: 'linear', afterBuildTicks: marcasDoEixo, offset: false,
             grid: { display: false }, border: { color: '#38425a' },
             ticks: { color: '#a3adc2', font: { size: 11 }, maxRotation: 0, autoSkip: false, callback: rotuloDoEixo } },
        y: { ...m.y, border: { display: false }, grid: { color: '#222939' },
             ticks: { color: '#a3adc2', font: { size: 11 }, maxTicksLimit: 5, precision: m.inteiro ? 0 : undefined, callback: v => numero(v, 2) } }
      }
    },
    plugins: [cruzeta]
  });

  const tela = el.querySelector('.tela');
  const mover = e => apontar(e, chart, m);
  tela.addEventListener('pointermove', mover);
  tela.addEventListener('pointerdown', mover);
  tela.addEventListener('pointerleave', soltar);
  tela.addEventListener('pointercancel', soltar);
  return { m, el, chart, exibido: null };
}

const cartoes = METRICAS.map(criarCartao);

function apontar(e, chart, m) {
  const d = estado.dados;
  if (!d) return;
  const x = chart.scales.x.getValueForPixel(e.clientX - chart.canvas.getBoundingClientRect().left);
  const i = Math.min(d.pontos.length - 1, Math.max(0, Math.round((x - d.pontos[0].x) / d.passo)));
  if (estado.cursor?.chart !== chart || estado.cursor.i !== i) {
    const anterior = estado.cursor?.chart;
    estado.cursor = { chart, i };
    if (anterior && anterior !== chart) anterior.draw();
    chart.draw();
  }

  const p = d.pontos[i], dica = $('dica');
  const linha = (classe, texto) => { const n = document.createElement('div'); n.className = classe; n.textContent = texto; return n; };
  dica.replaceChildren(linha('hora', rotuloIntervalo(p.inicioUnix, d.passo)));
  for (const s of m.series) {
    const item = linha('item', ''), nome = document.createElement('span'), valor = document.createElement('strong');
    nome.className = 'chave'; nome.style.setProperty('--cor', s.cor); nome.textContent = s.nome;
    valor.textContent = p[s.campo] == null ? 'sem leitura' : `${numero(p[s.campo], m.casas)} ${m.unidade}`;
    item.append(nome, valor);
    dica.append(item);
  }
  dica.hidden = false;
  const { width, height } = dica.getBoundingClientRect();
  const esquerda = e.clientX + 16 + width > innerWidth ? e.clientX - width - 16 : e.clientX + 16;
  const cima = Math.min(e.clientY + 16, innerHeight - height - 8);
  dica.style.transform = `translate(${Math.max(8, esquerda)}px, ${cima}px)`;
}

function soltar() {
  const chart = estado.cursor?.chart;
  estado.cursor = null;
  $('dica').hidden = true;
  chart?.draw();
}

// ── desenho ─────────────────────────────────────────────────────────
function preencherBuracos(json) {
  // intervalos sem medição viram nulos: a linha se interrompe em vez de inventar uma reta
  const porInicio = new Map(json.pontos.map(p => [p.inicioUnix, p]));
  const pontos = [];
  for (let t = json.inicio; t <= json.fim; t += json.passoSegundos)
    pontos.push({ x: t, ...(porInicio.get(t) ?? { inicioUnix: t }) });
  return { inicio: json.inicio, fim: json.fim, passo: json.passoSegundos, pontos };
}

function animarNumero(cartao, valor) {
  const alvo = cartao.el.querySelector('.agora span');
  const anterior = cartao.exibido;
  cartao.exibido = valor;
  cartao.animacao?.pause();
  if (valor == null || anterior == null || semMovimento) { alvo.textContent = numero(valor, cartao.m.casas); return; }
  const n = { v: anterior };
  cartao.animacao = anime({ targets: n, v: valor, duration: 600, easing: 'easeOutCubic',
    update: () => { alvo.textContent = numero(n.v, cartao.m.casas); } });
}

function desenhar(json, animar) {
  const d = estado.dados = preencherBuracos(json);
  if (estado.cursor?.i >= d.pontos.length) soltar();

  for (const c of cartoes) {
    const { m, chart, el } = c;
    const eixo = chart.options.scales.x;
    // barras ocupam o intervalo todo, então a primeira e a última precisam de folga
    const folga = m.tipo === 'bar' ? d.passo / 2 : 0;
    eixo.min = d.inicio - folga;
    eixo.max = Math.max(d.fim, d.pontos.at(-1).x + folga);
    chart.data.datasets.forEach((ds, i) => {
      ds.data = d.pontos.map(p => ({ x: p.x, y: p[m.series[i].campo] ?? null }));
    });
    chart.update(animar ? undefined : 'none');

    const valores = json.pontos.map(p => p[m.series[0].campo]).filter(v => v != null);
    const vazio = el.querySelector('.vazio');
    vazio.hidden = valores.length > 0;
    vazio.textContent = json.pontos.length ? 'Sem leitura neste período' : 'Nenhuma medição desta rede neste período';
    const media = valores.reduce((a, b) => a + b, 0) / valores.length;
    const pior = ['rssi', 'linkRate'].includes(m.series[0].campo)
      ? ['mínimo', Math.min(...valores)] : ['pico', Math.max(...valores)];
    el.querySelector('.media').textContent = valores.length
      ? `Média ${numero(media, m.casas)}, ${pior[0]} ${numero(pior[1], m.casas)}` : '';
    animarNumero(c, json.pontos.at(-1)?.[m.series[0].campo] ?? null);
  }

  $('passo').textContent = `Um ponto a cada ${duracao(d.passo)}`;
  desenharResumo(json);
  if (!$('tabela').hidden) desenharTabela();
}

const CARGAS = { Folgado: 'Folgado', Lento: 'Lento', NoLimite: 'No limite' };
const VEREDITOS = { Boa: 'Rede boa', Regular: 'Rede regular', Ruim: 'Rede ruim' };

function desenharResumo(json) {
  const p = json.pontos.at(-1);
  $('resumo').dataset.nivel = json.qualidade ?? 'nenhum';
  $('selo').textContent = VEREDITOS[json.qualidade] ?? 'Aguardando medições';
  $('motivo').textContent = p
    ? (p.ping == null ? 'Sem resposta da internet' :
       `Ping de ${numero(p.ping, 0)} ms, perda de ${numero(p.perda, 1)}%` + (p.rssi != null ? `, sinal de ${numero(p.rssi, 0)} dBm` : ''))
    : '';
  $('infoSnr').textContent = p?.rssi != null && p?.ruido != null ? `${p.rssi - p.ruido} dB` : '—';
  $('infoFreq').textContent = p?.frequencia ? `${numero(p.frequencia, 3)} GHz` : '—';
  $('infoTx').textContent = p?.txPower != null ? `${p.txPower} dBm` : '—';
  $('infoRoteador').textContent = CARGAS[json.roteador] ?? '—';
  $('infoTtl').textContent = numero(p?.ttl, 0);

  // arcos acesos = força do sinal
  const acesos = p?.rssi == null ? 0 : p.rssi >= -60 ? 3 : p.rssi >= -72 ? 2 : 1;
  document.querySelectorAll('.arco').forEach((a, i) => a.classList.toggle('aceso', 3 - i <= acesos));
  pulsar(p?.ping);
}

// a onda sai do ponto e volta no ritmo da latência: rede lenta, onda lenta
let onda = null, ritmoOnda = null;
function pulsar(ping) {
  const ritmo = ping == null ? null : Math.round(Math.min(4500, 1200 + ping * 12) / 300) * 300;
  if (semMovimento || ritmo === ritmoOnda) return;
  ritmoOnda = ritmo;
  onda?.pause();
  document.querySelector('.onda').style.opacity = 0;
  onda = ritmo && anime({ targets: '.onda', r: [8, 78], opacity: [.7, 0], duration: ritmo, easing: 'easeOutSine', loop: true });
}

const COLUNAS = METRICAS.flatMap(m => m.series.map(s => ({
  campo: s.campo, casas: m.casas, titulo: (m.series.length > 1 ? `${m.titulo}: ${s.nome.toLowerCase()}` : m.titulo) + (m.unidade && ` (${m.unidade})`) })));

function desenharTabela() {
  const linha = (tag, valores) => {
    const tr = document.createElement('tr');
    for (const v of valores) { const c = document.createElement(tag); c.textContent = v; tr.append(c); }
    return tr;
  };
  const d = estado.dados;
  if (!d) return;
  $('tabela').querySelector('thead').replaceChildren(linha('th', ['Intervalo', ...COLUNAS.map(c => c.titulo)]));
  $('tabela').querySelector('tbody').replaceChildren(...d.pontos.filter(p => 'perda' in p).reverse()
    .map(p => linha('td', [rotuloIntervalo(p.inicioUnix, d.passo), ...COLUNAS.map(c => numero(p[c.campo], c.casas))])));
}

// ── dados ───────────────────────────────────────────────────────────
async function buscar(url) {
  const r = await fetch(url, { signal: AbortSignal.timeout(8000) });
  if (!r.ok) throw new Error(`${url}: ${r.status}`);
  return r.json();
}

async function carregarMedicoes(animar) {
  if (!estado.redeExibida) return;
  const pedido = ++estado.pedido;
  const ate = estado.ate ?? new Date();
  const de = estado.de ?? new Date(ate - estado.minutos * 60000);
  const q = new URLSearchParams({ rede: estado.redeExibida, de: de.toISOString(), ate: ate.toISOString(),
    fusoMinutos: -ate.getTimezoneOffset() });
  if (animar) $('graficos').classList.add('carregando');
  try {
    const json = await buscar(`/api/medicoes?${q}`);
    if (pedido !== estado.pedido) return; // chegou atrasada: outra rede ou período já foi pedido
    desenhar(json, animar);
  } finally {
    if (pedido === estado.pedido) $('graficos').classList.remove('carregando');
  }
}

let temporizadorAviso;
function avisar(texto, fixo = false) {
  const el = $('aviso');
  clearTimeout(temporizadorAviso);
  el.textContent = texto;
  el.hidden = !texto;
  if (!texto) return;
  if (!semMovimento) anime({ targets: el, opacity: [0, 1], translateY: [-8, 0], duration: 350, easing: 'easeOutCubic' });
  if (!fixo) temporizadorAviso = setTimeout(() => { el.hidden = true; }, 8000);
}

function montarSeletor(status) {
  const s = $('seletorRede');
  const redes = [...new Set([status.redeAtual, ...status.redes].filter(Boolean))];
  const assinatura = JSON.stringify([status.redeAtual, redes]);
  if (s.dataset.assinatura === assinatura) return;
  s.dataset.assinatura = assinatura;
  s.replaceChildren(
    new Option(status.redeAtual ? `Atual: ${status.redeAtual}` : 'Atual: sem conexão', ''),
    ...redes.filter(r => r !== status.redeAtual).map(r => new Option(r, r)));
  // a rede escolhida virou a atual: volta a acompanhar
  if (estado.redeEscolhida === status.redeAtual) estado.redeEscolhida = null;
  s.value = estado.redeEscolhida ?? '';
}

/** Troca a rede exibida e apaga o que era da anterior, para nada dela ficar na tela. */
function exibirRede(rede) {
  if (rede === estado.redeExibida) return false;
  const primeira = estado.redeExibida == null;
  estado.redeExibida = rede;
  estado.pedido++;
  estado.dados = null;
  soltar();
  for (const c of cartoes) {
    c.animacao?.pause();
    c.exibido = null;
    c.el.querySelector('.agora span').textContent = '—';
    c.el.querySelector('.media').textContent = '';
    c.chart.data.datasets.forEach(ds => { ds.data = []; });
    c.chart.update('none');
  }
  $('tabela').querySelector('tbody').replaceChildren();
  $('nomeRede').textContent = rede;
  desenharResumo({ pontos: [], qualidade: null });
  if (!semMovimento && !primeira)
    anime({ targets: '#resumo, .cartao', opacity: [.2, 1], translateY: [10, 0], duration: 450, delay: anime.stagger(45), easing: 'easeOutCubic' });
  return true;
}

let ocupado = false;
async function atualizar() {
  if (ocupado) return;
  ocupado = true;
  try {
    const status = await buscar('/api/status');
    const anterior = estado.redeAtual;
    estado.redeAtual = status.redeAtual;
    montarSeletor(status);

    const mudou = anterior !== undefined && anterior !== status.redeAtual;
    if (!status.redeAtual) { if (mudou || anterior === undefined) avisar('A máquina está sem rede. As medições voltam quando ela se conectar.', true); }
    else if (mudou) avisar(estado.redeEscolhida
      ? `A máquina mudou para a rede ${status.redeAtual}. Você continua vendo ${estado.redeEscolhida}.`
      : `A máquina mudou para a rede ${status.redeAtual}. Mostrando só os dados dela.`);

    const trocou = exibirRede(estado.redeEscolhida ?? status.redeAtual ?? estado.redeExibida ?? status.redes[0] ?? null);
    if (trocou || !estado.dados || !estado.ate) await carregarMedicoes(trocou);
    $('atualizado').textContent = `Atualizado às ${new Date().toLocaleTimeString('pt-BR')}`;
  } catch (erro) {
    console.error(erro);
    $('atualizado').textContent = 'Sem resposta do Wi-fana. Tentando de novo…';
  } finally { ocupado = false; }
}

const recarregar = () => carregarMedicoes(true).catch(erro => {
  console.error(erro);
  $('atualizado').textContent = 'Não foi possível carregar este período. Tentando de novo…';
});

// ── controles ───────────────────────────────────────────────────────
$('seletorRede').addEventListener('change', e => {
  estado.redeEscolhida = e.target.value || null;
  const rede = estado.redeEscolhida ?? estado.redeAtual ?? estado.redeExibida;
  if (rede && exibirRede(rede)) recarregar();
});

const botoesPeriodo = [...document.querySelectorAll('.periodos button')];
const marcarPeriodo = ativo => botoesPeriodo.forEach(b => b.setAttribute('aria-pressed', b === ativo));

const opcoesData = {
  enableTime: true, time_24hr: true, dateFormat: 'd/m/Y H:i', locale: 'pt', disableMobile: true, maxDate: null,
  onClose() {
    const de = seletorDe.selectedDates[0], ate = seletorAte.selectedDates[0];
    if (!de || !ate || (+de === +estado.de && +ate === +estado.ate)) return;
    if (ate <= de) { avisar('O fim do período precisa ser depois do início.'); return; }
    Object.assign(estado, { de, ate });
    marcarPeriodo(null);
    recarregar();
  }
};
const seletorDe = flatpickr('#inputDe', opcoesData);
const seletorAte = flatpickr('#inputAte', opcoesData);

botoesPeriodo.forEach(b => b.addEventListener('click', () => {
  Object.assign(estado, { minutos: +b.dataset.min, de: null, ate: null });
  seletorDe.clear(); seletorAte.clear();
  marcarPeriodo(b);
  recarregar();
}));

$('btnTabela').addEventListener('click', () => {
  const mostrar = $('tabela').hidden;
  $('tabela').hidden = !mostrar;
  $('graficos').hidden = mostrar;
  $('btnTabela').setAttribute('aria-pressed', mostrar);
  if (mostrar) desenharTabela();
});

if (!semMovimento)
  anime({ targets: '#resumo, .cartao', opacity: [0, 1], translateY: [14, 0], duration: 500, delay: anime.stagger(55), easing: 'easeOutCubic' });

atualizar();
setInterval(atualizar, 5000);
