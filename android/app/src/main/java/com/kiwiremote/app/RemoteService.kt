package com.kiwiremote.app

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.SystemClock
import org.json.JSONArray
import org.json.JSONObject

/**
 * Serviço em primeiro plano (com notificação fixa) que mantém o KiwiRemote vivo,
 * busca comandos na ponte e executa pela acessibilidade.
 */
class RemoteService : Service() {

    companion object {
        @Volatile var running = false
        @Volatile var acting = false
        @Volatile var lastError: String? = null
        @Volatile var online = false
        /** Quem mandou o último comando (aparece no aviso, na bolinha e no app). */
        @Volatile var controller: Controller = Controller.DEFAULT
        /** A tela do app escuta mudanças de estado por aqui. */
        @Volatile var onChange: (() -> Unit)? = null

        private const val CHANNEL = "kiwiremote"
        private const val NOTIF_ID = 7
        const val ACTION_STOP = "com.kiwiremote.app.STOP"
        /** Vem da tela de configurações depois que o usuário permite a gravação de tela (vídeo fluido). */
        const val ACTION_PROJECT = "com.kiwiremote.app.PROJECT"

        @Volatile var self: RemoteService? = null

        /** Comando que chegou pela ligação direta (tela ao vivo). null = já está rodando (repetido). */
        fun runDirect(id: String, tool: String, args: JSONObject, who: Controller): JSONObject? {
            val s = self ?: return JSONObject().put("ok", false).put("text", "O KiwiRemote está desligado neste celular.")
            if (!running) return JSONObject().put("ok", false).put("text", "O KiwiRemote está desligado neste celular.")
            return s.exec(id, tool, args, who)
        }

        /** Alguém está vendo a tela ao vivo: mantém o aviso de quem controla. */
        fun liveTouch(who: Controller) {
            val s = self ?: return
            s.lastCommandAt = SystemClock.elapsedRealtime()
            s.setController(who)
            s.setActing(true)
        }

        fun start(c: Context) {
            Prefs.setEnabled(c, true)
            c.startForegroundService(Intent(c, RemoteService::class.java))
        }

        /** Botão de parar tudo: desliga na hora e avisa a ponte. */
        fun stopAll(c: Context) {
            Prefs.setEnabled(c, false)
            running = false
            acting = false
            c.stopService(Intent(c, RemoteService::class.java))
            val app = c.applicationContext
            Thread {
                try { Relay.app(Prefs.server(app), "off", Prefs.token(app), JSONObject()) } catch (_: Exception) {}
            }.start()
            Handler(Looper.getMainLooper()).post {
                KiwiAccessibility.instance?.refreshBubble()
                onChange?.invoke()
            }
        }
    }

