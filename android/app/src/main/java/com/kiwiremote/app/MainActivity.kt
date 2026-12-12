package com.kiwiremote.app

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.ClipData
import android.content.ClipDescription
import android.content.ClipboardManager
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.PersistableBundle
import android.os.PowerManager
import android.provider.Settings
import android.text.InputType
import android.view.Gravity
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import com.kiwiremote.app.Ui.dp
import org.json.JSONObject

class MainActivity : Activity() {

    private lateinit var root: LinearLayout
    private var showUrl = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = Ui.BG
        window.navigationBarColor = Ui.BG
        root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(18), dp(20), dp(18), dp(36))
        }
        setContentView(ScrollView(this).apply {
            setBackgroundColor(Ui.BG)
            isFillViewport = true
            addView(root)
        })
    }

    override fun onResume() {
        super.onResume()
        RemoteService.onChange = { runOnUiThread { build() } }
        // Se o usuário deixou ligado e o sistema matou o serviço, liga de novo ao abrir o app.
        if (Prefs.enabled(this) && !RemoteService.running) RemoteService.start(this)
        build()
    }

    override fun onPause() {
        super.onPause()
        RemoteService.onChange = null
    }

    private fun accessibilityOn(): Boolean {
        if (KiwiAccessibility.instance != null) return true
        val list = Settings.Secure.getString(contentResolver, Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES) ?: return false
        val me = ComponentName(this, KiwiAccessibility::class.java).flattenToString()
        return list.split(':').any { it.equals(me, true) }
    }

    private fun notificationsOn() = Build.VERSION.SDK_INT < 33 ||
        checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED

    private fun batteryOn() = (getSystemService(POWER_SERVICE) as PowerManager).isIgnoringBatteryOptimizations(packageName)

    private fun build() {
        root.removeAllViews()

        // Topo com o logo
        val head = Ui.row(this)
        head.addView(Ui.LogoView(this), LinearLayout.LayoutParams(dp(58), dp(58)))
        head.addView(LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(14), 0, 0, 0)
            addView(Ui.text(this@MainActivity, "KiwiRemote", 26f, bold = true))
            addView(Ui.text(this@MainActivity, "Sua IA no controle do celular e do PC", 14f, Ui.MUTED))
        })
        root.addView(head)

        // Estado e botão grande
        val on = RemoteService.running
        val accOn = accessibilityOn()
        val state = Ui.card(this)
        val (dotColor, title, sub) = when {
            !on -> Triple(Ui.MUTED, "Desligado", "Ninguém controla este celular.")
            RemoteService.acting -> Triple(RemoteService.controller.color, "Em uso agora", "Você vê o cursor e o aviso de quem está controlando.")
            !accOn -> Triple(Star.ORANGE, "Ligado, falta um passo", "Ligue a acessibilidade do KiwiRemote (abaixo).")
            RemoteService.online -> Triple(Ui.GREEN, "Ligado e conectado", "A IA (ou outro aparelho seu) pode usar este celular.")
            else -> Triple(Star.ORANGE, "Ligado, conectando…", RemoteService.lastError ?: "Esperando internet.")
        }
        val sr = Ui.row(this)
        sr.addView(Ui.Dot(this, dotColor, true), LinearLayout.LayoutParams(dp(22), dp(22)))
        sr.addView(Ui.text(this, title, 19f, Ui.TEXT, true), Ui.weight(this, 10))
        state.addView(sr)
        state.addView(Ui.text(this, sub, 14f, Ui.MUTED), Ui.lp(this, 4))
        if (on && RemoteService.acting) state.addView(Ui.controllerPill(this, RemoteService.controller), Ui.lp(this, 12))
        val big = if (on) Ui.button(this, "PARAR TUDO", Ui.RED, 0xFFFFFFFF.toInt()) { RemoteService.stopAll(this); build() }
        else Ui.button(this, "Ligar o controle remoto") {
            if (!accessibilityOn()) toast("Ligue a acessibilidade do KiwiRemote para a IA conseguir tocar e ver a tela.")
            RemoteService.start(this); root.postDelayed({ build() }, 400)
        }
        big.textSize = 18f
        state.addView(big, Ui.lp(this, 14).apply { height = dp(60) })
        if (on) state.addView(Ui.text(this, "Também para segurando a bolinha da estrela, pela notificação, ou com Ctrl+Alt+K no PC vinculado.", 12f, Ui.MUTED), Ui.lp(this, 8))
        root.addView(state, Ui.lp(this, 18))

        // Passos de preparo (somem quando está tudo pronto)
        val allSet = accOn && notificationsOn() && batteryOn()
        val steps = Ui.card(this)
        if (allSet) {
            val r = Ui.row(this)
            r.addView(Ui.Dot(this, Ui.GREEN, true), LinearLayout.LayoutParams(dp(18), dp(18)))
            r.addView(Ui.text(this, "Celular pronto: acessibilidade, notificação e bateria liberadas.", 14f, Ui.TEXT), Ui.weight(this, 10))
            steps.addView(r)
        } else {
            steps.addView(Ui.label(this, "Preparar o celular (uma vez)"))
            if (Build.VERSION.SDK_INT >= 33) {
                step(steps, "Notificações", "Para a notificação fixa que mantém o app ligado.", notificationsOn(), "Permitir") {
                    requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
                }
            }
            if (!accOn && Build.VERSION.SDK_INT >= 33) {
                step(steps, "Liberar configurações restritas",
                    "Como o app não veio da Play Store, o Android bloqueia a acessibilidade. Se aparecer \"Configuração restrita\", toque aqui, depois nos três pontinhos (⋮) e em \"Permitir configurações restritas\".",
                    false, "Abrir informações do app") {
                    startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:$packageName")))
                }
            }
            step(steps, "Acessibilidade",
                "Em Acessibilidade, abra \"Apps instalados\" (ou \"Serviços\"), escolha KiwiRemote e ligue. É isso que deixa ver a tela, tocar e digitar.",
                accOn, "Abrir acessibilidade") {
                startActivity(Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS))
            }
            step(steps, "Bateria sem restrição", "Para o Android não fechar o KiwiRemote em segundo plano.", batteryOn(), "Permitir") {
                try {
                    startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:$packageName")))
                } catch (e: Exception) {
                    startActivity(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS))
                }
            }
        }
        root.addView(steps, Ui.lp(this, 14))

        // Endereço MCP
        val mcp = Ui.card(this)
        mcp.addView(Ui.label(this, "Endereço MCP deste celular"))
        mcp.addView(Ui.text(this, "Cole na sua IA como conector MCP (servidor remoto). É secreto: quem tem o endereço controla este celular enquanto estiver ligado.", 13f, Ui.MUTED), Ui.lp(this, 4))
        val url = Prefs.mcpUrl(this)
        val shown = if (showUrl) url else url.substringBeforeLast('/') + "/" + Prefs.token(this).take(5) + "••••••••"
        mcp.addView(TextView(this).apply {
            text = shown; textSize = 13f; setTextColor(Star.LIGHT); setTextIsSelectable(showUrl)
            typeface = android.graphics.Typeface.MONOSPACE
            background = Ui.rounded(0xFF121219.toInt(), dp(12).toFloat(), dp(1), Ui.LINE)
            setPadding(dp(12), dp(10), dp(12), dp(10))
        }, Ui.lp(this, 10))
        val r1 = Ui.row(this)
        r1.addView(Ui.button(this, "Copiar") { copySecret(url) }, Ui.weight(this))
        r1.addView(Ui.secondary(this, if (showUrl) "Esconder" else "Mostrar") { showUrl = !showUrl; build() }, Ui.weight(this, 8))
        r1.addView(Ui.secondary(this, "Novo") { confirmRegenerate() }, Ui.weight(this, 8))
        mcp.addView(r1, Ui.lp(this, 10))
        root.addView(mcp, Ui.lp(this, 14))

        // Outros aparelhos
        val link = Ui.card(this)
        link.addView(Ui.label(this, "Seus outros aparelhos"))
        link.addView(Ui.text(this, "Controle o PC (ou outro celular) daqui. Por código: os dois se controlam e a IA alcança os dois. Por endereço: cole o endereço MCP do outro aparelho e controle só ele.", 13f, Ui.MUTED), Ui.lp(this, 4))
        val linked = Prefs.linked(this)
        if (linked.isEmpty()) link.addView(Ui.text(this, "Nenhum ainda.", 14f, Ui.MUTED), Ui.lp(this, 8))
        linked.forEach { l -> link.addView(deviceRow(l), Ui.lp(this, 10)) }
        val r2 = Ui.row(this)
        r2.addView(Ui.button(this, "Mostrar código") { createCode() }, Ui.weight(this))
        r2.addView(Ui.secondary(this, "Digitar código") { redeemCode() }, Ui.weight(this, 8))
        link.addView(r2, Ui.lp(this, 14))
        link.addView(Ui.secondary(this, "Conectar colando um endereço MCP") { pasteAddress() }, Ui.lp(this, 8))
        root.addView(link, Ui.lp(this, 14))

        // Ajustes
        val adv = Ui.card(this)
        adv.addView(Ui.label(this, "Ajustes"))
        adv.addView(Ui.text(this, "Nome deste aparelho: ${Prefs.name(this)}", 14f), Ui.lp(this, 6))
        adv.addView(Ui.text(this, "Aparece para a IA e no aviso do outro aparelho quando você o controla daqui.", 12f, Ui.MUTED))
        adv.addView(Ui.secondary(this, "Mudar nome") {
            ask("Nome deste aparelho", Prefs.name(this)) { Prefs.setName(this, it); build() }
        }, Ui.lp(this, 8))
        val modes = listOfNotNull(
            if (Prefs.liveCloudFast(this)) "nuvem leve" else "nuvem",
            if (Prefs.liveWifi(this)) "Wi-Fi direto" else null,
            if (Prefs.liveInternet(this)) "vídeo pela internet" + (if (Projection.active) " (fluido)" else "") else null,
        )
        adv.addView(Ui.text(this, "Tela ao vivo: ${modes.joinToString(", ")} · qualidade ${Prefs.QUALITY_NAMES[Prefs.liveQuality(this)].lowercase()}", 14f), Ui.lp(this, 12))
        adv.addView(Ui.secondary(this, "Configurar tela ao vivo") {
            startActivity(Intent(this, LiveSettingsActivity::class.java))
        }, Ui.lp(this, 8))
        adv.addView(Ui.text(this, "Servidor: ${Prefs.server(this)}", 12f, Ui.MUTED), Ui.lp(this, 12))
        adv.addView(Ui.secondary(this, "Mudar servidor") {
            ask("Servidor (https://…)", Prefs.server(this)) { Prefs.setServer(this, it); build() }
        }, Ui.lp(this, 8))
        val ver = try { packageManager.getPackageInfo(packageName, 0).versionName } catch (_: Exception) { "" }
        adv.addView(Ui.text(this, "KiwiRemote $ver", 12f, Ui.MUTED).apply { gravity = Gravity.CENTER }, Ui.lp(this, 12))
        root.addView(adv, Ui.lp(this, 14))
    }

    private fun deviceRow(l: Linked): LinearLayout {
        val r = Ui.row(this).apply {
            background = Ui.rounded(0xFF121219.toInt(), dp(16).toFloat(), dp(1), Ui.LINE)
            setPadding(dp(12), dp(10), dp(10), dp(10))
        }
        r.addView(Ui.text(this, if (l.platform == "windows") "💻" else "📱", 22f), Ui.wrap(this))
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        col.addView(Ui.text(this, l.name, 15f, Ui.TEXT, true))
        col.addView(Ui.text(this, if (l.direct) "Conectado por endereço" else "Vinculado por código", 12f, Ui.MUTED))
        r.addView(col, Ui.weight(this, 10))
        r.addView(Ui.button(this, "Controlar") {
            startActivity(Intent(this, ViewerActivity::class.java)
                .putExtra("token", l.token).putExtra("name", l.name).putExtra("platform", l.platform)
                .putExtra("server", Prefs.serverOf(this, l)))
        }, Ui.wrap(this))
        r.addView(Ui.secondary(this, "✕") {
            AlertDialog.Builder(this).setTitle("Tirar ${l.name}?")
                .setMessage(if (l.direct) "Este celular esquece o endereço de ${l.name}." else "Este celular deixa de controlar e de ser controlado por ${l.name}.")
                .setPositiveButton("Tirar") { _, _ -> Prefs.removeLinked(this, l.token); build() }
                .setNegativeButton("Cancelar", null).show()
        }, LinearLayout.LayoutParams(dp(48), LinearLayout.LayoutParams.WRAP_CONTENT).apply { leftMargin = dp(6) })
        return r
    }

    private fun step(parent: LinearLayout, title: String, desc: String, done: Boolean, action: String, onClick: () -> Unit) {
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val r = Ui.row(this)
        r.addView(Ui.Dot(this, if (done) Ui.GREEN else Star.YELLOW, true), LinearLayout.LayoutParams(dp(16), dp(16)))
        r.addView(Ui.text(this, title + if (done) " ✓" else "", 15f, if (done) Ui.GREEN else Ui.TEXT, true), Ui.weight(this, 10))
        box.addView(r)
        if (!done) {
            box.addView(Ui.text(this, desc, 13f, Ui.MUTED), Ui.lp(this, 2))
            box.addView(Ui.button(this, action, onClick = onClick), Ui.lp(this, 6))
        }
        parent.addView(box, Ui.lp(this, 12))
    }

    private fun copySecret(s: String) {
        val cm = getSystemService(ClipboardManager::class.java)
        val clip = ClipData.newPlainText("KiwiRemote MCP", s)
        if (Build.VERSION.SDK_INT >= 33) {
            clip.description.extras = PersistableBundle().apply { putBoolean(ClipDescription.EXTRA_IS_SENSITIVE, true) }
        }
        cm.setPrimaryClip(clip)
        toast("Endereço copiado. Cole na sua IA, e só nela.")
    }

    private fun confirmRegenerate() {
        AlertDialog.Builder(this).setTitle("Gerar endereço novo?")
            .setMessage("O endereço atual para de funcionar na hora (use isto se ele vazou). Você vai precisar colar o novo na IA e vincular os outros aparelhos de novo.")
            .setPositiveButton("Gerar novo") { _, _ ->
                val old = Prefs.token(this)
                Thread { try { Relay.app(Prefs.server(this), "off", old, JSONObject()) } catch (_: Exception) {} }.start()
                Prefs.regenerateToken(this)
                Prefs.linked(this).filter { !it.direct }.forEach { Prefs.removeLinked(this, it.token) }
                showUrl = false
                build()
                toast("Endereço novo criado.")
            }
            .setNegativeButton("Cancelar", null).show()
    }

    private fun createCode() {
        val msg = TextView(this).apply { textSize = 15f; setPadding(dp(22), dp(12), dp(22), 0); text = "Gerando código…" }
        val dlg = AlertDialog.Builder(this).setTitle("Código de vínculo").setView(msg).setPositiveButton("Fechar", null).show()
        Thread {
            val res = try {
                Relay.app(Prefs.server(this), "pair", Prefs.token(this),
                    JSONObject().put("action", "create").put("name", Prefs.name(this)).put("platform", "android"))
            } catch (e: Exception) { JSONObject().put("error", e.message ?: "sem internet") }
            runOnUiThread {
                if (!dlg.isShowing) return@runOnUiThread
                if (res.has("code")) {
                    msg.text = "Digite no outro aparelho (KiwiRemote > Digitar código):\n\n${res.getString("code")}\n\nVale por 10 minutos e só uma vez."
                    msg.gravity = Gravity.CENTER
                } else msg.text = "Não deu: ${res.optString("error")}"
            }
        }.start()
    }

    private fun redeemCode() {
        ask("Código do outro aparelho (ex.: ABCD-2345)", "") { code ->
            Thread {
                val res = try {
                    Relay.app(Prefs.server(this), "pair", Prefs.token(this),
                        JSONObject().put("action", "redeem").put("code", code).put("name", Prefs.name(this)).put("platform", "android"))
                } catch (e: Exception) { JSONObject().put("error", e.message ?: "sem internet") }
                runOnUiThread {
                    if (res.has("token")) {
                        Prefs.addLinked(this, Linked(res.getString("token"), res.optString("name", "aparelho"), res.optString("platform", "")))
                        toast("Vinculado com ${res.optString("name")}! Ligue o controle nos dois aparelhos.")
                        build()
                    } else toast(res.optString("error", "Não deu certo."))
                }
            }.start()
        }
    }

    /** Conecta outro aparelho colando o endereço MCP dele (como a IA faz). */
    private fun pasteAddress() {
        val clip = try {
            getSystemService(ClipboardManager::class.java).primaryClip?.getItemAt(0)?.coerceToText(this)?.toString() ?: ""
        } catch (_: Exception) { "" }
        val pre = if (Prefs.parseMcpUrl(clip) != null) clip.trim() else ""
        val input = EditText(this).apply {
            setText(pre); hint = "https://…/mcp/…"; setSingleLine()
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
        }
        val box = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(8), dp(20), 0)
            addView(Ui.text(this@MainActivity, "No outro aparelho, abra o KiwiRemote e copie o endereço MCP dele. Só use o endereço de um aparelho seu, ou de alguém que deixou. Lá vai aparecer \"${Prefs.name(this@MainActivity)} está controlando seu dispositivo\".", 13f, Ui.MUTED))
            addView(input, Ui.lp(this@MainActivity, 8))
        }
        AlertDialog.Builder(this).setTitle("Conectar por endereço").setView(box)
            .setPositiveButton("Conectar") { _, _ -> connectAddress(input.text.toString()) }
            .setNegativeButton("Cancelar", null).show()
    }

    private fun connectAddress(raw: String) {
        val parsed = Prefs.parseMcpUrl(raw) ?: return toast("Endereço inválido. Ele termina em /mcp/ e um código longo.")
        val (server, token) = parsed
        if (token == Prefs.token(this)) return toast("Esse é o endereço deste próprio celular.")
        toast("Conectando…")
        Thread {
            var name = "Aparelho"; var platform = ""; var err: String? = null
            try {
                val r = Relay.callTool(server, token, "list_devices", JSONObject())
                val self = r.optJSONObject("structuredContent")?.optJSONArray("devices")?.let { arr ->
                    (0 until arr.length()).map { arr.getJSONObject(it) }.firstOrNull { it.optBoolean("self") }
                }
                if (self != null) {
                    name = self.optString("name", name); platform = self.optString("platform", "")
                } else {
                    // ponte antiga: lê a primeira linha "- Nome (id x, plataforma..."
                    Regex("- (.+?) \\(id \\w+, (\\w+)").find(Relay.textOf(r))?.let { name = it.groupValues[1]; platform = it.groupValues[2] }
                }
            } catch (e: Exception) { err = e.message }
            runOnUiThread {
                if (err != null) { toast("Não consegui conectar: $err"); return@runOnUiThread }
                if (platform == "desconhecido") platform = ""
                Prefs.addLinked(this, Linked(token, name, platform, if (server == Prefs.server(this)) "" else server, direct = true))
                toast("Pronto: $name está na lista. Toque em Controlar.")
                build()
            }
        }.start()
    }

    private fun ask(title: String, value: String, done: (String) -> Unit) {
        val input = EditText(this).apply {
            setText(value); setSingleLine(); inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
        }
        val box = LinearLayout(this).apply { setPadding(dp(20), dp(8), dp(20), 0); addView(input, Ui.lp(this@MainActivity, 0)) }
        AlertDialog.Builder(this).setTitle(title).setView(box)
            .setPositiveButton("OK") { _, _ -> if (input.text.isNotBlank()) done(input.text.toString().trim()) }
            .setNegativeButton("Cancelar", null).show()
    }

    private fun toast(s: String) = Toast.makeText(this, s, Toast.LENGTH_LONG).show()
}
