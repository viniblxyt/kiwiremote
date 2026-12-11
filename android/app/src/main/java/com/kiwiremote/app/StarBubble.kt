package com.kiwiremote.app

import android.animation.ValueAnimator
import android.content.Context
import android.content.Intent
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.widget.Toast
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.sin

/** A estrela do KiwiRemote e o desenho do logo, usados na bolinha, no app e no ícone. */
object Star {
    const val YELLOW = 0xFFFFC61A.toInt()
    const val LIGHT = 0xFFFFE47A.toInt()
    const val DEEP = 0xFFFF9F0A.toInt()
    const val DARK = 0xFF16161E.toInt()
    const val NAVY = 0xFF2B2B45.toInt()
    const val ORANGE = 0xFFFF7A00.toInt()

    fun path(cx: Float, cy: Float, outer: Float, inner: Float = outer * 0.45f): Path {
        val p = Path()
        for (i in 0 until 10) {
            val r = if (i % 2 == 0) outer else inner
            val a = -Math.PI / 2 + i * Math.PI / 5
            val x = cx + (r * cos(a)).toFloat()
            val y = cy + (r * sin(a)).toFloat()
            if (i == 0) p.moveTo(x, y) else p.lineTo(x, y)
        }
        p.close()
        return p
    }

    /** Pincel da estrela com degradê amarelo (de cima para baixo) e pontas arredondadas. */
    fun starPaint(top: Float, bottom: Float) = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        shader = LinearGradient(0f, top, 0f, bottom, intArrayOf(LIGHT, YELLOW, DEEP), floatArrayOf(0f, 0.55f, 1f), Shader.TileMode.CLAMP)
        style = Paint.Style.FILL_AND_STROKE
        strokeJoin = Paint.Join.ROUND
    }

    /**
     * Desenha o logo (estrela com degradê e as duas ondas de sinal) dentro do quadrado [l,t,l+s,t+s],
     * no mesmo desenho do ícone (viewport 108).
     */
    fun drawLogo(c: Canvas, l: Float, t: Float, s: Float, withWaves: Boolean = true, glow: Boolean = true) {
        val k = s / 108f
        fun x(v: Float) = l + v * k
        fun y(v: Float) = t + v * k
        if (glow) {
            val g = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                shader = RadialGradient(x(50f), y(58f), 34f * k, intArrayOf(0x59FFC61A, 0x00FFC61A), null, Shader.TileMode.CLAMP)
            }
            c.drawCircle(x(50f), y(58f), 34f * k, g)
        }
        val sp = starPaint(y(33f), y(83f)).apply { strokeWidth = 5f * k }
        c.drawPath(path(x(50f), y(58f), 25f * k), sp)
        if (withWaves) {
            val w = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                style = Paint.Style.STROKE; strokeWidth = 4f * k; strokeCap = Paint.Cap.ROUND; color = 0xE6FFFFFF.toInt()
            }
            c.drawArc(RectF(x(64f - 9f), y(42f - 9f), x(64f + 9f), y(42f + 9f)), -75f, 80f, false, w)
            w.color = 0x8CFFFFFF.toInt()
            c.drawArc(RectF(x(64f - 16f), y(42f - 16f), x(64f + 16f), y(42f + 16f)), -75f, 80f, false, w)
        }
    }

    /** Fundo do ícone: degradê azul-escuro. */
    fun bgPaint(l: Float, t: Float, s: Float) = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        shader = LinearGradient(l, t, l + s, t + s, NAVY, 0xFF121219.toInt(), Shader.TileMode.CLAMP)
    }

    fun parseColor(s: String?, fallback: Int = YELLOW): Int = try {
        if (s != null && Regex("^#[0-9a-fA-F]{6}$").matches(s)) Color.parseColor(s) else fallback
    } catch (e: Exception) { fallback }

    /** Texto escuro ou claro, o que ler melhor sobre a cor. */
    fun onColor(c: Int): Int {
        val lum = (0.299 * Color.red(c) + 0.587 * Color.green(c) + 0.114 * Color.blue(c)) / 255
        return if (lum > 0.6) 0xFF16161E.toInt() else Color.WHITE
    }
}

/**
 * A bolinha circular com a estrela. Arraste para mover, toque para abrir o app, segure para parar tudo.
 * Enquanto alguém controla, ganha um anel girando na cor de quem está controlando.
 */
class StarBubble(private val ctx: Context, private val wm: WindowManager) {

    private val density = ctx.resources.displayMetrics.density
    private val size = (60 * density).toInt()
    private var acting = false
    private var ringColor = Star.YELLOW
    private var pulse = 0f
    private var animator: ValueAnimator? = null

    private val view = object : View(ctx) {
        private val shadow = Paint(Paint.ANTI_ALIAS_FLAG)
        private val rim = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
        private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeCap = Paint.Cap.ROUND }
        private val shine = Paint(Paint.ANTI_ALIAS_FLAG)

