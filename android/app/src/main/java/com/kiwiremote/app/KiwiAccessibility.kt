package com.kiwiremote.app

import android.accessibilityservice.AccessibilityService
import android.accessibilityservice.GestureDescription
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Path
import android.graphics.Rect
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.util.Base64
import android.view.Display
import android.view.WindowManager
import android.view.accessibility.AccessibilityEvent
import android.view.accessibility.AccessibilityNodeInfo
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/**
 * Serviço de acessibilidade: é ele que vê a tela, toca, arrasta e digita.
 * Só age quando o controle remoto está ligado no app (RemoteService rodando).
 */
class KiwiAccessibility : AccessibilityService() {

    companion object {
        @Volatile var instance: KiwiAccessibility? = null
        const val MAX_SIDE = 1280f
    }

    private val main = Handler(Looper.getMainLooper())
    private var bubble: StarBubble? = null
    var overlay: Overlay? = null
        private set
    @Volatile var foregroundPackage: String = ""

    override fun onServiceConnected() {
        instance = this
        overlay = Overlay(this, getSystemService(WINDOW_SERVICE) as WindowManager)
        main.post { refreshBubble() }
    }

    override fun onAccessibilityEvent(event: AccessibilityEvent?) {
        if (event?.eventType == AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED) {
            event.packageName?.toString()?.let { if (it != packageName) foregroundPackage = it }
        }
    }

    override fun onInterrupt() {}

    override fun onDestroy() {
        instance = null
        main.post { removeBubble(); overlay?.remove() }
        super.onDestroy()
    }

    override fun onUnbind(intent: Intent?): Boolean {
        instance = null
        main.post { removeBubble(); overlay?.remove() }
        return super.onUnbind(intent)
    }

    // ---------- bolinha da estrela ----------

    /** Mostra a bolinha quando o controle está ligado; tira quando está desligado. */
    fun refreshBubble() {
        if (RemoteService.running) {
            if (bubble == null) {
                bubble = StarBubble(this, getSystemService(WINDOW_SERVICE) as WindowManager).also { it.show() }
            }
            bubble?.setActing(RemoteService.acting, RemoteService.controller.color)
        } else {
            removeBubble()
            overlay?.remove()
        }
    }

    private fun removeBubble() {
        bubble?.hide()
        bubble = null
    }

    // ---------- tela e coordenadas ----------

    fun screenSize(): Pair<Int, Int> {
        val wm = getSystemService(WINDOW_SERVICE) as WindowManager
        val b = wm.maximumWindowMetrics.bounds
        return b.width() to b.height()
    }

    /** Fator entre a imagem do screenshot e a tela real. */
    fun scale(): Float {
        val (w, h) = screenSize()
        return min(1f, MAX_SIDE / max(w, h))
    }

    fun imageSize(): Pair<Int, Int> {
        val (w, h) = screenSize()
        val s = scale()
        return (w * s).roundToInt() to (h * s).roundToInt()
    }

    private fun toReal(v: Double) = (v / scale()).toFloat()
    private fun toImg(v: Int) = (v * scale()).roundToInt()

    // ---------- comandos ----------

    /**
     * Screenshot para a IA ou para a prévia. max_side e quality (opcionais) devolvem uma imagem menor;
     * as coordenadas dos toques continuam na escala padrão (imageSize), e o texto diz isso.
     */
    fun screenshot(a: JSONObject = JSONObject()): JSONObject {
        val first = screenshotOnce(a)
        if (first.optBoolean("ok") || first.optString("text").indexOf("seguidos") < 0) return first
        Thread.sleep(450)
        return screenshotOnce(a)
    }

    @Volatile private var lastCaptureError: String? = null

