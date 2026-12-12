// Servidor MCP (Streamable HTTP, sem estado) do KiwiRemote.
// Endereço: /mcp/<token> — o token vem do app (celular ou PC) e escolhe qual aparelho recebe os comandos.
// O mesmo endereço também é usado pelo próprio app para controlar um aparelho vinculado (tela "Controlar").
import { randomUUID } from 'node:crypto';
import {
  channelOf, validToken, validChannel, pushCommand, getQueue, getResult, getHeartbeat, getLinks,
  getIdentity, setIdentity, deleteIdentity,
} from '../lib/store.js';
import {
  PUBLIC_TOOLS, TOOL_NAMES, LOCAL_TOOLS, INSTRUCTIONS, BATCH_ACTIONS, DEFAULT_COLOR, normColor,
} from '../lib/tools.js';

const VERSIONS = ['2025-11-25', '2025-06-18', '2025-03-26', '2024-11-05'];
const SERVER = { name: 'kiwiremote', title: 'KiwiRemote', version: '2.1.0' };
const ONLINE_MS = 40_000;
const WAIT_MS = 52_000;

const CORS = {
  'Access-Control-Allow-Origin': '*',
  'Access-Control-Allow-Methods': 'POST, GET, DELETE, OPTIONS',
  'Access-Control-Allow-Headers': 'Content-Type, Accept, Authorization, Mcp-Session-Id, Mcp-Protocol-Version, Last-Event-ID',
  'Access-Control-Expose-Headers': 'Mcp-Session-Id',
};
const json = (o, status = 200) => new Response(JSON.stringify(o), {
  status, headers: { 'Content-Type': 'application/json', 'Cache-Control': 'no-store', ...CORS },
});
const rpcError = (id, code, message) => ({ jsonrpc: '2.0', id: id ?? null, error: { code, message } });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const textResult = (text, isError = false) => ({ content: [{ type: 'text', text }], isError });

export function OPTIONS() { return new Response(null, { status: 204, headers: CORS }); }
export function GET() {
  return new Response('KiwiRemote MCP: use POST (Streamable HTTP).', { status: 405, headers: { Allow: 'POST', ...CORS } });
}
export function DELETE() { return new Response(null, { status: 204, headers: CORS }); }

export async function POST(request) {
  const token = new URL(request.url).searchParams.get('token') || '';
  if (!validToken(token)) {
    return json(rpcError(null, -32001, 'Endereço sem código válido. Copie o endereço MCP completo no app KiwiRemote.'), 404);
  }
  let msg;
  try { msg = await request.json(); } catch { return json(rpcError(null, -32700, 'Parse error'), 400); }
  const ch = channelOf(token);
  if (Array.isArray(msg)) {
    const out = (await Promise.all(msg.slice(0, 10).map((m) => handle(m, ch)))).filter(Boolean);
    return out.length ? json(out) : new Response(null, { status: 202, headers: CORS });
  }
  const res = await handle(msg, ch);
  return res ? json(res) : new Response(null, { status: 202, headers: CORS });
}

async function handle(msg, ch) {
  if (!msg || msg.jsonrpc !== '2.0' || typeof msg.method !== 'string') {
    return msg && 'id' in msg ? rpcError(msg.id, -32600, 'Invalid Request') : null;
  }
  if (!('id' in msg) || msg.id === null) return null; // notificação
  const { id, method, params = {} } = msg;
  try {
    switch (method) {
      case 'initialize': {
        const asked = params.protocolVersion;
        return {
          jsonrpc: '2.0', id,
          result: {
            protocolVersion: VERSIONS.includes(asked) ? asked : VERSIONS[0],
            capabilities: { tools: { listChanged: false } },
            serverInfo: SERVER,
            instructions: INSTRUCTIONS,
          },
        };
      }
      case 'ping': return { jsonrpc: '2.0', id, result: {} };
      case 'tools/list': return { jsonrpc: '2.0', id, result: { tools: PUBLIC_TOOLS } };
      case 'resources/list': return { jsonrpc: '2.0', id, result: { resources: [] } };
      case 'prompts/list': return { jsonrpc: '2.0', id, result: { prompts: [] } };
      case 'tools/call': return { jsonrpc: '2.0', id, result: await callTool(ch, params.name, params.arguments || {}) };
      default: return rpcError(id, -32601, `Method not found: ${method}`);
    }
  } catch (e) {
    return rpcError(id, -32603, 'Erro interno: ' + (e?.message || e));
  }
}

