package com.kiwiremote.app

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.view.Gravity
import android.view.View
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView

/** Peças visuais simples (branco e amarelo) montadas em código. */
object Ui {
    const val BG = 0xFFFFFBEA.toInt()
    const val CARD = 0xFFFFFFFF.toInt()
    const val TEXT = 0xFF222222.toInt()
    const val MUTED = 0xFF6B6B6B.toInt()
    const val GREEN = 0xFF1E9E52.toInt()
    const val RED = 0xFFD93025.toInt()

    fun Context.dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    fun rounded(color: Int, radius: Float, stroke: Int = 0, strokeColor: Int = 0) = GradientDrawable().apply {
        setColor(color); cornerRadius = radius
        if (stroke > 0) setStroke(stroke, strokeColor)
    }

    fun text(c: Context, s: String, size: Float = 15f, color: Int = TEXT, bold: Boolean = false) = TextView(c).apply {
        text = s; textSize = size; setTextColor(color)
        if (bold) typeface = Typeface.DEFAULT_BOLD
        setPadding(0, c.dp(2), 0, c.dp(2))
    }

    fun button(c: Context, s: String, bg: Int = Star.YELLOW, fg: Int = TEXT, onClick: () -> Unit) = Button(c).apply {
        text = s; isAllCaps = false; textSize = 15f; setTextColor(fg)
        typeface = Typeface.DEFAULT_BOLD
        background = rounded(bg, c.dp(14).toFloat())
        setPadding(c.dp(16), c.dp(10), c.dp(16), c.dp(10))
        stateListAnimator = null
        setOnClickListener { onClick() }
    }

    fun card(c: Context) = LinearLayout(c).apply {
        orientation = LinearLayout.VERTICAL
        background = rounded(CARD, c.dp(20).toFloat(), c.dp(1), 0x22000000)
        setPadding(c.dp(16), c.dp(14), c.dp(16), c.dp(14))
        elevation = c.dp(2).toFloat()
    }

    fun lp(c: Context, top: Int = 12) = LinearLayout.LayoutParams(
        LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT
    ).apply { topMargin = c.dp(top) }

    fun row(c: Context) = LinearLayout(c).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }

    fun weight(c: Context, left: Int = 0) = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f).apply { leftMargin = c.dp(left) }

    /** A estrela desenhada, para o topo da tela. */
    class StarView(c: Context) : View(c) {
        private val bg = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Star.DARK }
        private val st = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Star.YELLOW }
        override fun onDraw(cv: Canvas) {
            val r = width / 2f
            cv.drawCircle(r, height / 2f, r, bg)
            cv.drawPath(Star.path(r, height / 2f + r * 0.05f, r * 0.6f), st)
        }
    }
}
