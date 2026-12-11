package com.kiwiremote.app

import android.animation.ValueAnimator
import android.content.Context
import android.content.Intent
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.widget.Toast
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.sin

/** Desenha a estrela amarela de 5 pontas do KiwiRemote. */
object Star {
    fun path(cx: Float, cy: Float, outer: Float, inner: Float = outer * 0.42f): Path {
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
    const val YELLOW = 0xFFFFC61A.toInt()
    const val DARK = 0xFF1E1E24.toInt()
    const val ORANGE = 0xFFFF7A00.toInt()
}

/** A bolinha circular com a estrela. Arraste para mover, toque para abrir o app, segure para parar tudo. */
class StarBubble(private val ctx: Context, private val wm: WindowManager) {

    private val density = ctx.resources.displayMetrics.density
    private val size = (54 * density).toInt()
    private var acting = false
    private var pulse = 0f
    private var animator: ValueAnimator? = null

    private val view = object : View(ctx) {
        private val bg = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Star.DARK }
        private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
        private val star = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Star.YELLOW }
        private val glow = Paint(Paint.ANTI_ALIAS_FLAG)

        override fun onDraw(c: Canvas) {
            val cx = width / 2f; val cy = height / 2f
            val r = width / 2f - 3 * density
            if (acting) {
                glow.color = Color.argb((90 * (1 - pulse)).toInt() + 40, 255, 122, 0)
                c.drawCircle(cx, cy, r + 2 * density * pulse, glow)
            }
            c.drawCircle(cx, cy, r - 2 * density, bg)
            ring.strokeWidth = (if (acting) 3.5f else 2f) * density
            ring.color = if (acting) Star.ORANGE else Star.YELLOW
            c.drawCircle(cx, cy, r - 2 * density, ring)
            c.drawPath(Star.path(cx, cy + density, r * 0.55f), star)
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
        x = sp.getInt("bubble_x", (ctx.resources.displayMetrics.widthPixels - size - 8 * density).toInt())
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
                    if (moved) {
                        ctx.getSharedPreferences("kiwiremote", Context.MODE_PRIVATE).edit()
                            .putInt("bubble_x", lp.x).putInt("bubble_y", lp.y).apply()
                    } else if (!longFired && e.actionMasked == MotionEvent.ACTION_UP) {
                        ctx.startActivity(Intent(ctx, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                    }
                }
            }
            true
        }
        view.contentDescription = "KiwiRemote: toque para abrir, segure para parar tudo"
    }

    fun show() { try { wm.addView(view, lp) } catch (_: Exception) {} }

    fun hide() {
        animator?.cancel()
        try { wm.removeView(view) } catch (_: Exception) {}
    }

    fun setActing(on: Boolean) {
        if (on == acting) return
        acting = on
        animator?.cancel()
        if (on) {
            animator = ValueAnimator.ofFloat(0f, 1f).apply {
                duration = 700; repeatCount = ValueAnimator.INFINITE; repeatMode = ValueAnimator.REVERSE
                addUpdateListener { pulse = it.animatedValue as Float; view.invalidate() }
                start()
            }
        }
        view.invalidate()
    }
}