    /** Captura a tela inteira (resolução real). Devolve null se não deu; o motivo fica em lastCaptureError. */
    fun captureBitmap(): Bitmap? {
        val latch = CountDownLatch(1)
        var bmp: Bitmap? = null
        var err: String? = null
        val exec = Executors.newSingleThreadExecutor()
        try {
            takeScreenshot(Display.DEFAULT_DISPLAY, exec, object : TakeScreenshotCallback {
                override fun onSuccess(result: ScreenshotResult) {
                    try {
                        val hw = Bitmap.wrapHardwareBuffer(result.hardwareBuffer, result.colorSpace)
                        bmp = hw?.copy(Bitmap.Config.ARGB_8888, false)
                        hw?.recycle()
                        result.hardwareBuffer.close()
                    } catch (e: Exception) { err = e.message }
                    latch.countDown()
                }
                override fun onFailure(errorCode: Int) {
                    err = when (errorCode) {
                        ERROR_TAKE_SCREENSHOT_INTERVAL_TIME_SHORT -> "screenshots muito seguidos, espere um instante"
                        ERROR_TAKE_SCREENSHOT_SECURE_WINDOW -> "esta tela é protegida (por exemplo app de banco ou senha) e o Android não deixa capturar"
                        else -> "falha ao capturar a tela (código $errorCode)"
                    }
                    latch.countDown()
                }
            })
            latch.await(6, TimeUnit.SECONDS)
        } catch (e: Exception) {
            err = e.message
        } finally {
            exec.shutdown()
        }
        lastCaptureError = if (bmp == null) (err ?: "não consegui capturar a tela") else null
        return bmp
    }

    private fun screenshotOnce(a: JSONObject): JSONObject {
        // com a gravação de tela ligada (vídeo fluido), usa o quadro mais novo dela
        val proj = if (Projection.active) Projection.latest() else null
        val full = proj ?: captureBitmap() ?: return fail(lastCaptureError ?: "não consegui capturar a tela")
        val (iw, ih) = imageSize()
        val side = if (a.has("max_side")) a.optInt("max_side", 1280).coerceIn(320, MAX_SIDE.toInt()) else MAX_SIDE.toInt()
        val q = if (a.has("quality")) a.optInt("quality", 60).coerceIn(20, 90) else 60
        val k = min(1f, side.toFloat() / max(iw, ih))
        val ow = max(1, (iw * k).roundToInt()); val oh = max(1, (ih * k).roundToInt())
        val img = if (full.width != ow || full.height != oh) Bitmap.createScaledBitmap(full, ow, oh, true) else full
        val out = ByteArrayOutputStream()
        img.compress(Bitmap.CompressFormat.JPEG, q, out)
        if (img !== full) img.recycle()
        if (proj == null) full.recycle()
        val b64 = Base64.encodeToString(out.toByteArray(), Base64.NO_WRAP)
        val app = foregroundPackage.ifEmpty { rootInActiveWindow?.packageName?.toString() ?: "" }
        val text = if (ow == iw && oh == ih) "Screenshot ${iw}x${ih} (use estas coordenadas). App na frente: $app"
        else "Screenshot reduzido ${ow}x${oh}; para tocar use a escala ${iw}x${ih} (multiplique por ${"%.3f".format(java.util.Locale.US, iw.toFloat() / ow)}). App na frente: $app"
        return JSONObject().put("ok", true).put("text", text).put("image", "data:image/jpeg;base64,$b64")
    }

