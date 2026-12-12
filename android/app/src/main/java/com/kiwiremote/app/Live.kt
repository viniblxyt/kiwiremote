package com.kiwiremote.app

import android.content.Context
import android.graphics.Bitmap
import android.os.SystemClock
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.Inet6Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.SocketAddress
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.IvParameterSpec
import javax.crypto.spec.SecretKeySpec
import kotlin.math.max
import kotlin.math.roundToInt

/*
 * Tela ao vivo por ligação direta (opções 2 e 3): os dois aparelhos trocam pacotes UDP sem passar pela Vercel.
 * No mesmo Wi-Fi usam o endereço da rede local; pela internet usam o endereço público descoberto num servidor
 * STUN (sem conta) e "furam" o roteador mandando pacotes dos dois lados ao mesmo tempo.
 * Os endereços são trocados pela ponte com a ferramenta escondida live_connect.
 * Todo pacote vai cifrado (AES-256-CBC) e assinado (HMAC-SHA256) com chaves tiradas do token secreto do aparelho
 * controlado: só quem tem o endereço MCP dele consegue ver ou mandar comandos.
 *
 * Pacote: "KR" 1 | IV(16) | cifrado | HMAC(16).  Conteúdo: tipo(1) | sessão(8) | dados.
 */
object LiveProto {
    const val HELLO = 1
    const val PUNCH = 2
    const val FRAME = 3
    const val ACK = 4
    const val CMD = 5
    const val RES = 6
    const val BYE = 7
    const val CHUNK = 1100

    private val rnd = SecureRandom()
    fun randomBytes(n: Int) = ByteArray(n).also { rnd.nextBytes(it) }
    fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }
    fun unhex(s: String): ByteArray? {
        if (s.length % 2 != 0 || !s.all { it in "0123456789abcdef" }) return null
        return ByteArray(s.length / 2) { s.substring(it * 2, it * 2 + 2).toInt(16).toByte() }
    }

    fun u16(b: ByteArray, o: Int) = ((b[o].toInt() and 0xFF) shl 8) or (b[o + 1].toInt() and 0xFF)
    fun u32(b: ByteArray, o: Int) = (u16(b, o) shl 16) or u16(b, o + 2)
    fun put16(b: ByteArray, o: Int, v: Int) { b[o] = (v shr 8).toByte(); b[o + 1] = v.toByte() }
    fun put32(b: ByteArray, o: Int, v: Int) { put16(b, o, v ushr 16); put16(b, o + 2, v and 0xFFFF) }

    /** Endereço como texto: 1.2.3.4:5 ou [2001:db8::1]:5. */
    fun fmt(a: InetAddress, port: Int): String {
        val h = a.hostAddress?.substringBefore('%') ?: ""
        return if (a is Inet6Address) "[$h]:$port" else "$h:$port"
    }

    fun parse(s: String): InetSocketAddress? = try {
        val t = s.trim()
        val host: String; val port: Int
        if (t.startsWith("[")) {
            host = t.substring(1, t.indexOf(']')); port = t.substringAfterLast("]:").toInt()
        } else {
            host = t.substringBeforeLast(':'); port = t.substringAfterLast(':').toInt()
        }
        // só endereços numéricos (nunca nomes): não precisa de DNS
        if (!host.all { it.isDigit() || it == '.' || it == ':' || it in 'a'..'f' || it in 'A'..'F' }) null
        else {
            val a = InetAddress.getByName(host)
            if (port !in 1..65535 || a.isMulticastAddress || a.isAnyLocalAddress || a.isLoopbackAddress) null
            else InetSocketAddress(a, port)
        }
    } catch (e: Exception) { null }

    /** Rede local (Wi-Fi): 10.x, 172.16-31.x, 192.168.x, 100.64/10 e IPv6 local (fc00::/7). */
    fun isLan(a: InetAddress): Boolean {
        if (a is Inet4Address) {
            val b = a.address
            val b0 = b[0].toInt() and 0xFF; val b1 = b[1].toInt() and 0xFF
            return a.isSiteLocalAddress || (b0 == 100 && b1 in 64..127) || a.isLinkLocalAddress
        }
        val b0 = a.address[0].toInt() and 0xFF
        return (b0 and 0xFE) == 0xFC || a.isLinkLocalAddress
    }

    /** Endereços deste aparelho: IPv4 da rede local (Wi-Fi) e/ou IPv6 públicos (internet). */
    fun localAddresses(lan: Boolean, global6: Boolean): List<InetAddress> {
        val out = ArrayList<InetAddress>()
        try {
            for (ni in NetworkInterface.getNetworkInterfaces()) {
                if (!ni.isUp || ni.isLoopback) continue
                for (a in ni.inetAddresses) {
                    if (a.isLoopbackAddress || a.isLinkLocalAddress || a.isMulticastAddress) continue
                    if (a is Inet4Address && lan && isLan(a)) out.add(a)
                    if (a is Inet6Address && global6 && !isLan(a) && (a.address[0].toInt() and 0xE0) == 0x20) out.add(a)
                }
            }
        } catch (_: Exception) {}
        return out.distinct().take(6)
    }

    /** Servidores STUN da configuração: "host:porta, host:porta". */
    fun stunServers(cfg: String): List<Pair<String, Int>> = cfg.split(',', ' ', ';', '\n').map { it.trim() }.filter { it.isNotEmpty() }.mapNotNull {
        val s = it.removePrefix("stun:")
        val host = s.substringBeforeLast(':', s); val port = s.substringAfterLast(':', "3478").toIntOrNull() ?: 3478
        if (host.isBlank() || port !in 1..65535) null else host to port
    }.take(4)
}

