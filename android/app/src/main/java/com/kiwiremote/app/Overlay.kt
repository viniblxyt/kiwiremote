package com.kiwiremote.app

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.RectF
import android.graphics.Typeface
import android.os.Handler
import android.os.Looper
import android.text.TextUtils
import android.text.TextPaint
import android.view.Gravity
import android.view.View
import android.view.WindowManager
import android.view.animation.DecelerateInterpolator
import org.json.JSONObject
import kotlin.math.max

/** Quem está controlando: a IA (com o nome e a cor que ela escolheu) ou uma pessoa por outro aparelho. */
data class Controller(val kind: String, val name: String, val color: Int) {
    val isPerson get() = kind == "person"
    /** Texto do aviso no topo da tela. */
    val banner: String get() = when {
        name.isBlank() && isPerson -> "Uma pessoa está controlando seu dispositivo"
        name.isBlank() -> "A IA está controlando seu dispositivo"
        else -> "$name está controlando seu dispositivo"
    }
    /** Etiqueta curta ao lado do cursor. */
    val tag: String get() = name.ifBlank { if (isPerson) "Pessoa" else "IA" }

    companion object {
        val DEFAULT = Controller("ai", "", Star.YELLOW)
        fun from(o: JSONObject?): Controller {
            if (o == null) return DEFAULT
            val kind = if (o.optString("kind") == "person") "person" else "ai"
            val name = o.optString("name", "").replace(Regex("[\\p{Cntrl}]"), "").trim().take(30)
            val fallback = if (kind == "person") 0xFF3D8BFF.toInt() else Star.YELLOW
            return Controller(kind, name, Star.parseColor(o.optString("color", ""), fallback))
        }
    }
}

/**
 * Camada transparente por cima de tudo (não recebe toques) com:
 *  - o "mouse" de quem controla, na cor dele, que anda até onde vai tocar;
 *  - o aviso no topo "Fulano está controlando seu dispositivo".
 * Some sozinha alguns segundos depois do último comando.
 */
class Overlay(private val ctx: Context, private val wm: WindowManager) {

    private val main = Handler(Looper.getMainLooper())
    private val d = ctx.resources.displayMetrics.density
    private var added = false
    private var who = Controller.DEFAULT

    // posição do cursor em coordenadas reais da tela
    private var cx = -1f
    private var cy = -1f
    private var cursorAlpha = 0f
    private var bannerAlpha = 0f
    private var ripple = -1f
    private var rippleX = 0f
    private var rippleY = 0f
    private var pulse = 0f
    private var moveAnim: ValueAnimator? = null
    private var fadeAnim: ValueAnimator? = null
    private var pulseAnim: ValueAnimator? = null
    private var busy = 0
    private val offset = IntArray(2)

    private val statusBar: Int = run {
        val id = ctx.resources.getIdentifier("status_bar_height", "dimen", "android")
        if (id > 0) ctx.resources.getDimensionPixelSize(id) else (24 * d).toInt()
    }