    fun getUi(): JSONObject {
        val sb = StringBuilder()
        var count = 0
        val wins: List<android.view.accessibility.AccessibilityWindowInfo> = try { windows } catch (e: Exception) { emptyList() }
        val roots = ArrayList<Pair<android.view.accessibility.AccessibilityWindowInfo?, AccessibilityNodeInfo>>()
        for (w in wins) {
            if (w.type == android.view.accessibility.AccessibilityWindowInfo.TYPE_ACCESSIBILITY_OVERLAY) continue
            w.root?.let { roots.add(w to it) }
        }
        if (roots.isEmpty()) rootInActiveWindow?.let { roots.add(null to it) }
        val (iw, ih) = imageSize()
        sb.append("Tela ${iw}x${ih}. App na frente: ${foregroundPackage.ifEmpty { rootInActiveWindow?.packageName ?: "?" }}\n")
        for ((w, root) in roots) {
            val title = w?.title?.toString() ?: root.packageName?.toString() ?: ""
            sb.append("== janela: $title ${if (w?.isFocused == true) "(em foco)" else ""}\n")
            fun walk(n: AccessibilityNodeInfo?, depth: Int) {
                if (n == null || count >= 300 || depth > 40) return
                if (!n.isVisibleToUser) return
                val text = n.text?.toString()?.replace('\n', ' ')?.take(80) ?: ""
                val desc = n.contentDescription?.toString()?.replace('\n', ' ')?.take(80) ?: ""
                val interesting = text.isNotBlank() || desc.isNotBlank() || n.isClickable || n.isEditable || n.isScrollable || n.isCheckable
                if (interesting) {
                    val r = Rect(); n.getBoundsInScreen(r)
                    if (r.width() > 0 && r.height() > 0) {
                        count++
                        val cls = n.className?.toString()?.substringAfterLast('.') ?: "View"
                        sb.append("- ").append(cls)
                        if (text.isNotBlank()) sb.append(" \"").append(text).append('"')
                        if (desc.isNotBlank() && desc != text) sb.append(" desc=\"").append(desc).append('"')
                        n.viewIdResourceName?.substringAfter(":id/")?.let { sb.append(" id=").append(it) }
                        sb.append(" centro=(${toImg(r.centerX())},${toImg(r.centerY())})")
                        sb.append(" [${toImg(r.left)},${toImg(r.top)},${toImg(r.right)},${toImg(r.bottom)}]")
                        val flags = mutableListOf<String>()
                        if (n.isClickable) flags += "clicável"
                        if (n.isEditable) flags += "editável"
                        if (n.isScrollable) flags += "rolável"
                        if (n.isCheckable) flags += if (n.isChecked) "marcado" else "desmarcado"
                        if (n.isFocused) flags += "em foco"
                        if (!n.isEnabled) flags += "desativado"
                        if (flags.isNotEmpty()) sb.append(" ").append(flags.joinToString(","))
                        sb.append('\n')
                    }
                }
                for (i in 0 until n.childCount) walk(n.getChild(i), depth + 1)
            }
            walk(root, 0)
        }
        if (count >= 300) sb.append("(lista cortada em 300 elementos)\n")
        return ok(sb.toString())
    }

    private fun gesture(path: Path, durationMs: Long): Boolean {
        val latch = CountDownLatch(1)
        var done = false
        val g = GestureDescription.Builder()
            .addStroke(GestureDescription.StrokeDescription(path, 0, max(1L, durationMs)))
            .build()
        val sent = dispatchGesture(g, object : GestureResultCallback() {
            override fun onCompleted(gestureDescription: GestureDescription?) { done = true; latch.countDown() }
            override fun onCancelled(gestureDescription: GestureDescription?) { latch.countDown() }
        }, main)
        if (!sent) return false
        latch.await(durationMs + 3000, TimeUnit.MILLISECONDS)
        return done
    }

    private fun tapReal(x: Float, y: Float, long: Boolean): Boolean {
        val p = Path().apply { moveTo(x, y) }
        return gesture(p, if (long) 800 else 60)
    }

    fun tap(a: JSONObject): JSONObject {
        val long = a.optBoolean("long_press")
        val double = a.optBoolean("double")
        val text = a.optString("text", "")
        if (text.isNotBlank()) {
            val node = findByText(text) ?: return fail("não achei nenhum elemento visível com o texto \"$text\". Use get_ui para ver os textos.")
            val r = Rect(); node.getBoundsInScreen(r)
            overlay?.moveTo(r.exactCenterX(), r.exactCenterY())
            overlay?.tapAt(r.exactCenterX(), r.exactCenterY())
            if (!long && !double) {
                var c: AccessibilityNodeInfo? = node
                while (c != null && !c.isClickable) c = c.parent
                if (c != null && c.performAction(AccessibilityNodeInfo.ACTION_CLICK)) return ok("Toquei em \"$text\".")
            }
            val okTap = tapReal(r.exactCenterX(), r.exactCenterY(), long) && (!double || run { Thread.sleep(90); tapReal(r.exactCenterX(), r.exactCenterY(), false) })
            return if (okTap) ok("Toquei em \"$text\" (${toImg(r.centerX())},${toImg(r.centerY())}).") else fail("o toque não foi concluído")
        }
        if (!a.has("x") || !a.has("y")) return fail("informe x e y, ou text")
        val x = toReal(a.getDouble("x")); val y = toReal(a.getDouble("y"))
        val (w, h) = screenSize()
        if (x < 0 || y < 0 || x > w || y > h) return fail("coordenada fora da tela (imagem ${imageSize().first}x${imageSize().second})")
        overlay?.moveTo(x, y)
        overlay?.tapAt(x, y)
        var good = tapReal(x, y, long)
        if (double && good) { Thread.sleep(90); good = tapReal(x, y, false) }
        return if (good) ok(if (long) "Toque longo feito." else if (double) "Toque duplo feito." else "Toque feito.") else fail("o toque não foi concluído")
    }