// Aparelhos que este endereço alcança: ele mesmo e os vinculados nos dois sentidos.
async function devices(ch) {
  const [selfHb, selfLinks] = await Promise.all([getHeartbeat(ch), getLinks(ch)]);
  const list = [describe(ch, selfHb, selfLinks, true)];
  const others = [...new Set(selfLinks.links.filter(validChannel))].filter((c) => c !== ch).slice(0, 8);
  const infos = await Promise.all(others.map(async (c) => [c, await getHeartbeat(c), await getLinks(c)]));
  for (const [c, hb, ln] of infos) {
    if (!ln.links.includes(ch)) continue; // vínculo precisa existir nos dois aparelhos
    list.push(describe(c, hb, ln, false));
  }
  return list;
}
function describe(ch, hb, ln, self) {
  const online = !!hb && Date.now() - hb.t < ONLINE_MS;
  return {
    ch,
    id: ch.slice(0, 6),
    name: (hb?.name || ln?.name || (self ? 'este aparelho' : 'aparelho')).slice(0, 40),
    platform: hb?.platform || ln?.platform || 'desconhecido',
    online,
    self,
    screen: hb?.w && hb?.h ? `${hb.w}x${hb.h}` : null,
  };
}
function pick(list, wanted) {
  if (!wanted) return list.find((d) => d.self);
  const w = String(wanted).trim().toLowerCase();
  return list.find((d) => d.id === w)
    || list.find((d) => d.name.toLowerCase() === w)
    || list.find((d) => d.name.toLowerCase().includes(w))
    || list.find((d) => d.platform === w);
}

