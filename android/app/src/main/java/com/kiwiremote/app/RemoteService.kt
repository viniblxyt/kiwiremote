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
        /** A tela do app escuta mudanças de estado por aqui. */
        @Volatile var onChange: (() -> Unit)? = null

        private const val CHANNEL = "kiwiremote"
        private const val NOTIF_ID = 7
        const val ACTION_STOP = "com.kiwiremote.app.STOP"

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

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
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
        startForeground(NOTIF_ID, buildNotification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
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

    override fun onDestroy() {
        running = false
        acting = false
        online = false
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
            acting -> "A IA está usando este celular agora"
            KiwiAccessibility.instance == null -> "Falta ligar a acessibilidade do KiwiRemote"
            !online -> "Ligado, tentando conectar à internet…"
            else -> "Ligado: quem tem o seu endereço MCP pode controlar este celular"
        }
        return Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_notify)
            .setContentTitle(if (acting) "★ KiwiRemote agindo" else "★ KiwiRemote ligado")
            .setContentText(text)
            .setOngoing(true)
            .setContentIntent(open)
            .setColor(Star.YELLOW)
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

    private fun setActing(on: Boolean) {
        if (acting != on) { acting = on; refreshUi() }
    }

    private fun loop() {
        var results = JSONArray()
        var failures = 0
        while (running) {
            val token = Prefs.token(this)
            val server = Prefs.server(this)
            val acc = KiwiAccessibility.instance
            val (iw, ih) = acc?.imageSize() ?: (0 to 0)
            val links = JSONArray()
            Prefs.linked(this).forEach { links.put(it.channel) }
            val hb = JSONObject()
                .put("name", Prefs.name(this)).put("platform", "android")
                .put("w", iw).put("h", ih).put("links", links).put("acting", acting)
            val body = JSONObject().put("hb", hb)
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
            if (commands.length() > 0) {
                setActing(true)
                for (i in 0 until commands.length()) {
                    if (!running) break
                    val c = commands.getJSONObject(i)
                    val r = Executor.run(c.optString("tool"), c.optJSONObject("args") ?: JSONObject())
                    results.put(JSONObject().put("id", c.getString("id")).put("result", r))
                }
                lastCommandAt = SystemClock.elapsedRealtime()
                continue // entrega os resultados na hora
            }

            val sinceCmd = SystemClock.elapsedRealtime() - lastCommandAt
            if (acting && sinceCmd > 6000) setActing(false)
            val wait = when {
                failures > 0 -> minOf(30000L, 3000L * failures)
                sinceCmd < 90_000 -> 700L
                else -> 10_000L
            }
            synchronized(lock) { if (running) lock.wait(wait) }
        }
    }
}

/** Executa uma ferramenta pedida pela IA (ou por outro aparelho) e devolve {ok, text, image?}. */
object Executor {
    fun run(tool: String, a: JSONObject): JSONObject {
        val acc = KiwiAccessibility.instance
            ?: return JSONObject().put("ok", false).put("text", "A acessibilidade do KiwiRemote está desligada neste celular. Peça para o usuário ligar em Configurações > Acessibilidade > KiwiRemote.")
        return try {
            when (tool) {
                "screenshot" -> acc.screenshot()
                "get_ui" -> acc.getUi()
                "tap" -> acc.tap(a)
                "swipe" -> acc.swipe(a)
                "scroll" -> acc.scroll(a)
                "type_text" -> acc.typeText(a)
                "press_key" -> acc.pressKey(a)
                "open_app" -> acc.openApp(a)
                "list_apps" -> acc.listApps()
                "mouse_move" -> JSONObject().put("ok", false).put("text", "mouse_move só existe no Windows.")
                else -> JSONObject().put("ok", false).put("text", "Ferramenta desconhecida no Android: $tool")
            }
        } catch (e: Exception) {
            JSONObject().put("ok", false).put("text", "Erro no celular: ${e.message}")
        }
    }
}