/** Chaves e cifra dos pacotes, tiradas do token do aparelho controlado. */
class LiveKeys(token: String) {
    private val enc = SecretKeySpec(sha("kiwiremote-live-enc:$token"), "AES")
    private val macKey = SecretKeySpec(sha("kiwiremote-live-mac:$token"), "HmacSHA256")
    private val rnd = SecureRandom()

    private fun sha(s: String) = MessageDigest.getInstance("SHA-256").digest(s.toByteArray(Charsets.UTF_8))

    fun seal(plain: ByteArray): ByteArray {
        val iv = ByteArray(16).also { rnd.nextBytes(it) }
        val c = Cipher.getInstance("AES/CBC/PKCS5Padding")
        c.init(Cipher.ENCRYPT_MODE, enc, IvParameterSpec(iv))
        val ct = c.doFinal(plain)
        val out = ByteArray(19 + ct.size + 16)
        out[0] = 'K'.code.toByte(); out[1] = 'R'.code.toByte(); out[2] = 1
        System.arraycopy(iv, 0, out, 3, 16)
        System.arraycopy(ct, 0, out, 19, ct.size)
        val m = Mac.getInstance("HmacSHA256"); m.init(macKey)
        m.update(out, 0, 19 + ct.size)
        System.arraycopy(m.doFinal(), 0, out, 19 + ct.size, 16)
        return out
    }

    fun open(b: ByteArray, len: Int): ByteArray? {
        if (len < 51 || b[0] != 'K'.code.toByte() || b[1] != 'R'.code.toByte() || b[2] != 1.toByte()) return null
        val ctLen = len - 35
        if (ctLen % 16 != 0) return null
        val m = Mac.getInstance("HmacSHA256"); m.init(macKey)
        m.update(b, 0, len - 16)
        val tag = m.doFinal()
        var diff = 0
        for (i in 0 until 16) diff = diff or (tag[i].toInt() xor b[len - 16 + i].toInt())
        if (diff != 0) return null
        return try {
            val c = Cipher.getInstance("AES/CBC/PKCS5Padding")
            c.init(Cipher.DECRYPT_MODE, enc, IvParameterSpec(b, 3, 16))
            c.doFinal(b, 19, ctLen)
        } catch (e: Exception) { null }
    }
}

/** Um socket UDP com a fila de recebimento numa thread própria, mais a consulta STUN. */
class LiveSocket(port: Int, private val keys: LiveKeys, private val onPacket: (Int, ByteArray, ByteArray, InetSocketAddress) -> Unit) {
    val sock: DatagramSocket = try {
        DatagramSocket(null).apply { reuseAddress = true; bind(InetSocketAddress(port)) }
    } catch (e: Exception) {
        DatagramSocket(null).apply { bind(InetSocketAddress(0)) }
    }
    @Volatile var closed = false
        private set
    private val stunLock = Object()
    @Volatile private var stunTx: ByteArray? = null
    @Volatile private var stunAnswer: InetSocketAddress? = null