        override fun onDraw(c: Canvas) {
            val cx = width / 2f; val cy = height / 2f
            val r = width / 2f - 6 * density
            val rc = ringColor
            if (acting) {
                shadow.shader = RadialGradient(cx, cy, r + 6 * density,
                    intArrayOf(Color.argb(150, Color.red(rc), Color.green(rc), Color.blue(rc)), Color.argb(0, Color.red(rc), Color.green(rc), Color.blue(rc))),
                    floatArrayOf(0.75f, 1f), Shader.TileMode.CLAMP)
                c.drawCircle(cx, cy, r + 6 * density, shadow)
            } else {
                shadow.shader = RadialGradient(cx, cy + 2 * density, r + 5 * density, intArrayOf(0x66000000, 0x00000000), floatArrayOf(0.75f, 1f), Shader.TileMode.CLAMP)
                c.drawCircle(cx, cy + 2 * density, r + 5 * density, shadow)
            }
            // corpo de vidro escuro
            c.drawCircle(cx, cy, r, Star.bgPaint(cx - r, cy - r, 2 * r))
            shine.shader = LinearGradient(0f, cy - r, 0f, cy, 0x33FFFFFF, 0x00FFFFFF, Shader.TileMode.CLAMP)
            c.drawOval(RectF(cx - r * 0.78f, cy - r * 0.92f, cx + r * 0.78f, cy + r * 0.1f), shine)
            rim.strokeWidth = 1.2f * density
            rim.color = 0x40FFFFFF
            c.drawCircle(cx, cy, r, rim)
            // estrela
            val s = r * 2f * 1.05f
            Star.drawLogo(c, cx - s * 50f / 108f, cy - s * 58f / 108f, s, withWaves = false, glow = false)
            // anel na cor de quem controla
            if (acting) {
                ring.color = rc
                ring.strokeWidth = 3f * density
                val rr = r + 1.5f * density
                c.drawArc(RectF(cx - rr, cy - rr, cx + rr, cy + rr), -90f + 360f * pulse, 300f, false, ring)
            }
        }
    }

    private val lp = WindowManager.LayoutParams(
        size, size,
        WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
        WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
        PixelFormat.TRANSLUCENT
    ).apply {
        gravity = Gravity.TOP or Gravity.START
        val sp = ctx.getSharedPreferences("kiwiremote", Context.MODE_PRIVATE)
        x = sp.getInt("bubble_x", (ctx.resources.displayMetrics.widthPixels - size - 4 * density).toInt())
        y = sp.getInt("bubble_y", (ctx.resources.displayMetrics.heightPixels * 0.35f).toInt())
    }

    init {
        var downX = 0f; var downY = 0f; var startX = 0; var startY = 0
        var moved = false; var longFired = false
        val longPress = Runnable {
            longFired = true
            view.performHapticFeedback(android.view.HapticFeedbackConstants.LONG_PRESS)
            RemoteService.stopAll(ctx)
            Toast.makeText(ctx, "KiwiRemote parado. Ninguém controla mais este celular.", Toast.LENGTH_LONG).show()
        }
        view.setOnTouchListener { _, e ->
            when (e.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    downX = e.rawX; downY = e.rawY; startX = lp.x; startY = lp.y
                    moved = false; longFired = false
                    view.animate().scaleX(0.9f).scaleY(0.9f).setDuration(90).start()
                    view.postDelayed(longPress, 900)
                }
                MotionEvent.ACTION_MOVE -> {
                    val dx = e.rawX - downX; val dy = e.rawY - downY
                    if (!moved && (abs(dx) > 12 * density || abs(dy) > 12 * density)) {
                        moved = true; view.removeCallbacks(longPress)
                    }
                    if (moved) {
                        lp.x = (startX + dx).toInt(); lp.y = (startY + dy).toInt()
                        try { wm.updateViewLayout(view, lp) } catch (_: Exception) {}
                    }
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    view.removeCallbacks(longPress)
                    view.animate().scaleX(1f).scaleY(1f).setDuration(120).start()
                    if (moved) {
                        snapToEdge()
                    } else if (!longFired && e.actionMasked == MotionEvent.ACTION_UP) {
                        ctx.startActivity(Intent(ctx, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                    }
                }
            }
            true
        }
        view.contentDescription = "KiwiRemote: toque para abrir, segure para parar tudo"
    }

    /** Ao soltar, a bolinha encosta na borda mais próxima. */
    private fun snapToEdge() {
        val w = ctx.resources.displayMetrics.widthPixels
        val target = if (lp.x + size / 2 < w / 2) (4 * density).toInt() else (w - size - 4 * density).toInt()
        ValueAnimator.ofInt(lp.x, target).apply {
            duration = 180
            addUpdateListener {
                lp.x = it.animatedValue as Int
                try { wm.updateViewLayout(view, lp) } catch (_: Exception) {}
            }
            start()
        }
        ctx.getSharedPreferences("kiwiremote", Context.MODE_PRIVATE).edit()
            .putInt("bubble_x", target).putInt("bubble_y", lp.y).apply()
    }

    fun show() { try { wm.addView(view, lp) } catch (_: Exception) {} }

    fun hide() {
        animator?.cancel()
        try { wm.removeView(view) } catch (_: Exception) {}
    }

    fun setActing(on: Boolean, color: Int = Star.YELLOW) {
        if (on == acting && color == ringColor) return
        ringColor = color
        if (on != acting) {
            acting = on
            animator?.cancel()
            if (on) {
                animator = ValueAnimator.ofFloat(0f, 1f).apply {
                    duration = 1400; repeatCount = ValueAnimator.INFINITE
                    addUpdateListener { pulse = it.animatedValue as Float; view.invalidate() }
                    start()
                }
            }
        }
        view.invalidate()
    }
}
