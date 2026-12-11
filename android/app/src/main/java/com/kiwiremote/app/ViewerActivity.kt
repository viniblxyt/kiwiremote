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

/** Controlar com o dedo um aparelho vinculado (por exemplo o PC) pela mesma ponte. */
class ViewerActivity : Activity() {

    private val exec = Executors.newSingleThreadExecutor()
    private lateinit var image: ImageView
    private lateinit var info: TextView
    private var bmp: Bitmap? = null
    private var token = ""
    private var platform = ""
    @Volatile private var live = true
    @Volatile private var visible = false
    @Volatile private var busy = false
    private var lastShot = 0L

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        token = intent.getStringExtra("token") ?: return finish()
        platform = intent.getStringExtra("platform") ?: ""
        val name = intent.getStringExtra("name") ?: "aparelho"
        window.statusBarColor = Star.DARK

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(Star.DARK)
        }
        val top = Ui.row(this).apply { setPadding(dp(12), dp(8), dp(12), dp(8)) }
        top.addView(Ui.text(this, "★ $name", 17f, Star.YELLOW, true), Ui.weight(this))
        val liveBtn = Ui.button(this, "Ao vivo: sim", 0xFF33333D.toInt(), 0xFFFFFFFF.toInt()) {}
        liveBtn.setOnClickListener { live = !live; liveBtn.text = if (live) "Ao vivo: sim" else "Ao vivo: não"; if (live) refresh() }
        top.addView(liveBtn)
        top.addView(Ui.button(this, "↻", Star.YELLOW) { refresh() }, LinearLayout.LayoutParams(dp(52), LinearLayout.LayoutParams.WRAP_CONTENT).apply { leftMargin = dp(6) })
        root.addView(top)

        info = Ui.text(this, "Carregando a tela…", 13f, 0xFFBBBBBB.toInt()).apply { setPadding(dp(12), 0, dp(12), dp(4)) }
        root.addView(info)

        image = ImageView(this).apply {
            scaleType = ImageView.ScaleType.FIT_CENTER
            setBackgroundColor(0xFF000000.toInt())
        }
        root.addView(image, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
        setupTouch()

        // Teclas rápidas
        val keys = if (platform == "windows")
            listOf("Enter" to "enter", "Esc" to "esc", "Tab" to "tab", "⌫" to "backspace", "Win" to "win", "Alt+Tab" to "alt+tab", "Ctrl+C" to "ctrl+c", "Ctrl+V" to "ctrl+v", "Ctrl+Z" to "ctrl+z", "↑" to "up", "↓" to "down")
        else listOf("Voltar" to "back", "Início" to "home", "Recentes" to "recents", "Notificações" to "notifications", "Enter" to "enter")
        val bar = LinearLayout(this).apply { setPadding(dp(8), dp(6), dp(8), dp(6)) }
        keys.forEach { (label, key) ->
            bar.addView(Ui.button(this, label, 0xFF33333D.toInt(), 0xFFFFFFFF.toInt()) { send("press_key", JSONObject().put("key", key)) },
                LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply { rightMargin = dp(6) })
        }
        root.addView(HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(bar) })

        // Digitar
        val typeRow = Ui.row(this).apply { setPadding(dp(8), 0, dp(8), dp(10)) }
        val input = EditText(this).apply {
            hint = "Digitar no ${name}…"; setSingleLine(); setTextColor(0xFFFFFFFF.toInt()); setHintTextColor(0xFF888888.toInt())
            background = Ui.rounded(0xFF2A2A31.toInt(), dp(12).toFloat()); setPadding(dp(12), dp(10), dp(12), dp(10))
            imeOptions = EditorInfo.IME_ACTION_SEND
        }
        val sendText = {
            val t = input.text.toString()
            if (t.isNotEmpty()) { send("type_text", JSONObject().put("text", t)); input.setText("") }
        }
        input.setOnEditorActionListener { _, _, _ -> sendText(); true }
        typeRow.addView(input, Ui.weight(this))
        typeRow.addView(Ui.button(this, "Enviar") { sendText() }, LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply { leftMargin = dp(8) })
        root.addView(typeRow)

        setContentView(root)
    }

    override fun onResume() {
        super.onResume()
        visible = true
        refresh()
        liveLoop()
    }

    override fun onPause() {
        super.onPause()
        visible = false
    }

    override fun onDestroy() {
        exec.shutdownNow()
        super.onDestroy()
    }

    private fun liveLoop() {
        image.postDelayed({
            if (!visible) return@postDelayed
            if (live && !busy && SystemClock.elapsedRealtime() - lastShot > 1500) refresh()
            liveLoop()
        }, 700)
    }

    private fun refresh() {
        if (busy) return
        busy = true
        exec.execute {
            try {
                val r = Relay.callTool(Prefs.server(this), token, "screenshot", JSONObject())
                val data = Relay.imageOf(r)
                val txt = Relay.textOf(r)
                if (data != null) {
                    val bytes = Base64.decode(data, Base64.DEFAULT)
                    val b = BitmapFactory.decodeByteArray(bytes, 0, bytes.size)
                    runOnUiThread {
                        bmp = b; image.setImageBitmap(b)
                        info.text = "Toque para clicar, arraste para mover, segure para toque longo."
                    }
                } else runOnUiThread { info.text = txt.ifEmpty { "Sem imagem." } }
            } catch (e: Exception) {
                runOnUiThread { info.text = "Não deu para ver a tela: ${e.message}" }
            } finally {
                lastShot = SystemClock.elapsedRealtime()
                busy = false
            }
        }
    }

    private fun send(tool: String, args: JSONObject) {
        info.text = "Enviando…"
        exec.execute {
            try {
                val r = Relay.callTool(Prefs.server(this), token, tool, args)
                val t = Relay.textOf(r)
                runOnUiThread { info.text = t.ifEmpty { "Pronto." } }
            } catch (e: Exception) {
                runOnUiThread { info.text = "Falhou: ${e.message}" }
            }
            Thread.sleep(400)
            runOnUiThread { lastShot = 0; refresh() }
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
        return ix.toDouble() to iy.toDouble()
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
                            if (held > 600) args.put("long_press", true)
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
