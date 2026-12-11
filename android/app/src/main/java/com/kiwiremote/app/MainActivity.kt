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
import android.view.View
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
        window.decorView.systemUiVisibility = View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
        root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(18), dp(18), dp(18), dp(32))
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

        // Topo
        val head = Ui.row(this)
        head.addView(Ui.StarView(this), LinearLayout.LayoutParams(dp(52), dp(52)))
        head.addView(LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(14), 0, 0, 0)
            addView(Ui.text(this@MainActivity, "KiwiRemote", 26f, bold = true))
            addView(Ui.text(this@MainActivity, "Controle remoto por IA do seu celular", 14f, Ui.MUTED))
        })
        root.addView(head)

        // Estado e botão grande
        val on = RemoteService.running
        val state = Ui.card(this)
        val status = when {
            !on -> "Desligado. Ninguém controla este celular."
            RemoteService.acting -> "★ A IA está agindo agora."
            !accessibilityOn() -> "Ligado, mas falta ligar a acessibilidade (passo 2)."
            RemoteService.online -> "Ligado e conectado. A IA pode usar este celular."
            else -> "Ligado, conectando… ${RemoteService.lastError ?: ""}"
        }
        state.addView(Ui.text(this, status, 16f, if (on) Ui.GREEN else Ui.MUTED, true))
        val big = if (on) Ui.button(this, "PARAR TUDO", Ui.RED, 0xFFFFFFFF.toInt()) { RemoteService.stopAll(this); build() }
        else Ui.button(this, "Ligar o controle remoto", Star.YELLOW) {
            if (!accessibilityOn()) toast("Ligue a acessibilidade do KiwiRemote (passo 2) para a IA conseguir tocar e ver a tela.")
            RemoteService.start(this); root.postDelayed({ build() }, 400)
        }
        big.textSize = 18f
        state.addView(big, Ui.lp(this, 10).apply { height = dp(58) })
        if (on) state.addView(Ui.text(this, "Também dá para parar segurando a bolinha da estrela ou pela notificação.", 13f, Ui.MUTED))
        root.addView(state, Ui.lp(this, 16))

        // Passos
        val steps = Ui.card(this)
        steps.addView(Ui.text(this, "Preparar o celular (uma vez)", 17f, bold = true))
        if (Build.VERSION.SDK_INT >= 33) {
            step(steps, "1. Notificações", "Para a notificação fixa que mantém o app ligado.", notificationsOn(), "Permitir") {
                requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
            }
        }
        val accOn = accessibilityOn()
        if (!accOn && Build.VERSION.SDK_INT >= 33) {
            step(steps, "2a. Liberar configurações restritas",
                "Como o app não veio da Play Store, o Android bloqueia a acessibilidade. Tente ligar no passo 2b; se aparecer \"Configuração restrita\", toque aqui, depois nos três pontinhos (⋮) no canto de cima e em \"Permitir configurações restritas\".",
                false, "Abrir informações do app") {
                startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:$packageName")))
            }
        }
        step(steps, if (Build.VERSION.SDK_INT >= 33) "2b. Acessibilidade" else "2. Acessibilidade",
            "Em Acessibilidade, abra \"Apps instalados\" (ou \"Serviços\"), escolha KiwiRemote e ligue. É isso que deixa ver a tela, tocar e digitar.",
            accOn, "Abrir acessibilidade") {
            startActivity(Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS))
        }
        step(steps, "3. Bateria sem restrição", "Para o Android não fechar o KiwiRemote em segundo plano.", batteryOn(), "Permitir") {
            try {
                startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:$packageName")))
            } catch (e: Exception) {
                startActivity(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS))
            }
        }
        root.addView(steps, Ui.lp(this, 14))

        // Endereço MCP
        val mcp = Ui.card(this)
        mcp.addView(Ui.text(this, "Endereço MCP para a IA", 17f, bold = true))
        mcp.addView(Ui.text(this, "Cole este endereço como conector MCP (servidor remoto) na sua IA. Ele é secreto: quem tiver o endereço controla este celular enquanto estiver ligado.", 13f, Ui.MUTED))
        val url = Prefs.mcpUrl(this)
        val shown = if (showUrl) url else url.substringBeforeLast('/') + "/" + Prefs.token(this).take(5) + "••••••••"
        mcp.addView(TextView(this).apply {
            text = shown; textSize = 13f; setTextColor(Ui.TEXT); setTextIsSelectable(showUrl)
            background = Ui.rounded(0xFFFFF3C4.toInt(), dp(10).toFloat())
            setPadding(dp(10), dp(8), dp(10), dp(8))
        }, Ui.lp(this, 8))
        val r1 = Ui.row(this)
        r1.addView(Ui.button(this, "Copiar") { copySecret(url) }, Ui.weight(this))
        r1.addView(Ui.button(this, if (showUrl) "Esconder" else "Mostrar", 0xFFF1F1F1.toInt()) { showUrl = !showUrl; build() }, Ui.weight(this, 8))
        mcp.addView(r1, Ui.lp(this, 8))
        mcp.addView(Ui.button(this, "Gerar endereço novo", 0xFFF1F1F1.toInt()) { confirmRegenerate() }, Ui.lp(this, 8))
        root.addView(mcp, Ui.lp(this, 14))

        // Aparelhos vinculados
        val link = Ui.card(this)
        link.addView(Ui.text(this, "Aparelhos vinculados", 17f, bold = true))
        link.addView(Ui.text(this, "Vincule o seu PC (KiwiRemote para Windows) para controlar um pelo outro, e para a IA conectada em um endereço alcançar os dois.", 13f, Ui.MUTED))
        val linked = Prefs.linked(this)
        if (linked.isEmpty()) link.addView(Ui.text(this, "Nenhum ainda.", 14f, Ui.MUTED))
        linked.forEach { l ->
            val r = Ui.row(this)
            r.addView(Ui.text(this, "${if (l.platform == "windows") "💻" else "📱"} ${l.name}", 15f, bold = true), Ui.weight(this))
            r.addView(Ui.button(this, "Controlar") {
                startActivity(Intent(this, ViewerActivity::class.java)
                    .putExtra("token", l.token).putExtra("name", l.name).putExtra("platform", l.platform))
            })
            r.addView(Ui.button(this, "✕", 0xFFF1F1F1.toInt()) {
                AlertDialog.Builder(this).setTitle("Desvincular ${l.name}?")
                    .setMessage("Este celular deixa de controlar e de ser controlado por ${l.name} pela IA.")
                    .setPositiveButton("Desvincular") { _, _ -> Prefs.removeLinked(this, l.token); build() }
                    .setNegativeButton("Cancelar", null).show()
            }, LinearLayout.LayoutParams(dp(52), LinearLayout.LayoutParams.WRAP_CONTENT).apply { leftMargin = dp(6) })
            link.addView(r, Ui.lp(this, 8))
        }
        val r2 = Ui.row(this)
        r2.addView(Ui.button(this, "Mostrar código") { createCode() }, Ui.weight(this))
        r2.addView(Ui.button(this, "Digitar código", 0xFFF1F1F1.toInt()) { redeemCode() }, Ui.weight(this, 8))
        link.addView(r2, Ui.lp(this, 10))
        root.addView(link, Ui.lp(this, 14))

        // Ajustes
        val adv = Ui.card(this)
        adv.addView(Ui.text(this, "Ajustes", 17f, bold = true))
        adv.addView(Ui.text(this, "Nome deste aparelho: ${Prefs.name(this)}", 14f))
        adv.addView(Ui.button(this, "Mudar nome", 0xFFF1F1F1.toInt()) {
            ask("Nome deste aparelho", Prefs.name(this)) { Prefs.setName(this, it); build() }
        }, Ui.lp(this, 6))
        adv.addView(Ui.text(this, "Servidor: ${Prefs.server(this)}", 13f, Ui.MUTED), Ui.lp(this, 10))
        adv.addView(Ui.button(this, "Mudar servidor", 0xFFF1F1F1.toInt()) {
            ask("Servidor (https://…)", Prefs.server(this)) { Prefs.setServer(this, it); build() }
        }, Ui.lp(this, 6))
        root.addView(adv, Ui.lp(this, 14))
    }

    private fun step(parent: LinearLayout, title: String, desc: String, done: Boolean, action: String, onClick: () -> Unit) {
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        box.addView(Ui.text(this, (if (done) "✅ " else "⚪ ") + title, 15f, if (done) Ui.GREEN else Ui.TEXT, true))
        if (!done) {
            box.addView(Ui.text(this, desc, 13f, Ui.MUTED))
            box.addView(Ui.button(this, action, Star.YELLOW, onClick = onClick), Ui.lp(this, 4))
        }
        parent.addView(box, Ui.lp(this, 10))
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
                Prefs.linked(this).forEach { Prefs.removeLinked(this, it.token) }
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
                msg.text = if (res.has("code"))
                    "Digite este código no outro aparelho (KiwiRemote > Digitar código):\n\n${res.getString("code")}\n\nVale por 10 minutos e só uma vez. Depois, ligue o controle nos dois aparelhos."
                else "Não deu: ${res.optString("error")}"
                if (res.has("code")) msg.gravity = Gravity.CENTER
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
