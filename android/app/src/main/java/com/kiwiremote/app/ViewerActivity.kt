package com.kiwiremote.app

import android.app.Activity
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Bundle
import android.os.SystemClock
import android.util.Base64
import android.view.MotionEvent
import android.view.View
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import com.kiwiremote.app.Ui.dp
import org.json.JSONObject
import java.util.concurrent.Executors
import kotlin.math.hypot
import kotlin.math.min

/**
 * Controlar com o dedo outro aparelho (o PC, ou outro celular) pela mesma ponte.
 * Cada comando leva o nome deste aparelho, para o outro mostrar "Fulano está controlando seu dispositivo".
 */
class ViewerActivity : Activity() {

    private val exec = Executors.newSingleThreadExecutor()
    private lateinit var image: ImageView
    private lateinit var info: TextView
    private lateinit var mode: TextView
    private var bmp: Bitmap? = null
    /** Tamanho da tela do outro aparelho na escala dos toques (pode ser maior que a imagem da prévia). */
    @Volatile private var stdW = 0
    @Volatile private var stdH = 0
    @Volatile private var client: LiveClient? = null
    @Volatile private var nextDirectTry = 0L
    @Volatile private var frames = 0
    @Volatile private var fps = 0
    private var loopThread: Thread? = null
    private var token = ""
    private var server = ""
    private var platform = ""
    @Volatile private var live = true
    @Volatile private var visible = false
    @Volatile private var busy = false
    @Volatile private var lastShot = 0L
    private var rightClick = false

    private val chipBg = 0xFF262633.toInt()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        token = intent.getStringExtra("token") ?: return finish()
        server = intent.getStringExtra("server")?.ifEmpty { null } ?: Prefs.server(this)
        platform = intent.getStringExtra("platform") ?: ""
        val name = intent.getStringExtra("name") ?: "aparelho"
        window.statusBarColor = Ui.BG
        window.navigationBarColor = Ui.BG
        val win = platform == "windows"