    private val main = Handler(Looper.getMainLooper())
    private var worker: Thread? = null
    @Volatile private var lastCommandAt = 0L
    private val lock = Object()
    private val execLock = Object()

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        self = this
        val nm = getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel(CHANNEL, "KiwiRemote ligado", NotificationManager.IMPORTANCE_LOW).apply {
            description = "Aparece enquanto o controle remoto está ligado"
            setShowBadge(false)
        })
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopAll(this)
            return START_NOT_STICKY
        }
        if (!Prefs.enabled(this)) {
            stopSelf()
            return START_NOT_STICKY
        }
        if (intent != null && intent.action == ACTION_PROJECT) {
            val code = intent.getIntExtra("code", 0)
            @Suppress("DEPRECATION")
            val data: Intent? = intent.getParcelableExtra("data")
            if (data != null) {
                try {
                    startForeground(NOTIF_ID, buildNotification(),
                        ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE or ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
                    KiwiAccessibility.instance?.let { acc ->
                        val (w, h) = acc.imageSize()
                        Projection.start(this, code, data, w, h, resources.displayMetrics.densityDpi)
                    }
                } catch (e: Exception) {
                    lastError = "Não deu para ligar o vídeo fluido: ${e.message}"
                }
                refreshUi()
            }
        } else {
            startForeground(NOTIF_ID, buildNotification(),
                if (Projection.active) ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE or ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION
                else ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        }
        if (!running) {
            running = true
            worker = Thread({ loop() }, "kiwiremote-poll").also { it.start() }
            main.post {
                KiwiAccessibility.instance?.refreshBubble()
                onChange?.invoke()
            }
        }
        return START_STICKY
    }

    /** A gravação de tela parou (o usuário tocou em parar, ou o sistema encerrou). */
    fun projectionEnded() {
        main.post {
            if (!running) return@post
            try { startForeground(NOTIF_ID, buildNotification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE) } catch (_: Exception) {}
            onChange?.invoke()
        }
    }

    override fun onDestroy() {
        running = false
        acting = false
        online = false
        if (self === this) self = null
        LiveHost.stop()
        Projection.stop()
        synchronized(lock) { lock.notifyAll() }
        main.post {
            KiwiAccessibility.instance?.refreshBubble()
            onChange?.invoke()
        }
        super.onDestroy()
    }

    private fun buildNotification(): Notification {
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 1, Intent(this, RemoteService::class.java).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE)
        val text = when {
            acting -> controller.banner
            KiwiAccessibility.instance == null -> "Falta ligar a acessibilidade do KiwiRemote"
            !online -> "Ligado, tentando conectar à internet…"
            else -> "Ligado: quem tem o seu endereço MCP pode controlar este celular"
        }
        return Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_notify)
            .setContentTitle(if (acting) "★ KiwiRemote: controle em andamento" else "★ KiwiRemote ligado")
            .setContentText(text)
            .setOngoing(true)
            .setContentIntent(open)
            .setColor(if (acting) controller.color else Star.YELLOW)
            .addAction(Notification.Action.Builder(null, "PARAR TUDO", stop).build())
            .setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE)
            .build()
    }

    private fun refreshUi() {
        main.post {
            if (!running) return@post
            try { getSystemService(NotificationManager::class.java).notify(NOTIF_ID, buildNotification()) } catch (_: Exception) {}
            KiwiAccessibility.instance?.refreshBubble()
            onChange?.invoke()
        }
    }

    fun setActing(on: Boolean) {
        if (acting != on) { acting = on; refreshUi() }
    }

    fun setController(c: Controller) {
        if (c != controller) { controller = c; refreshUi() }
    }

    private val recentIds: LinkedHashMap<String, Boolean> = object : LinkedHashMap<String, Boolean>() {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<String, Boolean>?): Boolean = size > 200
    }
    private val recentResults: LinkedHashMap<String, JSONObject> = object : LinkedHashMap<String, JSONObject>() {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<String, JSONObject>?): Boolean = size > 6
    }

    /** Roda um comando uma vez só (a nuvem ou a ligação direta podem entregar o mesmo comando de novo). */
    private fun exec(id: String, tool: String, args: JSONObject, who: Controller): JSONObject? {
        synchronized(execLock) {
            val cached = recentResults[id]
            if (cached != null) return cached
            if (recentIds.containsKey(id)) return null
            recentIds[id] = true
            setController(who)
            setActing(true)
            val ov = KiwiAccessibility.instance?.overlay
            ov?.begin(who)
            val r = try { Executor.run(tool, args, who) } finally { ov?.end() }
            recentResults[id] = r
            lastCommandAt = SystemClock.elapsedRealtime()
            return r
        }
    }

    private fun loop() {
        var results = JSONArray()
        var failures = 0
        var lastHb = 0L
        while (running) {
            val token = Prefs.token(this)
            val server = Prefs.server(this)
            val acc = KiwiAccessibility.instance
            val (iw, ih) = acc?.imageSize() ?: (0 to 0)
            val links = JSONArray()
            Prefs.linked(this).filter { !it.direct }.forEach { links.put(it.channel) }
            val hb = JSONObject()
                .put("name", Prefs.name(this)).put("platform", "android")
                .put("w", iw).put("h", ih).put("links", links).put("acting", acting)
            // Enquanto alguém vê a tela pela nuvem, consulta mais rápido e só manda o sinal de vida a cada 4 s.
            val fast = Prefs.liveCloudFast(this)
            val nowHb = SystemClock.elapsedRealtime()
            val body = JSONObject()
            if (!fast || nowHb - lastHb > 4000) { body.put("hb", hb); lastHb = nowHb }
            if (results.length() > 0) body.put("results", results)
            var commands = JSONArray()
            try {
                val res = Relay.app(server, "poll", token, body)
                if (res.has("error")) throw Exception(res.optString("error"))
                results = JSONArray()
                commands = res.optJSONArray("commands") ?: JSONArray()
                res.optJSONArray("links_add")?.let { arr ->
                    for (i in 0 until arr.length()) {
                        val o = arr.getJSONObject(i)
                        Prefs.addLinked(this, Linked(o.getString("token"), o.optString("name", "aparelho"), o.optString("platform", "")))
                    }
                    if (arr.length() > 0) refreshUi()
                }
                failures = 0
                if (!online || lastError != null) { online = true; lastError = null; refreshUi() }
            } catch (e: Exception) {
                failures++
                lastError = e.message ?: "sem internet"
                if (online) { online = false; refreshUi() }
            }

            if (!running) break
            // A fila na nuvem pode demorar a refletir o que já foi feito: um comando repetido nunca roda de novo.
            val fresh = ArrayList<JSONObject>()
            synchronized(execLock) {
                for (i in 0 until commands.length()) {
                    val c = commands.optJSONObject(i) ?: continue
                    val id = c.optString("id")
                    if (id.isEmpty()) continue
                    val cached: JSONObject? = recentResults[id]
                    when {
                        cached != null -> results.put(JSONObject().put("id", id).put("result", cached))
                        recentIds.containsKey(id) -> {}
                        else -> fresh.add(c)
                    }
                }
            }
            if (fresh.isNotEmpty()) {
                for (c in fresh) {
                    if (!running) break
                    val id = c.getString("id")
                    val r = exec(id, c.optString("tool"), c.optJSONObject("args") ?: JSONObject(), Controller.from(c.optJSONObject("by"))) ?: continue
                    results.put(JSONObject().put("id", id).put("result", r))
                }
                continue // entrega os resultados na hora
            }
            if (results.length() > 0) continue

            val sinceCmd = SystemClock.elapsedRealtime() - lastCommandAt
            if (acting && sinceCmd > 6000) setActing(false)
            val wait = when {
                failures > 0 -> minOf(30000L, 3000L * failures)
                fast && sinceCmd < 15_000 -> 150L
                sinceCmd < 90_000 -> 700L
                else -> 10_000L
            }
            synchronized(lock) { if (running) lock.wait(wait) }
        }
    }
}