    private fun findByText(q: String): AccessibilityNodeInfo? {
        val want = q.lowercase()
        var best: AccessibilityNodeInfo? = null
        fun walk(n: AccessibilityNodeInfo?) {
            if (n == null || best != null) return
            if (n.isVisibleToUser) {
                val t = (n.text?.toString() ?: "").lowercase()
                val d = (n.contentDescription?.toString() ?: "").lowercase()
                if ((t.isNotEmpty() && t.contains(want)) || (d.isNotEmpty() && d.contains(want))) { best = n; return }
            }
            for (i in 0 until n.childCount) walk(n.getChild(i))
        }
        val roots = try { windows.mapNotNull { if (it.type == android.view.accessibility.AccessibilityWindowInfo.TYPE_ACCESSIBILITY_OVERLAY) null else it.root } } catch (e: Exception) { emptyList() }
        for (r in roots.ifEmpty { listOfNotNull(rootInActiveWindow) }) { walk(r); if (best != null) break }
        return best
    }

    fun swipe(a: JSONObject): JSONObject {
        val x1 = toReal(a.getDouble("x1")); val y1 = toReal(a.getDouble("y1"))
        val x2 = toReal(a.getDouble("x2")); val y2 = toReal(a.getDouble("y2"))
        val p = Path().apply { moveTo(x1, y1); lineTo(x2, y2) }
        val d = a.optLong("duration_ms", 350).coerceIn(50, 5000)
        overlay?.moveTo(x1, y1)
        overlay?.moveTo(x2, y2, d, wait = false)
        return if (gesture(p, d)) ok("Arrastei.") else fail("o gesto não foi concluído")
    }

    fun scroll(a: JSONObject): JSONObject {
        val (w, h) = screenSize()
        val cx = if (a.has("x")) toReal(a.getDouble("x")) else w / 2f
        val cy = if (a.has("y")) toReal(a.getDouble("y")) else h / 2f
        val amount = a.optInt("amount", 3).coerceIn(1, 10)
        val dist = min(amount * 0.12f, 0.8f)
        val dy = h * dist / 2; val dx = w * dist / 2
        val p = Path()
        when (a.optString("direction", "down")) {
            "down" -> { p.moveTo(cx, clampY(cy + dy, h)); p.lineTo(cx, clampY(cy - dy, h)) }
            "up" -> { p.moveTo(cx, clampY(cy - dy, h)); p.lineTo(cx, clampY(cy + dy, h)) }
            "right" -> { p.moveTo(clampX(cx + dx, w), cy); p.lineTo(clampX(cx - dx, w), cy) }
            "left" -> { p.moveTo(clampX(cx - dx, w), cy); p.lineTo(clampX(cx + dx, w), cy) }
            else -> return fail("direction deve ser up, down, left ou right")
        }
        overlay?.moveTo(cx, cy, 150)
        return if (gesture(p, 320)) ok("Rolei.") else fail("o gesto não foi concluído")
    }

    private fun clampY(v: Float, h: Int) = v.coerceIn(h * 0.06f, h * 0.94f)
    private fun clampX(v: Float, w: Int) = v.coerceIn(w * 0.04f, w * 0.96f)