    init {
        try { sock.receiveBufferSize = 1 shl 20; sock.sendBufferSize = 1 shl 20 } catch (_: Exception) {}
        Thread({ recvLoop() }, "kiwiremote-live-rx").apply { isDaemon = true }.start()
    }

    val port: Int get() = sock.localPort

    private fun recvLoop() {
        val buf = ByteArray(2048)
        val pkt = DatagramPacket(buf, buf.size)
        while (!closed) {
            try {
                pkt.setData(buf, 0, buf.size)
                sock.receive(pkt)
                val len = pkt.length
                val from = pkt.socketAddress as? InetSocketAddress ?: continue
                if (len >= 20 && (buf[0].toInt() and 0xC0) == 0 && buf[4] == 0x21.toByte() && buf[5] == 0x12.toByte() &&
                    buf[6] == 0xA4.toByte() && buf[7] == 0x42.toByte()) {
                    stunParse(buf, len)
                    continue
                }
                val plain = keys.open(buf, len) ?: continue
                if (plain.size < 9) continue
                onPacket(plain[0].toInt() and 0xFF, plain.copyOfRange(1, 9), plain.copyOfRange(9, plain.size), from)
            } catch (e: Exception) {
                if (closed) break
            }
        }
    }

    fun send(type: Int, sid: ByteArray, payload: ByteArray, to: SocketAddress) {
        if (closed) return
        try {
            val plain = ByteArray(9 + payload.size)
            plain[0] = type.toByte()
            System.arraycopy(sid, 0, plain, 1, 8)
            System.arraycopy(payload, 0, plain, 9, payload.size)
            val p = keys.seal(plain)
            sock.send(DatagramPacket(p, p.size, to))
        } catch (_: Exception) {}
    }

    /** Pergunta a um servidor STUN qual é o endereço público deste socket (sem conta, só um pacote). */
    fun stun(cfg: String): InetSocketAddress? {
        for ((host, port) in LiveProto.stunServers(cfg)) {
            val addr = try { InetAddress.getAllByName(host).firstOrNull { it is Inet4Address } } catch (e: Exception) { null } ?: continue
            val tx = LiveProto.randomBytes(12)
            val req = ByteArray(20)
            req[1] = 1; req[4] = 0x21; req[5] = 0x12; req[6] = 0xA4.toByte(); req[7] = 0x42
            System.arraycopy(tx, 0, req, 8, 12)
            synchronized(stunLock) { stunTx = tx; stunAnswer = null }
            for (attempt in 0 until 3) {
                try { sock.send(DatagramPacket(req, req.size, InetSocketAddress(addr, port))) } catch (_: Exception) {}
                synchronized(stunLock) {
                    if (stunAnswer == null) stunLock.wait(600)
                    stunAnswer?.let { stunTx = null; return it }
                }
            }
        }
        return null
    }

    private fun stunParse(b: ByteArray, len: Int) {
        val tx = stunTx ?: return
        if (b[0] != 0x01.toByte() || b[1] != 0x01.toByte()) return
        for (i in 0 until 12) if (b[8 + i] != tx[i]) return
        var o = 20
        var found: InetSocketAddress? = null
        while (o + 4 <= len) {
            val type = LiveProto.u16(b, o); val l = LiveProto.u16(b, o + 2)
            val v = o + 4
            if (v + l > len) break
            if ((type == 0x0020 || type == 0x0001) && l >= 8 && b[v + 1] == 0x01.toByte()) {
                var port = LiveProto.u16(b, v + 2)
                val ip = b.copyOfRange(v + 4, v + 8)
                if (type == 0x0020) {
                    port = port xor 0x2112
                    val cookie = byteArrayOf(0x21, 0x12, 0xA4.toByte(), 0x42)
                    for (i in 0 until 4) ip[i] = (ip[i].toInt() xor cookie[i].toInt()).toByte()
                }
                found = InetSocketAddress(InetAddress.getByAddress(ip), port)
                if (type == 0x0020) break
            }
            o = v + ((l + 3) and 3.inv())
        }
        if (found != null) synchronized(stunLock) { stunAnswer = found; stunLock.notifyAll() }
    }

    fun close() {
        closed = true
        try { sock.close() } catch (_: Exception) {}
    }
}