async function callTool(ch, name, args) {
  if (!TOOL_NAMES.has(name)) return textResult(`Ferramenta desconhecida: ${name}`, true);
  if (typeof args !== 'object' || args === null || Array.isArray(args)) return textResult('Argumentos inválidos.', true);
  if (JSON.stringify(args).length > 25_000) return textResult('Comando grande demais.', true);

  if (name === 'set_identity') {
    const nm = String(args.name ?? '').replace(/[\u0000-\u001f]/g, '').trim().slice(0, 24);
    const color = args.color ? normColor(args.color) : null;
    if (args.color && !color) return textResult('Cor inválida. Use #RRGGBB ou um nome: yellow, orange, red, pink, purple, blue, cyan, teal, green, lime, white, black, brown, coral, gold.', true);
    if (!nm && !color) {
      await deleteIdentity(ch);
      return textResult('Pronto: o aviso volta ao padrão ("A IA está controlando seu dispositivo", em amarelo).');
    }
    await setIdentity(ch, { name: nm, color: color || DEFAULT_COLOR });
    return textResult(`Pronto: o usuário vê "${nm || 'A IA'} está controlando seu dispositivo" em ${color || DEFAULT_COLOR}.`);
  }

  if (name === 'wait') {
    const s = Math.min(10, Math.max(0.5, Number(args.seconds) || 1));
    await sleep(s * 1000);
    return textResult(`Esperei ${s} s.`);
  }

  const list = await devices(ch);
  if (name === 'list_devices') {
    const lines = list.map((d) => `- ${d.name} (id ${d.id}, ${d.platform}${d.self ? ', este endereço' : ''}): ${d.online ? 'online' : 'offline'}${d.screen ? `, screenshot ${d.screen}` : ''}`);
    const r = textResult(`Aparelhos:\n${lines.join('\n')}\nUse o nome ou o id no parâmetro "device" para escolher qual controlar.`);
    r.structuredContent = { devices: list.map(({ ch, ...d }) => d) };
    return r;
  }

  const target = pick(list, args.device);
  if (!target) {
    return textResult(`Não achei o aparelho "${args.device}". Aparelhos disponíveis: ${list.map((d) => `${d.name} (id ${d.id})`).join(', ')}.`, true);
  }
  if (!target.online) {
    return textResult(`O aparelho "${target.name}" está offline. Peça para o usuário abrir o KiwiRemote nele e tocar em Ligar (com internet).`, true);
  }
  if (LOCAL_TOOLS.has(name)) return textResult('Pronto.');

  const { device, _by, ...rest } = args;
  if (name === 'live_connect') {
    const cands = Array.isArray(rest.cands) ? rest.cands.filter((c) => typeof c === 'string' && c.length <= 60).slice(0, 8) : [];
    if (typeof rest.sid !== 'string' || !/^[a-f0-9]{16}$/.test(rest.sid)) return textResult('sid inválido.', true);
    rest.cands = cands;
  }
  if (name === 'batch') {
    const acts = Array.isArray(rest.actions) ? rest.actions : null;
    if (!acts || !acts.length) return textResult('Passe "actions": uma lista de passos, cada um com "tool".', true);
    if (acts.length > 20) return textResult('No máximo 20 passos por batch.', true);
    const bad = acts.findIndex((a) => !a || typeof a !== 'object' || !BATCH_ACTIONS.has(a.tool));
    if (bad >= 0) return textResult(`Passo ${bad + 1}: "tool" precisa ser um destes: ${[...BATCH_ACTIONS].join(', ')}.`, true);
  }
  const cmd = {
    id: randomUUID().replace(/-/g, '').slice(0, 20), tool: name, args: rest, t: Date.now(),
    by: await whoIs(ch, _by),
  };
  await pushCommand(target.ch, cmd);

  const start = Date.now();
  let checks = 0;
  while (Date.now() - start < WAIT_MS) {
    await sleep(checks < 20 ? 150 : 400);
    checks++;
    const r = await getResult(target.ch, cmd.id);
    if (r) return toMcp(r);
    if (checks % 10 === 0) {
      const q = await getQueue(target.ch);
      if (!q.some((c) => c.id === cmd.id)) {
        const again = await getResult(target.ch, cmd.id);
        if (again) return toMcp(again);
        await pushCommand(target.ch, cmd);
      }
    }
  }
  return textResult(`O aparelho "${target.name}" não respondeu a tempo. Ele pode ter perdido a internet ou o usuário pode ter parado o KiwiRemote. Tire um screenshot para conferir antes de repetir.`, true);
}

// Quem aparece no aparelho como controlando: uma pessoa pela tela "Controlar" de outro aparelho, ou a IA.
async function whoIs(ch, by) {
  if (by && typeof by === 'object' && typeof by.name === 'string' && by.name.trim()) {
    return { kind: 'person', name: by.name.replace(/[\u0000-\u001f]/g, '').trim().slice(0, 30), color: normColor(by.color) || '#3D8BFF' };
  }
  const id = await getIdentity(ch);
  return { kind: 'ai', name: id?.name || '', color: id?.color || DEFAULT_COLOR };
}

function toMcp(r) {
  const content = [];
  if (r.text) content.push({ type: 'text', text: String(r.text) });
  if (r.image && typeof r.image === 'string') {
    const m = r.image.match(/^data:(image\/[a-z]+);base64,(.+)$/);
    if (m) content.push({ type: 'image', mimeType: m[1], data: m[2] });
  }
  if (!content.length) content.push({ type: 'text', text: r.ok ? 'Pronto.' : 'Falhou.' });
  return { content, isError: !r.ok };
}