    private val view = object : View(ctx) {
        val fill = Paint(Paint.ANTI_ALIAS_FLAG)
        val stroke = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeJoin = Paint.Join.ROUND }
        val text = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Typeface.DEFAULT_BOLD }
        val pill = Paint(Paint.ANTI_ALIAS_FLAG)
        val arrow = Path().apply {
            // seta de mouse clássica com a ponta em (0,0), em unidades de 1 dp
            moveTo(0f, 0f); lineTo(0f, 19f); lineTo(4.6f, 14.8f); lineTo(7.8f, 22f)
            lineTo(11f, 20.6f); lineTo(7.9f, 13.6f); lineTo(14f, 13.6f); close()
        }

        override fun onDraw(c: Canvas) {
            getLocationOnScreen(offset)
            val ox = offset[0].toFloat(); val oy = offset[1].toFloat()
            val col = who.color

            // aviso no topo
            if (bannerAlpha > 0f) {
                val a = (bannerAlpha * 255).toInt()
                text.textSize = 13f * d
                val maxW = width - 32 * d
                val label = TextUtils.ellipsize(who.banner, text, maxW - 44 * d, TextUtils.TruncateAt.END).toString()
                val tw = text.measureText(label)
                val w = tw + 44 * d
                val h = 32 * d
                val left = (width - w) / 2f
                val top = max(statusBar.toFloat() - oy, 0f) + 6 * d
                pill.color = Color.argb((a * 0.92f).toInt(), 22, 22, 30)
                val r = RectF(left, top, left + w, top + h)
                c.drawRoundRect(r, h / 2, h / 2, pill)
                stroke.color = Color.argb(a, Color.red(col), Color.green(col), Color.blue(col))
                stroke.strokeWidth = 1.5f * d
                c.drawRoundRect(r, h / 2, h / 2, stroke)
                // bolinha pulsando na cor de quem controla
                fill.color = Color.argb((a * (0.25f + 0.25f * pulse)).toInt(), Color.red(col), Color.green(col), Color.blue(col))
                c.drawCircle(left + 18 * d, top + h / 2, (6 + 3 * pulse) * d, fill)
                fill.color = Color.argb(a, Color.red(col), Color.green(col), Color.blue(col))
                c.drawCircle(left + 18 * d, top + h / 2, 5 * d, fill)
                text.color = Color.argb(a, 255, 255, 255)
                c.drawText(label, left + 32 * d, top + h / 2 - (text.descent() + text.ascent()) / 2, text)
            }

            // círculo de toque
            if (ripple >= 0f) {
                stroke.color = Color.argb(((1 - ripple) * 220).toInt(), Color.red(col), Color.green(col), Color.blue(col))
                stroke.strokeWidth = 3f * d
                c.drawCircle(rippleX - ox, rippleY - oy, (10 + 26 * ripple) * d, stroke)
                fill.color = Color.argb(((1 - ripple) * 90).toInt(), Color.red(col), Color.green(col), Color.blue(col))
                c.drawCircle(rippleX - ox, rippleY - oy, (10 + 26 * ripple) * d, fill)
            }

            // cursor
            if (cursorAlpha > 0f && cx >= 0) {
                val a = (cursorAlpha * 255).toInt()
                c.save()
                c.translate(cx - ox, cy - oy)
                c.scale(1.35f * d, 1.35f * d)
                fill.color = Color.argb(a / 3, 0, 0, 0)
                c.save(); c.translate(0.8f, 1.2f); c.drawPath(arrow, fill); c.restore()
                fill.color = Color.argb(a, Color.red(col), Color.green(col), Color.blue(col))
                c.drawPath(arrow, fill)
                stroke.color = Color.argb(a, 255, 255, 255)
                stroke.strokeWidth = 1.4f
                c.drawPath(arrow, stroke)
                c.restore()
                // etiqueta com o nome
                text.textSize = 11f * d
                val tag = TextUtils.ellipsize(who.tag, text, 120 * d, TextUtils.TruncateAt.END).toString()
                val tw = text.measureText(tag)
                val lx = cx - ox + 17 * d
                val ly = cy - oy + 24 * d
                val r = RectF(lx, ly, lx + tw + 14 * d, ly + 20 * d)
                pill.color = Color.argb(a, Color.red(col), Color.green(col), Color.blue(col))
                c.drawRoundRect(r, 10 * d, 10 * d, pill)
                val on = Star.onColor(col)
                text.color = Color.argb(a, Color.red(on), Color.green(on), Color.blue(on))
                c.drawText(tag, lx + 7 * d, ly + 10 * d - (text.descent() + text.ascent()) / 2, text)
            }
        }
    }

    private val lp = WindowManager.LayoutParams(
        WindowManager.LayoutParams.MATCH_PARENT, WindowManager.LayoutParams.MATCH_PARENT,
        WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
        WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE or WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
            WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
        PixelFormat.TRANSLUCENT
    ).apply {
        gravity = Gravity.TOP or Gravity.START
        layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
        title = "KiwiRemote cursor"
    }

    private fun ui(block: () -> Unit) {
        if (Looper.myLooper() == Looper.getMainLooper()) block() else main.post(block)
    }

    private fun ensureAdded() {
        if (added) return
        try { wm.addView(view, lp); added = true } catch (_: Exception) {}
        pulseAnim?.cancel()
        pulseAnim = ValueAnimator.ofFloat(0f, 1f, 0f).apply {
            duration = 1200; repeatCount = ValueAnimator.INFINITE
            addUpdateListener { pulse = it.animatedValue as Float; view.invalidate() }
            start()
        }
    }

    /** Começo de um comando: mostra o aviso com quem está controlando. */
    fun begin(c: Controller): Unit = ui {
        busy++
        who = c
        main.removeCallbacks(hideLater)
        ensureAdded()
        fade(1f, if (cx >= 0) 1f else 0f)
    }

    /** Fim de um comando: tudo some 6 s depois do último. */
    fun end(): Unit = ui {
        busy = max(0, busy - 1)
        if (busy == 0) {
            main.removeCallbacks(hideLater)
            main.postDelayed(hideLater, 6000)
        }
    }

    private val hideLater: Runnable = Runnable { if (busy == 0) fade(0f, 0f) { if (busy == 0) remove() } }

    private fun fade(banner: Float, cursor: Float, done: (() -> Unit)? = null) {
        fadeAnim?.cancel()
        val b0 = bannerAlpha; val c0 = cursorAlpha
        fadeAnim = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = 220
            addUpdateListener {
                val t = it.animatedValue as Float
                bannerAlpha = b0 + (banner - b0) * t
                cursorAlpha = c0 + (cursor - c0) * t
                view.invalidate()
            }
            if (done != null) addListener(object : android.animation.AnimatorListenerAdapter() {
                var cancelled = false
                override fun onAnimationCancel(animation: android.animation.Animator) { cancelled = true }
                override fun onAnimationEnd(animation: android.animation.Animator) { if (!cancelled) done() }
            })
            start()
        }
    }

    /**
     * Leva o cursor até (x,y) em coordenadas reais da tela. Bloqueia a thread que chamou
     * pelo tempo da animação, para o usuário ver para onde a IA vai antes do toque.
     */
    fun moveTo(x: Float, y: Float, ms: Long = 200, wait: Boolean = true) {
        ui {
            ensureAdded()
            moveAnim?.cancel()
            if (cx < 0) {
                // primeira vez: aparece perto do destino
                cx = x + 60 * d; cy = y + 90 * d
            }
            val x0 = cx; val y0 = cy
            cursorAlpha = max(cursorAlpha, 0.01f)
            if (cursorAlpha < 1f) fade(max(bannerAlpha, 1f), 1f)
            moveAnim = ValueAnimator.ofFloat(0f, 1f).apply {
                duration = ms
                interpolator = DecelerateInterpolator(1.6f)
                addUpdateListener {
                    val t = it.animatedValue as Float
                    cx = x0 + (x - x0) * t; cy = y0 + (y - y0) * t
                    view.invalidate()
                }
                start()
            }
        }
        if (wait && Looper.myLooper() != Looper.getMainLooper()) Thread.sleep(ms + 30)
    }

    /** Círculo que se expande no ponto do toque. */
    fun tapAt(x: Float, y: Float): Unit = ui {
        ensureAdded()
        rippleX = x; rippleY = y
        ValueAnimator.ofFloat(0f, 1f).apply {
            duration = 450
            addUpdateListener { ripple = it.animatedValue as Float; view.invalidate() }
            addListener(object : android.animation.AnimatorListenerAdapter() {
                override fun onAnimationEnd(animation: android.animation.Animator) { ripple = -1f; view.invalidate() }
            })
            start()
        }
    }

    /** Remove tudo na hora (por exemplo no PARAR TUDO). */
    fun remove(): Unit = ui {
        main.removeCallbacks(hideLater)
        moveAnim?.cancel(); fadeAnim?.cancel(); pulseAnim?.cancel()
        bannerAlpha = 0f; cursorAlpha = 0f; ripple = -1f; busy = 0; cx = -1f; cy = -1f
        if (added) { try { wm.removeView(view) } catch (_: Exception) {} }
        added = false
    }

    val controller: Controller get() = who
}
