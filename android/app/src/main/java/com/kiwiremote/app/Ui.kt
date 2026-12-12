package com.kiwiremote.app

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.content.res.ColorStateList
import android.view.Gravity
import android.view.View
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView

/** Peças visuais do app (tema escuro com amarelo), montadas em código. */
object Ui {
    const val BG = 0xFF0F0F15.toInt()
    const val CARD = 0xFF1A1A24.toInt()
    const val CARD2 = 0xFF262633.toInt()
    const val TEXT = 0xFFF5F5F8.toInt()
    const val MUTED = 0xFF9C9CB0.toInt()
    const val GREEN = 0xFF3DDC84.toInt()
    const val RED = 0xFFFF4D57.toInt()
    const val LINE = 0x1FFFFFFF

    fun Context.dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    fun rounded(color: Int, radius: Float, stroke: Int = 0, strokeColor: Int = 0) = GradientDrawable().apply {
        setColor(color); cornerRadius = radius
        if (stroke > 0) setStroke(stroke, strokeColor)
    }

    fun text(c: Context, s: String, size: Float = 15f, color: Int = TEXT, bold: Boolean = false) = TextView(c).apply {
        text = s; textSize = size; setTextColor(color)
        if (bold) typeface = Typeface.create("sans-serif-medium", Typeface.BOLD)
        setPadding(0, c.dp(2), 0, c.dp(2))
        setLineSpacing(0f, 1.1f)
    }

    fun button(c: Context, s: String, bg: Int = Star.YELLOW, fg: Int = 0xFF16161E.toInt(), onClick: () -> Unit) = Button(c).apply {
        text = s; isAllCaps = false; textSize = 15f; setTextColor(fg)
        typeface = Typeface.create("sans-serif-medium", Typeface.BOLD)
        background = RippleDrawable(ColorStateList.valueOf(0x33FFFFFF), rounded(bg, c.dp(14).toFloat()), null)
        setPadding(c.dp(14), c.dp(10), c.dp(14), c.dp(10))
        minHeight = c.dp(46); minimumHeight = c.dp(46)
        minWidth = c.dp(46); minimumWidth = c.dp(46)
        stateListAnimator = null
        setOnClickListener { onClick() }
    }

    fun secondary(c: Context, s: String, onClick: () -> Unit) = button(c, s, CARD2, TEXT, onClick)

    fun card(c: Context) = LinearLayout(c).apply {
        orientation = LinearLayout.VERTICAL
        background = rounded(CARD, c.dp(22).toFloat(), c.dp(1), LINE)
        setPadding(c.dp(18), c.dp(16), c.dp(18), c.dp(16))
    }

    fun lp(c: Context, top: Int = 12) = LinearLayout.LayoutParams(
        LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT
    ).apply { topMargin = c.dp(top) }

    fun row(c: Context) = LinearLayout(c).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }

    fun weight(c: Context, left: Int = 0) = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = c.dp(left) }

    fun wrap(c: Context, left: Int = 0) = LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply { leftMargin = c.dp(left) }

    /** Título de seção pequeno em maiúsculas. */
    fun label(c: Context, s: String) = text(c, s.uppercase(), 12f, MUTED, true).apply { letterSpacing = 0.08f }

    /** O logo do app: quadrado arredondado azul-escuro com a estrela e as ondas. */
    class LogoView(c: Context) : View(c) {
        override fun onDraw(cv: Canvas) {
            val s = minOf(width, height).toFloat()
            val r = RectF(0f, 0f, s, s)
            cv.save()
            val clip = android.graphics.Path().apply { addRoundRect(r, s * 0.28f, s * 0.28f, android.graphics.Path.Direction.CW) }
            cv.clipPath(clip)
            cv.drawRect(r, Star.bgPaint(0f, 0f, s))
            // o ícone usa a zona segura do centro (66 de 108): amplia um pouco
            val k = 1.35f
            Star.drawLogo(cv, -(s * k - s) / 2, -(s * k - s) / 2, s * k)
            cv.restore()
        }
    }

    /** Bolinha colorida (estado, ou a cor de quem controla). */
    class Dot(c: Context, var color: Int, val ring: Boolean = false) : View(c) {
        private val p = Paint(Paint.ANTI_ALIAS_FLAG)
        override fun onDraw(cv: Canvas) {
            val r = minOf(width, height) / 2f
            if (ring) {
                p.color = (color and 0x00FFFFFF) or 0x40000000
                cv.drawCircle(width / 2f, height / 2f, r, p)
                p.color = color
                cv.drawCircle(width / 2f, height / 2f, r * 0.55f, p)
            } else {
                p.color = color
                cv.drawCircle(width / 2f, height / 2f, r, p)
            }
        }
    }

    /** Faixa "Fulano está controlando seu dispositivo", com a cor de quem controla. */
    fun controllerPill(c: Context, who: Controller) = row(c).apply {
        background = rounded(0xFF121219.toInt(), c.dp(16).toFloat(), c.dp(2), who.color)
        setPadding(c.dp(12), c.dp(10), c.dp(14), c.dp(10))
        addView(Dot(c, who.color, true), LinearLayout.LayoutParams(c.dp(18), c.dp(18)))
        addView(text(c, who.banner, 14f, TEXT, true), weight(c, 10))
    }
}
