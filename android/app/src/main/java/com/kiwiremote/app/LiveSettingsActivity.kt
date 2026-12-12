package com.kiwiremote.app

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.media.projection.MediaProjectionManager
import android.os.Bundle
import android.text.InputType
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.Toast
import com.kiwiremote.app.Ui.dp

/** Configurações da tela ao vivo: as três opções (nuvem, Wi-Fi direto, vídeo pela internet). */
class LiveSettingsActivity : Activity() {

    private lateinit var root: LinearLayout
    private val reqProjection = 41

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = Ui.BG
        window.navigationBarColor = Ui.BG
        root = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(18), dp(16), dp(18), dp(36)) }
        setContentView(ScrollView(this).apply { setBackgroundColor(Ui.BG); isFillViewport = true; addView(root) })
    }

    override fun onResume() {
        super.onResume()
        build()
    }

    private fun build() {
        root.removeAllViews()
        val head = Ui.row(this)
        head.addView(Ui.button(this, "←", Ui.CARD2, Ui.TEXT) { finish() }, Ui.wrap(this))
        head.addView(Ui.text(this, "Tela ao vivo", 22f, Ui.TEXT, true), Ui.weight(this, 12))
        root.addView(head)
        root.addView(Ui.text(this, "Como a tela de outro aparelho chega aqui quando você controla pelo KiwiRemote, e como a tela deste celular vai para os outros. O app tenta a ligação direta primeiro e, se não fechar, usa a nuvem.", 13f, Ui.MUTED), Ui.lp(this, 8))

        // qualidade e velocidade
        val q = Ui.card(this)
        q.addView(Ui.label(this, "Qualidade e velocidade"))
        q.addView(Ui.text(this, "Qualidade da imagem (vale para todas as opções). Mais baixa fica mais rápida.", 13f, Ui.MUTED), Ui.lp(this, 4))
        q.addView(choices(Prefs.QUALITY_NAMES, Prefs.liveQuality(this)) { Prefs.setLiveQuality(this, it); build() }, Ui.lp(this, 8))
        q.addView(Ui.text(this, "Quadros por segundo na ligação direta (opções 2 e 3). Um celular sem o vídeo fluido manda no máximo uns 3.", 13f, Ui.MUTED), Ui.lp(this, 12))
        q.addView(choices(Prefs.FPS_CHOICES.map { "$it" }, Prefs.FPS_CHOICES.indexOf(Prefs.liveFps(this))) { Prefs.setLiveFps(this, Prefs.FPS_CHOICES[it]); build() }, Ui.lp(this, 8))
        root.addView(q, Ui.lp(this, 16))

        // 1. nuvem
        val c1 = Ui.card(this)
        c1.addView(toggle("1. Nuvem mais leve", Prefs.liveCloudFast(this)) { Prefs.setLiveCloudFast(this, it) })
        c1.addView(Ui.text(this, "Funciona em qualquer rede, passando pela ponte na Vercel. Ligada: imagem menor e consultas rápidas enquanto alguém vê a tela (1 a 2 quadros por segundo). Gasta cota da Vercel a cada quadro. Desligada: volta ao jeito antigo, mais lento e mais econômico.", 13f, Ui.MUTED), Ui.lp(this, 4))
        root.addView(c1, Ui.lp(this, 14))

        // 2. wi-fi
        val c2 = Ui.card(this)
        c2.addView(toggle("2. Direto no mesmo Wi-Fi", Prefs.liveWifi(this)) { Prefs.setLiveWifi(this, it) })
        c2.addView(Ui.text(this, "Com os dois aparelhos na mesma rede, eles se falam sem passar pela Vercel. Tudo vai cifrado com o código secreto do aparelho controlado.", 13f, Ui.MUTED), Ui.lp(this, 4))
        c2.addView(Ui.text(this, "Porta deste aparelho: ${Prefs.livePort(this)}", 14f), Ui.lp(this, 10))
        c2.addView(Ui.secondary(this, "Mudar porta") {
            ask("Porta (1024 a 65535)", Prefs.livePort(this).toString(), InputType.TYPE_CLASS_NUMBER) {
                val v = it.toIntOrNull()
                if (v == null || v !in 1024..65535) toast("Use um número de 1024 a 65535.") else { Prefs.setLivePort(this, v); build() }
            }
        }, Ui.lp(this, 6))
        root.addView(c2, Ui.lp(this, 14))

        // 3. internet
        val c3 = Ui.card(this)
        val inet = Prefs.liveInternet(this)
        c3.addView(toggle("3. Vídeo pela internet", inet) { Prefs.setLiveInternet(this, it); build() })
        c3.addView(Ui.text(this, "Liga os dois aparelhos direto pela internet, de qualquer lugar, sem passar pela Vercel. Em algumas redes (muitas de 4G) a ligação não fecha e o app volta para a nuvem. Precisa estar ligada nos dois aparelhos.", 13f, Ui.MUTED), Ui.lp(this, 4))
        if (inet) {
            c3.addView(Ui.text(this, "Servidor de descoberta (STUN): ${Prefs.liveStun(this)}", 13f, Ui.TEXT), Ui.lp(this, 10))
            c3.addView(Ui.text(this, "Só diz a cada aparelho qual é o endereço dele na internet. Os padrões são gratuitos e não pedem conta. Se tiver um servidor seu, cole aqui (host:porta, separados por vírgula).", 12f, Ui.MUTED))
            val r = Ui.row(this)
            r.addView(Ui.secondary(this, "Usar o meu") {
                ask("Servidores STUN (host:porta)", Prefs.liveStun(this), InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI) {
                    if (LiveProto.stunServers(it).isEmpty()) toast("Escreva como host:porta, por exemplo stun.exemplo.com:3478.") else { Prefs.setLiveStun(this, it); build() }
                }
            }, Ui.weight(this))
            r.addView(Ui.secondary(this, "Padrão") { Prefs.setLiveStun(this, Prefs.DEFAULT_STUN); build() }, Ui.weight(this, 8))
            c3.addView(r, Ui.lp(this, 8))

            c3.addView(Ui.label(this, "Vídeo fluido neste celular"), Ui.lp(this, 16))
            if (Projection.active) {
                c3.addView(Ui.text(this, "Ligado ✓ O Android mostra o aviso de gravação de tela enquanto estiver ligado. Para desligar, toque no aviso do sistema ou em PARAR TUDO.", 13f, Ui.GREEN), Ui.lp(this, 4))
            } else {
                c3.addView(Ui.text(this, "Para este celular mandar a tela a até 30 quadros por segundo quando outro aparelho o controla. O Android pergunta se pode gravar a tela; ele pergunta de novo cada vez que o controle é ligado.", 13f, Ui.MUTED), Ui.lp(this, 4))
                c3.addView(Ui.button(this, "Permitir vídeo fluido") { askProjection() }, Ui.lp(this, 8))
            }
        }
        root.addView(c3, Ui.lp(this, 14))
    }

    private fun askProjection() {
        if (!RemoteService.running) return toast("Ligue o controle remoto primeiro (botão amarelo na tela inicial).")
        if (KiwiAccessibility.instance == null) return toast("Ligue a acessibilidade do KiwiRemote primeiro.")
        val mpm = getSystemService(MediaProjectionManager::class.java)
        try { startActivityForResult(mpm.createScreenCaptureIntent(), reqProjection) } catch (e: Exception) { toast("Este celular não deixou: ${e.message}") }
    }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != reqProjection) return
        if (resultCode != RESULT_OK || data == null) return toast("Vídeo fluido não ligado.")
        startForegroundService(Intent(this, RemoteService::class.java).setAction(RemoteService.ACTION_PROJECT)
            .putExtra("code", resultCode).putExtra("data", data))
        root.postDelayed({ build() }, 700)
    }

    private fun toggle(title: String, on: Boolean, change: (Boolean) -> Unit) = Ui.row(this).apply {
        addView(Ui.text(this@LiveSettingsActivity, title, 16f, Ui.TEXT, true), Ui.weight(this@LiveSettingsActivity))
        addView(Switch(this@LiveSettingsActivity).apply {
            isChecked = on
            setOnCheckedChangeListener { _, v -> change(v) }
        }, Ui.wrap(this@LiveSettingsActivity, 8))
    }

    private fun choices(labels: List<String>, selected: Int, pick: (Int) -> Unit) = Ui.row(this).apply {
        labels.forEachIndexed { i, l ->
            val sel = i == selected
            addView(Ui.button(this@LiveSettingsActivity, l, if (sel) Star.YELLOW else Ui.CARD2, if (sel) 0xFF16161E.toInt() else Ui.TEXT) { pick(i) }.apply {
                textSize = 13f; minWidth = 0; minimumWidth = 0; setPadding(dp(6), dp(6), dp(6), dp(6))
            }, Ui.weight(this@LiveSettingsActivity, if (i == 0) 0 else 6))
        }
    }

    private fun ask(title: String, value: String, type: Int, done: (String) -> Unit) {
        val input = EditText(this).apply { setText(value); setSingleLine(); inputType = type }
        val box = LinearLayout(this).apply { setPadding(dp(20), dp(8), dp(20), 0); addView(input, Ui.lp(this@LiveSettingsActivity, 0)) }
        AlertDialog.Builder(this).setTitle(title).setView(box)
            .setPositiveButton("OK") { _, _ -> if (input.text.isNotBlank()) done(input.text.toString().trim()) }
            .setNegativeButton("Cancelar", null).show()
    }

    private fun toast(s: String) = Toast.makeText(this, s, Toast.LENGTH_LONG).show()
}