/** Codifica um quadro em JPEG com o lado maior e a qualidade pedidos. */
object LiveImage {
    fun jpeg(src: Bitmap, side: Int, q: Int): ByteArray {
        val s = minOf(1f, side.toFloat() / max(src.width, src.height))
        val img = if (s < 0.999f) Bitmap.createScaledBitmap(src, max(1, (src.width * s).roundToInt()), max(1, (src.height * s).roundToInt()), true) else src
        val out = ByteArrayOutputStream()
        img.compress(Bitmap.CompressFormat.JPEG, q.coerceIn(20, 90), out)
        if (img !== src) img.recycle()
        return out.toByteArray()
    }
}

/**
 * Lado do aparelho controlado: responde ao live_connect, espera o "olá" do outro aparelho e manda a tela
 * em quadros JPEG cortados em pedaços. Também recebe toques e teclas pela mesma ligação.
 */
object LiveHost {
    private class Pending(val until: Long, val fps: Int, val side: Int, val q: Int, val who: Controller)
    private class Session(val sid: ByteArray, val peer: InetSocketAddress, val fps: Int, val side: Int, val q: Int, val who: Controller) {
        @Volatile var lastSeen = SystemClock.elapsedRealtime()
        @Volatile var acked = -1
        @Volatile var alive = true
        var frameNo = 0
    }

    private val lock = Object()
    @Volatile private var sock: LiveSocket? = null
    private var sockToken = ""
    private var sockPort = 0
    private val pending = HashMap<String, Pending>()
    @Volatile private var session: Session? = null
    private val cmdExec = Executors.newSingleThreadExecutor()

    private fun ensure(c: Context): LiveSocket {
        synchronized(lock) {
            val token = Prefs.token(c); val port = Prefs.livePort(c)
            val s = sock
            if (s != null && !s.closed && sockToken == token && sockPort == port) return s
            s?.close()
            val n = LiveSocket(port, LiveKeys(token)) { t, sid, p, from -> onPacket(c.applicationContext, t, sid, p, from) }
            sock = n; sockToken = token; sockPort = port
            return n
        }
    }

    /** Desliga tudo (PARAR TUDO, ou o serviço saiu). */
    fun stop() {
        synchronized(lock) {
            session?.alive = false
            session = null
            pending.clear()
            sock?.close()
            sock = null
        }
    }

    /** Ferramenta escondida live_connect: guarda a sessão, devolve os endereços deste aparelho e começa a furar o caminho. */
    fun connect(c: Context, a: JSONObject, who: Controller): JSONObject {
        val wifi = Prefs.liveWifi(c); val internet = Prefs.liveInternet(c)
        val none = JSONObject().put("ok", true).put("text", "LIVE " + JSONObject().put("v", 1).put("cands", JSONArray()).put("why", "desligado neste aparelho"))
        if (!wifi && !internet) return none
        val sidHex = a.optString("sid")
        val sid = LiveProto.unhex(sidHex) ?: return JSONObject().put("ok", false).put("text", "sid inválido")
        if (sid.size != 8) return JSONObject().put("ok", false).put("text", "sid inválido")
        val s = ensure(c)
        val want = a.optJSONArray("cands") ?: JSONArray()
        val peers = (0 until minOf(8, want.length())).mapNotNull { LiveProto.parse(want.optString(it)) }
            .filter { if (LiveProto.isLan(it.address)) wifi else internet }
        val maxFps = if (Projection.active) 30 else 3
        val fps = a.optInt("fps", 10).coerceIn(1, 30).coerceAtMost(maxFps)
        synchronized(lock) {
            val now = SystemClock.elapsedRealtime()
            pending.entries.removeAll { it.value.until < now }
            pending[sidHex] = Pending(now + 20_000, fps, a.optInt("side", 720).coerceIn(320, 1280), a.optInt("q", 55).coerceIn(20, 90), who)
        }
        val mine = JSONArray()
        LiveProto.localAddresses(wifi, internet).forEach { mine.put(LiveProto.fmt(it, s.port)) }
        if (internet) s.stun(Prefs.liveStun(c))?.let { mine.put(LiveProto.fmt(it.address, it.port)) }
        if (peers.isNotEmpty()) {
            Thread({
                for (i in 0 until 40) {
                    val ses = session
                    if (s.closed || (ses != null && ses.sid.contentEquals(sid))) break
                    for (p in peers) s.send(LiveProto.PUNCH, sid, ByteArray(0), p)
                    Thread.sleep(200)
                }
            }, "kiwiremote-live-punch").apply { isDaemon = true }.start()
        }
        return JSONObject().put("ok", true).put("text", "LIVE " + JSONObject().put("v", 1).put("cands", mine).put("fps", fps))
    }