        val root = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setBackgroundColor(Ui.BG) }

        // barra de cima: voltar, nome (uma linha só), atualizar e ajustes.
        // O nome nunca quebra em várias linhas: em telas com fonte ou exibição maior (ex.: Redmi/HyperOS)
        // ele ficava sem largura e empurrava a tela para baixo, deixando só os botões no meio.
        val top = Ui.row(this).apply { setPadding(dp(8), dp(8), dp(8), dp(4)) }
        top.addView(chip("←") { finish() }, Ui.wrap(this))
        val t = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(10), 0, dp(4), 0) }
        t.addView(oneLine(Ui.text(this, (if (win) "💻 " else "📱 ") + name, 17f, Ui.TEXT, true)), full())
        t.addView(oneLine(Ui.text(this, "Lá aparece: ${Prefs.name(this)} está controlando", 11f, Ui.MUTED)), full())
        top.addView(t, Ui.weight(this))
        top.addView(chip("↻") { lastShot = 0; nextDirectTry = 0; refresh() }, Ui.wrap(this, 6))
        top.addView(chip("⚙") { startActivity(android.content.Intent(this, LiveSettingsActivity::class.java)) }, Ui.wrap(this, 6))
        root.addView(top, full())

        // segunda linha: modo da tela (direta/nuvem, fps) e o botão Ao vivo/Pausado
        val modeRow = Ui.row(this).apply { setPadding(dp(14), 0, dp(8), dp(6)) }
        mode = oneLine(Ui.text(this, "", 11f, Ui.MUTED))
        modeRow.addView(mode, Ui.weight(this))
        val liveBtn = chip("● Ao vivo") {}
        liveBtn.setOnClickListener {
            live = !live
            liveBtn.text = if (live) "● Ao vivo" else "○ Pausado"
            if (!live) { val c = client; client = null; if (c != null) Thread { c.close() }.start(); mode.text = "Pausado" }
            else nextDirectTry = 0
        }
        modeRow.addView(liveBtn, Ui.wrap(this, 6))
        root.addView(modeRow, full())

        image = ImageView(this).apply {
            scaleType = ImageView.ScaleType.FIT_CENTER
            setBackgroundColor(0xFF000000.toInt())
        }
        root.addView(image, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
        setupTouch()

        info = Ui.text(this, "Carregando a tela…", 12f, Ui.MUTED).apply { setPadding(dp(12), dp(6), dp(12), dp(2)) }
        root.addView(info, full())

        // atalhos
        val bar = LinearLayout(this).apply { setPadding(dp(8), dp(4), dp(8), dp(4)) }
        fun key(label: String, k: String) = bar.addView(chip(label) { send("press_key", JSONObject().put("key", k)) }, Ui.wrap(this, 6))
        if (win) {
            val rc = chip("Clique: esquerdo") {}
            rc.setOnClickListener { rightClick = !rightClick; rc.text = if (rightClick) "Clique: DIREITO" else "Clique: esquerdo" }
            bar.addView(rc, Ui.wrap(this))
        }
        bar.addView(chip("▲ Rolar") { send("scroll", JSONObject().put("direction", "up").put("amount", 3)) }, Ui.wrap(this, if (win) 6 else 0))
        bar.addView(chip("▼ Rolar") { send("scroll", JSONObject().put("direction", "down").put("amount", 3)) }, Ui.wrap(this, 6))
        if (win) {
            listOf("Enter" to "enter", "Esc" to "esc", "Tab" to "tab", "⌫" to "backspace", "Win" to "win", "Alt+Tab" to "alt+tab",
                "Ctrl+C" to "ctrl+c", "Ctrl+V" to "ctrl+v", "Ctrl+Z" to "ctrl+z", "Win+D" to "win+d", "↑" to "up", "↓" to "down", "←" to "left", "→" to "right")
                .forEach { (l, k) -> key(l, k) }
        } else {
            listOf("Voltar" to "back", "Início" to "home", "Recentes" to "recents", "Notificações" to "notifications", "Enter" to "enter")
                .forEach { (l, k) -> key(l, k) }
        }
        root.addView(HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(bar) }, full())

        // digitar
        val typeRow = Ui.row(this).apply { setPadding(dp(8), dp(4), dp(8), dp(10)) }
        val input = EditText(this).apply {
            hint = "Digitar no $name…"; setSingleLine(); setTextColor(Ui.TEXT); setHintTextColor(0xFF777788.toInt())
            background = Ui.rounded(0xFF1A1A24.toInt(), dp(14).toFloat(), dp(1), Ui.LINE); setPadding(dp(12), dp(10), dp(12), dp(10))
            imeOptions = EditorInfo.IME_ACTION_SEND
        }
        fun sendText(enter: Boolean) {
            val s = input.text.toString()
            if (s.isNotEmpty() || enter) { send("type_text", JSONObject().put("text", s).put("enter", enter)); input.setText("") }
        }
        input.setOnEditorActionListener { _, _, _ -> sendText(false); true }
        typeRow.addView(input, Ui.weight(this))
        typeRow.addView(Ui.button(this, "Enviar") { sendText(false) }, Ui.wrap(this, 8))
        typeRow.addView(Ui.secondary(this, "↵") { sendText(true) }, Ui.wrap(this, 6))
        root.addView(typeRow, full())

        setContentView(root)
    }

    private fun chip(label: String, onClick: () -> Unit) = Ui.button(this, label, chipBg, Ui.TEXT, onClick).apply {
        textSize = 13f; minHeight = dp(38); minimumHeight = dp(38); minWidth = dp(40); minimumWidth = dp(40)
        setPadding(dp(12), dp(6), dp(12), dp(6)); setSingleLine(); maxLines = 1
    }

    private fun <T : TextView> oneLine(v: T): T = v.apply {
        setSingleLine(); maxLines = 1; ellipsize = android.text.TextUtils.TruncateAt.END
    }

    private fun full() = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)

    override fun onResume() {
        super.onResume()
        visible = true
        nextDirectTry = 0
        val t = Thread({ mainLoop() }, "kiwiremote-viewer")
        loopThread = t
        t.start()
        fpsLoop()
    }

    override fun onPause() {
        super.onPause()
        visible = false
        loopThread?.interrupt()
        loopThread = null
        val c = client
        client = null
        if (c != null) Thread { c.close() }.start()
    }

    override fun onDestroy() {
        exec.shutdownNow()
        super.onDestroy()
    }

    /**
     * Tela ao vivo: tenta a ligação direta (Wi-Fi ou internet, conforme as configurações); se não fechar,
     * pega a tela pela nuvem em sequência, sem pausa, e tenta o direto de novo a cada 30 s.
     */
    private fun mainLoop() {
        val me = Thread.currentThread()
        while (visible && loopThread === me) {
            try {
                if (!live) { Thread.sleep(300); continue }
                val c = client
                if (c != null && c.direct) { Thread.sleep(250); continue }
                if (c != null) { client = null; c.close(); setMode("Pela nuvem · ${c.why}") }
                val now = SystemClock.elapsedRealtime()
                if (now >= nextDirectTry && (Prefs.liveWifi(this) || Prefs.liveInternet(this))) {
                    nextDirectTry = now + 30_000
                    setMode("Tentando ligação direta…")
                    val n = LiveClient(this, server, token, by()) { data, sw, sh -> if (live) onFrame(data, sw, sh) }
                    val ok = try { n.connect() } catch (e: InterruptedException) { n.close(); break }
                    if (ok && visible && loopThread === me) {
                        client = n
                        setMode(if (n.route == "wifi") "Ao vivo direto pelo Wi-Fi" else "Ao vivo direto pela internet")
                        continue
                    }
                    n.close()
                    setMode("Pela nuvem · ${n.why}")
                }
                if (!busy) refresh(true)
                val gap = if (Prefs.liveCloudFast(this)) 60L else 1200L
                Thread.sleep(gap)
            } catch (e: InterruptedException) {
                break
            } catch (e: Exception) {
                try { Thread.sleep(1000) } catch (_: InterruptedException) { break }
            }
        }
    }

    private fun setMode(s: String) = runOnUiThread { mode.text = s }

    private fun fpsLoop() {
        image.postDelayed({
            if (!visible) return@postDelayed
            fps = frames; frames = 0
            val c = client
            if (c != null && c.direct) mode.text = (if (c.route == "wifi") "Ao vivo direto pelo Wi-Fi" else "Ao vivo direto pela internet") + " · $fps quadros/s"
            fpsLoop()
        }, 1000)
    }

    private fun onFrame(data: ByteArray, sw: Int, sh: Int) {
        val b = BitmapFactory.decodeByteArray(data, 0, data.size) ?: return
        frames++
        runOnUiThread {
            stdW = sw; stdH = sh
            bmp = b; image.setImageBitmap(b)
        }
    }

    /** Quem aparece no outro aparelho como controlando. */
    private fun by() = JSONObject().put("name", Prefs.name(this))

    private fun show(r: JSONObject, fallback: String) {
        val data = Relay.imageOf(r)
        val txt = Relay.textOf(r)
        val b = data?.let { val bytes = Base64.decode(it, Base64.DEFAULT); BitmapFactory.decodeByteArray(bytes, 0, bytes.size) }
        val esc = Regex("escala (\\d+)x(\\d+)").find(txt)
        if (b != null) frames++
        runOnUiThread {
            if (b != null) {
                bmp = b; image.setImageBitmap(b)
                if (esc != null) { stdW = esc.groupValues[1].toInt(); stdH = esc.groupValues[2].toInt() } else { stdW = b.width; stdH = b.height }
            }
            val first = txt.lineSequence().firstOrNull()?.takeIf { !it.startsWith("Screenshot ") }
            info.text = if (r.optBoolean("isError")) "⚠ $txt" else first ?: fallback
        }
    }

    /** Pega a tela pela nuvem. inline = já está na thread da tela ao vivo. */
    private fun refresh(inline: Boolean = false) {
        if (busy) return
        val c = client
        if (c != null && c.direct) return
        busy = true
        val job = Runnable {
            try {
                val args = JSONObject().put("_by", by())
                if (Prefs.liveCloudFast(this)) args.put("max_side", Prefs.liveSide(this)).put("quality", Prefs.liveJpeg(this))
                val r = Relay.callTool(server, token, "screenshot", args)
                show(r, if (platform == "windows") "Toque = clique, arraste = arrastar, segure = clique direito." else "Toque para tocar, arraste para deslizar, segure para toque longo.")
            } catch (e: Exception) {
                runOnUiThread { info.text = "Não deu para ver a tela: ${e.message}" }
            } finally {
                lastShot = SystemClock.elapsedRealtime()
                busy = false
            }
        }
        if (inline) job.run() else exec.execute(job)
    }

    /** Manda a ação: pela ligação direta quando ela está aberta; senão pela nuvem, já pedindo a tela nova de volta. */
    private fun send(tool: String, args: JSONObject) {
        info.text = "Enviando…"
        exec.execute {
            val c = client
            if (c != null && c.direct) {
                val r = c.command(tool, args)
                if (r != null) {
                    runOnUiThread { info.text = if (r.optBoolean("ok")) "Pronto." else "⚠ " + r.optString("text").lineSequence().firstOrNull() }
                    return@execute
                }
            }
            busy = true
            try {
                val a = args.put("_by", by()).put("screenshot", true)
                if (Prefs.liveCloudFast(this)) a.put("max_side", Prefs.liveSide(this)).put("quality", Prefs.liveJpeg(this))
                val r = Relay.callTool(server, token, tool, a)
                show(r, "Pronto.")
            } catch (e: Exception) {
                runOnUiThread { info.text = "Falhou: ${e.message}" }
            } finally {
                lastShot = SystemClock.elapsedRealtime()
                busy = false
            }
        }
    }

    /** Converte o toque na tela deste celular para as coordenadas da imagem do outro aparelho. */
    private fun toImage(x: Float, y: Float): Pair<Double, Double>? {
        val b = bmp ?: return null
        val vw = image.width.toFloat(); val vh = image.height.toFloat()
        val s = min(vw / b.width, vh / b.height)
        val ox = (vw - b.width * s) / 2; val oy = (vh - b.height * s) / 2
        val ix = (x - ox) / s; val iy = (y - oy) / s
        if (ix < 0 || iy < 0 || ix > b.width || iy > b.height) return null
        // a prévia pode vir menor que a tela: os toques vão na escala padrão do outro aparelho
        val kx = if (stdW > 0) stdW.toDouble() / b.width else 1.0
        val ky = if (stdH > 0) stdH.toDouble() / b.height else 1.0
        return ix * kx to iy * ky
    }

    private fun setupTouch() {
        var dx = 0f; var dy = 0f; var t0 = 0L
        image.setOnTouchListener { _: View, e: MotionEvent ->
            when (e.actionMasked) {
                MotionEvent.ACTION_DOWN -> { dx = e.x; dy = e.y; t0 = SystemClock.elapsedRealtime() }
                MotionEvent.ACTION_UP -> {
                    val held = SystemClock.elapsedRealtime() - t0
                    val a = toImage(dx, dy)
                    if (a != null) {
                        if (hypot(e.x - dx, e.y - dy) < dp(14)) {
                            val args = JSONObject().put("x", a.first).put("y", a.second)
                            if (platform == "windows") {
                                if (rightClick || held > 600) args.put("button", "right")
                            } else if (held > 600) args.put("long_press", true)
                            send("tap", args)
                        } else {
                            val b = toImage(e.x, e.y) ?: a
                            send("swipe", JSONObject().put("x1", a.first).put("y1", a.second)
                                .put("x2", b.first).put("y2", b.second).put("duration_ms", held.coerceIn(120, 1500)))
                        }
                    }
                }
            }
            true
        }
    }
}