/** Executa uma ferramenta pedida pela IA (ou por outro aparelho) e devolve {ok, text, image?}. */
object Executor {
    private fun res(ok: Boolean, t: String) = JSONObject().put("ok", ok).put("text", t)

    fun run(tool: String, a: JSONObject, who: Controller = Controller.DEFAULT): JSONObject {
        val acc = KiwiAccessibility.instance
            ?: return res(false, "A acessibilidade do KiwiRemote está desligada neste celular. Peça para o usuário ligar em Configurações > Acessibilidade > KiwiRemote.")
        return try {
            if (tool == "batch") return batch(acc, a)
            val r = step(acc, tool, a, who)
            if (a.optBoolean("screenshot") && tool != "screenshot") withShot(acc, r) else r
        } catch (e: Exception) {
            res(false, "Erro no celular: ${e.message}")
        }
    }

    private fun step(acc: KiwiAccessibility, tool: String, a: JSONObject, who: Controller = Controller.DEFAULT): JSONObject = when (tool) {
        "screenshot" -> acc.screenshot(a)
        "live_connect" -> LiveHost.connect(acc, a, who)
        "get_ui" -> acc.getUi()
        "device_info" -> acc.deviceInfo()
        "tap" -> acc.tap(a)
        "swipe" -> acc.swipe(a)
        "scroll" -> acc.scroll(a)
        "type_text" -> acc.typeText(a)
        "press_key" -> acc.pressKey(a)
        "open_app" -> acc.openApp(a)
        "open_url" -> acc.openUrl(a)
        "list_apps" -> acc.listApps()
        "wait_for" -> acc.waitFor(a)
        "clipboard_set" -> acc.clipboardSet(a)
        "clipboard_get" -> acc.clipboardGet()
        "mouse_move" -> acc.pointTo(a)
        "wait" -> {
            val s = a.optDouble("seconds", 1.0).coerceIn(0.2, 10.0)
            Thread.sleep((s * 1000).toLong())
            res(true, "Esperei ${s}s.")
        }
        else -> res(false, "Ferramenta desconhecida no Android: $tool")
    }

    /** Junta um screenshot novo ao resultado de uma ação, depois de a tela assentar. */
    private fun withShot(acc: KiwiAccessibility, r: JSONObject): JSONObject {
        Thread.sleep(450)
        val shot = acc.screenshot()
        val out = JSONObject().put("ok", r.optBoolean("ok")).put("text", r.optString("text") + "\n" + shot.optString("text"))
        if (shot.has("image")) out.put("image", shot.getString("image"))
        return out
    }

    private fun batch(acc: KiwiAccessibility, a: JSONObject): JSONObject {
        val acts = a.optJSONArray("actions") ?: return res(false, "passe actions: uma lista de passos")
        val start = SystemClock.elapsedRealtime()
        val lines = StringBuilder()
        var allOk = true
        for (i in 0 until minOf(acts.length(), 20)) {
            val st = acts.optJSONObject(i) ?: JSONObject()
            val tool = st.optString("tool")
            if (tool == "batch" || tool == "screenshot") { lines.append("${i + 1}. $tool: não vale dentro de batch\n"); allOk = false; break }
            if (SystemClock.elapsedRealtime() - start > 44_000) { lines.append("${i + 1}. parei: o batch passou de 44 s\n"); allOk = false; break }
            val r = step(acc, tool, st)
            lines.append("${i + 1}. $tool: ${r.optString("text").lineSequence().firstOrNull() ?: ""}\n")
            if (!r.optBoolean("ok")) { allOk = false; lines.append("Parei no passo ${i + 1}.\n"); break }
            Thread.sleep(120)
        }
        val r = res(allOk, lines.toString().trim())
        return if (a.optBoolean("screenshot")) withShot(acc, r) else r
    }
}