    private fun onPacket(c: Context, type: Int, sid: ByteArray, payload: ByteArray, from: InetSocketAddress) {
        if (!RemoteService.running) return
        val s = sock ?: return
        val cur = session
        when (type) {
            LiveProto.HELLO -> {
                if (cur != null && cur.sid.contentEquals(sid)) { cur.lastSeen = SystemClock.elapsedRealtime(); s.send(LiveProto.PUNCH, sid, ByteArray(0), cur.peer); return }
                val p = synchronized(lock) { pending.remove(LiveProto.hex(sid)) } ?: return
                if (p.until < SystemClock.elapsedRealtime()) return
                cur?.alive = false
                val ses = Session(sid, from, p.fps, p.side, p.q, p.who)
                session = ses
                s.send(LiveProto.PUNCH, sid, ByteArray(0), from)
                Thread({ stream(c, ses) }, "kiwiremote-live-tx").apply { isDaemon = true }.start()
            }
            LiveProto.ACK -> if (cur != null && cur.sid.contentEquals(sid) && payload.size >= 4) {
                cur.lastSeen = SystemClock.elapsedRealtime()
                val n = LiveProto.u32(payload, 0)
                if (n > cur.acked) cur.acked = n
            }
            LiveProto.CMD -> if (cur != null && cur.sid.contentEquals(sid)) {
                cur.lastSeen = SystemClock.elapsedRealtime()
                val o = try { JSONObject(String(payload, Charsets.UTF_8)) } catch (e: Exception) { return }
                val id = o.optString("id"); val tool = o.optString("tool")
                if (id.isEmpty() || id.length > 40 || tool.isEmpty() || tool == "live_connect") return
                cmdExec.execute {
                    val r = RemoteService.runDirect(id, tool, o.optJSONObject("args") ?: JSONObject(), cur.who) ?: return@execute
                    val res = JSONObject().put("id", id).put("ok", r.optBoolean("ok")).put("text", r.optString("text").take(600))
                    s.send(LiveProto.RES, sid, res.toString().toByteArray(Charsets.UTF_8), cur.peer)
                }
            }
            LiveProto.BYE -> if (cur != null && cur.sid.contentEquals(sid)) { cur.alive = false; session = null }
        }
    }

    private fun stream(c: Context, ses: Session) {
        val acc0 = KiwiAccessibility.instance
        var lastSent = 0L
        var lastShot = 0L
        val interval = 1000L / ses.fps
        while (ses.alive && session === ses && RemoteService.running) {
            val now = SystemClock.elapsedRealtime()
            if (now - ses.lastSeen > 6000) break
            RemoteService.liveTouch(ses.who)
            // no máximo 2 quadros sem confirmação: assim a velocidade se ajusta à rede
            if (ses.frameNo - ses.acked > 2 && now - lastSent < 700) { Thread.sleep(15); continue }
            val wait = interval - (now - lastSent)
            if (wait > 0) { Thread.sleep(minOf(wait, 50)); continue }
            val acc = KiwiAccessibility.instance ?: acc0 ?: break
            val (sw, sh) = acc.imageSize()
            var bmp: Bitmap? = if (Projection.active) Projection.latest() else null
            var own = false
            if (bmp == null) {
                val since = SystemClock.elapsedRealtime() - lastShot
                if (since < 340) { Thread.sleep(340 - since); continue }
                bmp = acc.captureBitmap(); own = true
                lastShot = SystemClock.elapsedRealtime()
            }
            if (bmp == null) { Thread.sleep(300); continue }
            val data = try { LiveImage.jpeg(bmp, ses.side, ses.q) } finally { if (own) bmp.recycle() }
            sendFrame(ses, data, sw, sh)
            lastSent = SystemClock.elapsedRealtime()
        }
        ses.alive = false
        if (session === ses) session = null
    }

