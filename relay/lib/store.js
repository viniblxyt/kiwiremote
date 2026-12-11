// Fila de comandos entre quem controla (IA pelo MCP, ou outro aparelho) e o aparelho controlado.
// Guardada no Runtime Cache da Vercel. Cada aparelho tem um "canal" derivado do seu token secreto;
// o token em si nunca é guardado no servidor (só o hash).
import { getCache } from '@vercel/functions';
import { createHash } from 'node:crypto';

const cache = getCache({ namespace: 'kiwiremote' });
export const CMD_TTL = 120; // segundos
export const HB_TTL = 120;
export const PAIR_TTL = 600;

export function channelOf(token) {
  return createHash('sha256').update('kiwiremote:' + token).digest('hex').slice(0, 40);
}
export function validToken(t) {
  return typeof t === 'string' && /^[A-Za-z0-9_-]{24,80}$/.test(t);
}
export function validChannel(c) {
  return typeof c === 'string' && /^[a-f0-9]{40}$/.test(c);
}

const K = {
  queue: (ch) => `q:${ch}`,
  res: (ch, id) => `r:${ch}:${id}`,
  hb: (ch) => `hb:${ch}`,
  pair: (code) => `pc:${createHash('sha256').update('pair:' + code).digest('hex')}`,
  pending: (ch) => `pl:${ch}`,
};

export async function getQueue(ch) {
  const q = (await cache.get(K.queue(ch))) || [];
  const now = Date.now();
  return Array.isArray(q) ? q.filter((c) => c && now - c.t < CMD_TTL * 1000) : [];
}
async function setQueue(ch, q) {
  if (!q.length) { await cache.delete(K.queue(ch)); return; }
  await cache.set(K.queue(ch), q.slice(-30), { ttl: CMD_TTL });
}
export async function pushCommand(ch, cmd) {
  const q = await getQueue(ch);
  if (!q.some((c) => c.id === cmd.id)) q.push(cmd);
  q.sort((a, b) => a.t - b.t);
  await setQueue(ch, q);
}
export async function removeCommands(ch, ids) {
  if (!ids.length) return;
  const set = new Set(ids);
  const q = await getQueue(ch);
  const left = q.filter((c) => !set.has(c.id));
  if (left.length !== q.length) await setQueue(ch, left);
}
export async function clearQueue(ch) { await cache.delete(K.queue(ch)); }
export const getResult = (ch, id) => cache.get(K.res(ch, id));
export const setResult = (ch, id, r) => cache.set(K.res(ch, id), r, { ttl: CMD_TTL });
export const getHeartbeat = (ch) => cache.get(K.hb(ch));
export const setHeartbeat = (ch, hb) => cache.set(K.hb(ch), hb, { ttl: HB_TTL });
export const deleteHeartbeat = (ch) => cache.delete(K.hb(ch));

// Pareamento entre aparelhos: código curto e de uso único que leva ao token de quem criou.
export const getPair = (code) => cache.get(K.pair(code));
export const setPair = (code, v) => cache.set(K.pair(code), v, { ttl: PAIR_TTL });
export const deletePair = (code) => cache.delete(K.pair(code));
export async function getPending(ch) {
  const v = await cache.get(K.pending(ch));
  return Array.isArray(v) ? v : [];
}
export async function addPending(ch, item) {
  const list = (await getPending(ch)).filter((x) => x.token !== item.token);
  list.push(item);
  await cache.set(K.pending(ch), list.slice(-5), { ttl: 900 });
}
export const clearPending = (ch) => cache.delete(K.pending(ch));

// Aparelhos vinculados (lista de canais) que cada aparelho informa. Guardada por mais tempo que o sinal de vida,
// para que a IA ainda alcance o PC quando o celular dono do endereço estiver desligado (e vice-versa).
export async function getLinks(ch) {
  const v = await cache.get(`ln:${ch}`);
  return v && Array.isArray(v.links) ? v : { links: [], name: '', platform: '' };
}
export const setLinks = (ch, v) => cache.set(`ln:${ch}`, v, { ttl: 86400 * 3 });

// Nome e cor que a IA escolheu (por endereço MCP). Vale por 6 horas sem uso.
export async function getIdentity(ch) {
  const v = await cache.get(`id:${ch}`);
  return v && typeof v === 'object' ? v : null;
}
export const setIdentity = (ch, v) => cache.set(`id:${ch}`, v, { ttl: 6 * 3600 });
export const deleteIdentity = (ch) => cache.delete(`id:${ch}`);