    fun typeText(a: JSONObject): JSONObject {
        val text = a.optString("text", "")
        val node = findFocus(AccessibilityNodeInfo.FOCUS_INPUT)
            ?: return fail("nenhum campo de texto em foco. Toque no campo primeiro (tap) e tente de novo.")
        run { val r = Rect(); node.getBoundsInScreen(r); if (!r.isEmpty) overlay?.moveTo(r.exactCenterX(), r.exactCenterY(), 150) }
        if (text.isNotEmpty()) {
            val current = if (node.isShowingHintText) "" else (node.text?.toString() ?: "")
            val value = if (a.optBoolean("replace")) text else current + text
            val args = Bundle().apply { putCharSequence(AccessibilityNodeInfo.ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE, value) }
            if (!node.performAction(AccessibilityNodeInfo.ACTION_SET_TEXT, args)) return fail("o campo não aceitou o texto")
        }
        if (a.optBoolean("enter")) {
            Thread.sleep(150)
            node.refresh()
            if (!node.performAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_IME_ENTER.id)) {
                return ok("Texto escrito, mas o campo não aceitou Enter. Toque no botão de enviar/buscar.")
            }
        }
        return ok(if (a.optBoolean("enter")) "Texto escrito e Enter pressionado." else "Texto escrito.")
    }

    fun pressKey(a: JSONObject): JSONObject {
        val key = a.optString("key").trim().lowercase()
        val action = when (key) {
            "back", "voltar" -> GLOBAL_ACTION_BACK
            "home", "inicio", "início" -> GLOBAL_ACTION_HOME
            "recents", "recentes", "app_switch" -> GLOBAL_ACTION_RECENTS
            "notifications", "notificacoes", "notificações" -> GLOBAL_ACTION_NOTIFICATIONS
            "quick_settings" -> GLOBAL_ACTION_QUICK_SETTINGS
            "lock", "lock_screen", "bloquear" -> GLOBAL_ACTION_LOCK_SCREEN
            "power_dialog", "power" -> GLOBAL_ACTION_POWER_DIALOG
            "enter" -> {
                val n = findFocus(AccessibilityNodeInfo.FOCUS_INPUT) ?: return fail("nenhum campo em foco para receber Enter")
                return if (n.performAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_IME_ENTER.id)) ok("Enter pressionado.") else fail("o campo não aceitou Enter")
            }
            else -> return fail("tecla desconhecida no Android: $key. Use back, home, recents, notifications, quick_settings, lock, power_dialog ou enter.")
        }
        return if (performGlobalAction(action)) ok("Tecla $key pressionada.") else fail("o Android recusou a tecla $key")
    }

    fun listApps(): JSONObject {
        val pm = packageManager
        val i = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
        val apps = pm.queryIntentActivities(i, 0)
            .map { it.loadLabel(pm).toString() to it.activityInfo.packageName }
            .distinctBy { it.second }
            .sortedBy { it.first.lowercase() }
        return ok("Apps (${apps.size}):\n" + apps.joinToString("\n") { "- ${it.first} (${it.second})" })
    }

    fun openApp(a: JSONObject): JSONObject {
        val q = a.optString("name").trim()
        if (q.isEmpty()) return fail("informe o nome do app")
        val pm = packageManager
        val i = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
        val list = pm.queryIntentActivities(i, 0).map { it.loadLabel(pm).toString() to it.activityInfo.packageName }
        val ql = q.lowercase()
        val hit = list.firstOrNull { it.second.equals(q, true) }
            ?: list.firstOrNull { it.first.equals(q, true) }
            ?: list.firstOrNull { it.first.lowercase().startsWith(ql) }
            ?: list.firstOrNull { it.first.lowercase().contains(ql) }
            ?: return fail("não achei o app \"$q\". Use list_apps para ver os nomes.")
        val launch = pm.getLaunchIntentForPackage(hit.second) ?: return fail("o app ${hit.first} não pode ser aberto")
        launch.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_RESET_TASK_IF_NEEDED)
        return try {
            startActivity(launch)
            ok("Abri ${hit.first}.")
        } catch (e: Exception) { fail("não consegui abrir ${hit.first}: ${e.message}") }
    }

    /** mouse_move no Android: só leva o cursor visível até o ponto, sem tocar. */
    fun pointTo(a: JSONObject): JSONObject {
        if (!a.has("x") || !a.has("y")) return fail("informe x e y")
        overlay?.moveTo(toReal(a.getDouble("x")), toReal(a.getDouble("y")), 260)
        return ok("Cursor movido (sem tocar).")
    }

    fun openUrl(a: JSONObject): JSONObject {
        val url = a.optString("url").trim()
        val scheme = url.substringBefore(':', "").lowercase()
        if (url.isEmpty() || scheme.isEmpty()) return fail("informe url, por exemplo https://exemplo.com")
        if (scheme in setOf("intent", "file", "content", "javascript", "data", "android-app")) return fail("endereços $scheme: não são permitidos")
        val i = Intent(Intent.ACTION_VIEW, android.net.Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        return try { startActivity(i); ok("Abri $url.") }
        catch (e: android.content.ActivityNotFoundException) { fail("nenhum app deste celular abre $url") }
        catch (e: Exception) { fail("não consegui abrir: ${e.message}") }
    }

    fun clipboardSet(a: JSONObject): JSONObject {
        val text = a.optString("text")
        val latch = CountDownLatch(1)
        var err: String? = null
        main.post {
            try {
                val cm = getSystemService(android.content.ClipboardManager::class.java)
                cm.setPrimaryClip(android.content.ClipData.newPlainText("KiwiRemote", text))
            } catch (e: Exception) { err = e.message }
            latch.countDown()
        }
        latch.await(3, TimeUnit.SECONDS)
        return if (err == null) ok("Texto copiado (${text.length} caracteres). Para colar: toque longo no campo > Colar.") else fail("não consegui copiar: $err")
    }

    fun clipboardGet(): JSONObject {
        val latch = CountDownLatch(1)
        var text: String? = null
        main.post {
            try {
                val cm = getSystemService(android.content.ClipboardManager::class.java)
                text = cm.primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(this)?.toString()
            } catch (_: Exception) {}
            latch.countDown()
        }
        latch.await(3, TimeUnit.SECONDS)
        return if (text != null) ok(text!!) else ok("(vazio: o Android só deixa ler a área de transferência com o app aberto na frente)")
    }

    /** Espera um texto aparecer (ou sumir) em qualquer elemento da tela. */
    fun waitFor(a: JSONObject): JSONObject {
        val q = a.optString("text").trim()
        if (q.isEmpty()) return fail("informe text")
        val gone = a.optBoolean("gone")
        val timeout = (a.optDouble("timeout", 10.0).coerceIn(1.0, 25.0) * 1000).toLong()
        val start = android.os.SystemClock.elapsedRealtime()
        while (true) {
            val found = findByText(q) != null
            val waited = (android.os.SystemClock.elapsedRealtime() - start) / 100 / 10.0
            if (found != gone) return ok(if (gone) "\"$q\" sumiu da tela (${waited}s)." else "\"$q\" apareceu na tela (${waited}s).")
            if (android.os.SystemClock.elapsedRealtime() - start > timeout) {
                return fail(if (gone) "\"$q\" continua na tela depois de ${timeout / 1000}s" else "\"$q\" não apareceu em ${timeout / 1000}s")
            }
            Thread.sleep(300)
        }
    }

    fun deviceInfo(): JSONObject {
        val (w, h) = screenSize()
        val (iw, ih) = imageSize()
        val bm = getSystemService(android.os.BatteryManager::class.java)
        val level = bm?.getIntProperty(android.os.BatteryManager.BATTERY_PROPERTY_CAPACITY) ?: -1
        val charging = bm?.isCharging == true
        val version = try { packageManager.getPackageInfo(packageName, 0).versionName } catch (_: Exception) { "?" }
        val app = foregroundPackage.ifEmpty { rootInActiveWindow?.packageName?.toString() ?: "?" }
        val label = try { packageManager.getApplicationLabel(packageManager.getApplicationInfo(app, 0)).toString() } catch (_: Exception) { app }
        return ok(buildString {
            append("Nome: ${Prefs.name(this@KiwiAccessibility)}\n")
            append("Plataforma: Android ${Build.VERSION.RELEASE} (${Build.MANUFACTURER} ${Build.MODEL})\n")
            append("Tela: ${w}x${h}; screenshot: ${iw}x${ih}\n")
            append("App na frente: $label ($app)\n")
            if (level >= 0) append("Bateria: $level%${if (charging) ", carregando" else ""}\n")
            append("KiwiRemote: $version")
        })
    }

    private fun ok(t: String) = JSONObject().put("ok", true).put("text", t)
    private fun fail(t: String) = JSONObject().put("ok", false).put("text", t)
}