    private fun sendFrame(ses: Session, data: ByteArray, sw: Int, sh: Int) {
        val s = sock ?: return
        ses.frameNo++
        val n = ses.frameNo
        val count = (data.size + LiveProto.CHUNK - 1) / LiveProto.CHUNK
        if (count > 65000) return
        for (i in 0 until count) {
            val off = i * LiveProto.CHUNK
            val len = minOf(LiveProto.CHUNK, data.size - off)
            val p = ByteArray(12 + len)
            LiveProto.put32(p, 0, n); LiveProto.put16(p, 4, i); LiveProto.put16(p, 6, count)
            LiveProto.put16(p, 8, sw); LiveProto.put16(p, 10, sh)
            System.arraycopy(data, off, p, 12, len)
            s.send(LiveProto.FRAME, ses.sid, p, ses.peer)
            if (i % 24 == 23) Thread.sleep(1) // não afoga o roteador
        }
    }
}

/**
 * Lado de quem controla: pede a ligação direta pela ponte, recebe os quadros e manda os comandos.
 * Se não fechar em uns 5 segundos, quem chama continua pela nuvem (opção 1).
 */
class LiveClient(private val c: Context, private val server: String, private val token: String, private val by: JSONObject,
                 private val onFrame: (ByteArray, Int, Int) -> Unit) {
    @Volatile var direct = false
        private set
    /** "wifi" ou "internet", conforme o caminho que fechou. */
    @Volatile var route = ""
        private set
    @Volatile var lastFrameAt = 0L
        private set
    /** Motivo da última tentativa sem sucesso (para mostrar ao usuário). */
    @Volatile var why = ""
        private set

    private var sock: LiveSocket? = null
    private val sid = LiveProto.randomBytes(8)
    @Volatile private var peer: InetSocketAddress? = null
    @Volatile private var closed = false
    private var curNo = -1
    private var curDone = false
    private var parts: Array<ByteArray?> = arrayOf()
    private var got = 0
    @Volatile private var lastComplete = 0
    private val results = ConcurrentHashMap<String, Pair<CountDownLatch, Array<JSONObject?>>>()

    private fun onPacket(type: Int, s: ByteArray, payload: ByteArray, from: InetSocketAddress) {
        if (closed || !s.contentEquals(sid)) return
        if (peer == null && (type == LiveProto.PUNCH || type == LiveProto.FRAME)) peer = from
        when (type) {
            LiveProto.FRAME -> if (payload.size > 12) frame(payload)
            LiveProto.RES -> {
                val o = try { JSONObject(String(payload, Charsets.UTF_8)) } catch (e: Exception) { return }
                results[o.optString("id")]?.let { it.second[0] = o; it.first.countDown() }
            }
            LiveProto.BYE -> { direct = false; why = "o outro aparelho encerrou" }
        }
    }

    private fun frame(p: ByteArray) {
        val n = LiveProto.u32(p, 0); val i = LiveProto.u16(p, 4); val count = LiveProto.u16(p, 6)
        val sw = LiveProto.u16(p, 8); val sh = LiveProto.u16(p, 10)
        if (count == 0 || i >= count || count > 4000) return
        var done: ByteArray? = null
        synchronized(this) {
            if (n < curNo || (n == curNo && curDone)) return
            if (n > curNo) { curNo = n; curDone = false; parts = arrayOfNulls(count); got = 0 }
            if (parts.size != count || parts[i] != null) return
            parts[i] = p.copyOfRange(12, p.size); got++
            if (got < count) return
            curDone = true
            val out = ByteArrayOutputStream()
            parts.forEach { out.write(it!!) }
            done = out.toByteArray()
            parts = arrayOf()
        }
        lastComplete = n
        lastFrameAt = SystemClock.elapsedRealtime()
        sendAck()
        if (done != null) onFrame(done, sw, sh)
    }

    private fun sendAck() {
        val pr = peer ?: return
        val b = ByteArray(4); LiveProto.put32(b, 0, lastComplete)
        sock?.send(LiveProto.ACK, sid, b, pr)
    }

    /** Tenta abrir a ligação direta. Bloqueia por alguns segundos; chame fora da thread principal. */
    fun connect(): Boolean {
        val wifi = Prefs.liveWifi(c); val internet = Prefs.liveInternet(c)
        if (!wifi && !internet) { why = "ligação direta desligada nas configurações"; return false }
        val s = LiveSocket(0, LiveKeys(token)) { t, sd, p, f -> onPacket(t, sd, p, f) }
        sock = s
        val mine = JSONArray()
        LiveProto.localAddresses(wifi, internet).forEach { mine.put(LiveProto.fmt(it, s.port)) }
        if (internet) s.stun(Prefs.liveStun(c))?.let { mine.put(LiveProto.fmt(it.address, it.port)) }
        val args = JSONObject().put("sid", LiveProto.hex(sid)).put("cands", mine)
            .put("fps", Prefs.liveFps(c)).put("side", Prefs.liveSide(c)).put("q", Prefs.liveJpeg(c)).put("_by", by)
        val r = try { Relay.callTool(server, token, "live_connect", args) } catch (e: Exception) { why = "sem internet"; close(); return false }
        val text = Relay.textOf(r)
        if (r.optBoolean("isError")) { why = if (text.contains("desconhecida")) "o outro aparelho precisa do KiwiRemote novo" else text.take(80); close(); return false }
        val info = try { JSONObject(text.substringAfter("LIVE ", "{}").lineSequence().first()) } catch (e: Exception) { JSONObject() }
        val arr = info.optJSONArray("cands") ?: JSONArray()
        val hosts = (0 until arr.length()).mapNotNull { LiveProto.parse(arr.optString(it)) }
            .filter { if (LiveProto.isLan(it.address)) wifi else internet }
        if (hosts.isEmpty()) { why = info.optString("why").ifEmpty { "o outro aparelho não passou um endereço que sirva" }; close(); return false }
        val start = SystemClock.elapsedRealtime()
        val hello = JSONObject().put("name", by.optString("name")).toString().toByteArray(Charsets.UTF_8)
        while (peer == null && SystemClock.elapsedRealtime() - start < 5000 && !closed) {
            for (h in hosts) s.send(LiveProto.HELLO, sid, hello, h)
            Thread.sleep(150)
        }
        val p = peer
        if (p == null) {
            why = if (internet) "a rede não deixou fechar a ligação direta" else "os dois não estão no mesmo Wi-Fi (ou a rede isola os aparelhos)"
            close(); return false
        }
        // confirma para o outro lado travar neste endereço
        for (k in 0 until 3) s.send(LiveProto.HELLO, sid, hello, p)
        route = if (LiveProto.isLan(p.address)) "wifi" else "internet"
        direct = true
        lastFrameAt = SystemClock.elapsedRealtime()
        Thread({
            while (!closed && direct) {
                sendAck()
                if (SystemClock.elapsedRealtime() - lastFrameAt > 6000) { direct = false; why = "a ligação direta caiu" }
                Thread.sleep(300)
            }
        }, "kiwiremote-live-keep").apply { isDaemon = true }.start()
        return true
    }

    /** Manda uma ação pela ligação direta. Devolve o resultado, ou null se não chegou (aí use a nuvem). */
    fun command(tool: String, args: JSONObject): JSONObject? {
        val p = peer ?: return null
        val s = sock ?: return null
        if (!direct) return null
        val id = LiveProto.hex(LiveProto.randomBytes(8))
        val slot = CountDownLatch(1) to arrayOfNulls<JSONObject>(1)
        results[id] = slot
        val body = JSONObject().put("id", id).put("tool", tool).put("args", args).toString().toByteArray(Charsets.UTF_8)
        if (body.size > 1150) { results.remove(id); return null }
        val start = SystemClock.elapsedRealtime()
        try {
            while (SystemClock.elapsedRealtime() - start < 4000 && direct) {
                s.send(LiveProto.CMD, sid, body, p)
                if (slot.first.await(if (tool == "type_text" || tool == "open_app") 1500L else 400L, TimeUnit.MILLISECONDS)) return slot.second[0]
            }
            // o comando pode ter rodado e só a resposta se perdeu: espera um pouco mais antes de desistir
            if (slot.first.await(3000, TimeUnit.MILLISECONDS)) return slot.second[0]
        } finally { results.remove(id) }
        return null
    }

    fun close() {
        if (closed) return
        closed = true
        val s = sock; val p = peer
        if (s != null && p != null) for (k in 0 until 2) s.send(LiveProto.BYE, sid, ByteArray(0), p)
        direct = false
        s?.close()
    }
}
