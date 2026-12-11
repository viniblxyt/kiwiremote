// Lado do app KiwiRemote (celular ou PC). Todas as chamadas usam  Authorization: Bearer <token do aparelho>.
// POST /app/poll   corpo { results?: [{id, result}], hb?: {name, platform, w, h, links: [canal], acting} }
//                  resposta { commands: [{id, tool, args, t}], links_add: [{token, name, platform}], now }
// POST /app/off    o aparelho foi desligado: some da lista na hora e descarta comandos pendentes.
// POST /app/pair   { action: "create", name, platform }  ->  { code, expires_in }
//                  { action: "redeem", code, name, platform }  ->  { token, name, platform }
import { randomInt } from 'node:crypto';
import {
  channelOf, validToken, validChannel, getQueue, removeCommands, setResult, setHeartbeat, deleteHeartbeat,
  clearQueue, getPair, setPair, deletePair, getPending, addPending, clearPending, getLinks, setLinks, PAIR_TTL,
} from '../lib/store.js';

const CORS = {
  'Access-Control-Allow-Origin': '*',
  'Access-Control-Allow-Methods': 'POST, OPTIONS',
  'Access-Control-Allow-Headers': 'Authorization, Content-Type',
  'Access-Control-Max-Age': '86400',
};
const json = (o, status = 200) => new Response(JSON.stringify(o), {
  status, headers: { 'Content-Type': 'application/json', 'Cache-Control': 'no-store', ...CORS },
});
const ALPHABET = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789'; // sem 0/O, 1/I/L
const clean = (s, n) => String(s || '').replace(/[\u0000-\u001f]/g, '').slice(0, n);
const platformOf = (p) => (p === 'android' || p === 'windows' ? p : 'desconhecido');

export function OPTIONS() { return new Response(null, { status: 204, headers: CORS }); }
export function GET() { return json({ ok: true, service: 'KiwiRemote relay' }); }

export async function POST(request) {
  const op = new URL(request.url).searchParams.get('op') || '';
  const token = (request.headers.get('authorization') || '').replace(/^Bearer\s+/i, '').trim();
  if (!validToken(token)) return json({ error: 'token inválido' }, 401);
  if (+(request.headers.get('content-length') || 0) > 4_000_000) return json({ error: 'resposta grande demais' }, 413);
  let body = {};
  try { body = await request.json(); } catch { body = {}; }
  const ch = channelOf(token);

  if (op === 'poll') return poll(ch, body);
  if (op === 'off') {
    await Promise.all([deleteHeartbeat(ch), clearQueue(ch)]);
    return json({ ok: true });
  }
  if (op === 'pair') return pair(token, ch, body);
  return json({ error: 'operação desconhecida' }, 404);
}

async function poll(ch, body) {
  const results = Array.isArray(body.results) ? body.results.slice(0, 20) : [];
  const writes = [];
  for (const r of results) {
    if (!r || typeof r.id !== 'string' || r.id.length > 64) continue;
    writes.push(setResult(ch, r.id, r.result ?? { ok: false, text: 'sem resultado' }));
  }
  if (body.hb && typeof body.hb === 'object') {
    const hb = body.hb;
    const links = Array.isArray(hb.links) ? [...new Set(hb.links.filter(validChannel))].slice(0, 8) : [];
    const name = clean(hb.name, 40);
    const platform = platformOf(hb.platform);
    writes.push(setHeartbeat(ch, {
      t: Date.now(), name, platform,
      w: Math.min(10000, Math.max(0, hb.w | 0)), h: Math.min(10000, Math.max(0, hb.h | 0)),
      acting: !!hb.acting, links,
    }));
    const prev = await getLinks(ch);
    if (prev.name !== name || prev.platform !== platform || prev.links.join() !== links.join()) {
      writes.push(setLinks(ch, { links, name, platform }));
    }
  }
  await Promise.all(writes);
  if (results.length) await removeCommands(ch, results.map((r) => r.id));

  const [q, pending] = await Promise.all([getQueue(ch), getPending(ch)]);
  if (pending.length) await clearPending(ch);
  const done = new Set(results.map((r) => r.id));
  return json({ commands: q.filter((c) => !done.has(c.id)), links_add: pending, now: Date.now() });
}

async function pair(token, ch, body) {
  const me = { token, name: clean(body.name, 40) || 'aparelho', platform: platformOf(body.platform) };
  if (body.action === 'create') {
    let code = '';
    for (let i = 0; i < 8; i++) code += ALPHABET[randomInt(ALPHABET.length)];
    await setPair(code, me);
    return json({ code: `${code.slice(0, 4)}-${code.slice(4)}`, expires_in: PAIR_TTL });
  }
  if (body.action === 'redeem') {
    const code = String(body.code || '').toUpperCase().replace(/[^A-Z0-9]/g, '');
    if (code.length !== 8) return json({ error: 'O código tem 8 letras e números, como ABCD-1234.' }, 400);
    const other = await getPair(code);
    if (!other || !validToken(other.token)) return json({ error: 'Código errado ou vencido. Gere um novo no outro aparelho.' }, 404);
    if (other.token === token) return json({ error: 'Esse código é deste mesmo aparelho. Digite no outro.' }, 400);
    await deletePair(code);
    await addPending(channelOf(other.token), me);
    return json({ token: other.token, name: other.name, platform: other.platform, channel: channelOf(other.token) });
  }
  return json({ error: 'ação desconhecida' }, 400);
}
