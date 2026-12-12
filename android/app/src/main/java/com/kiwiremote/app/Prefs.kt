package com.kiwiremote.app

import android.content.Context
import android.os.Build
import android.util.Base64
import org.json.JSONArray
import org.json.JSONObject
import java.security.MessageDigest
import java.security.SecureRandom

/**
 * Outro aparelho que este controla. [direct] = conectado colando o endereço MCP dele (só deste para ele);
 * senão, vinculado por código (nos dois sentidos). [server] vazio = o mesmo servidor deste aparelho.
 */
data class Linked(val token: String, val name: String, val platform: String, val server: String = "", val direct: Boolean = false) {
    val channel: String get() = Prefs.channelOf(token)
}

/** Configurações guardadas no aparelho: token secreto, nome, servidor e aparelhos vinculados. */
object Prefs {
    const val DEFAULT_SERVER = "https://kiwiremote-relay.vercel.app"
    private const val FILE = "kiwiremote"

    private fun sp(c: Context) = c.getSharedPreferences(FILE, Context.MODE_PRIVATE)

    fun token(c: Context): String {
        val p = sp(c)
        var t = p.getString("token", null)
        if (t.isNullOrEmpty()) {
            t = newToken()
            p.edit().putString("token", t).apply()
        }
        return t
    }

    fun regenerateToken(c: Context): String {
        val t = newToken()
        sp(c).edit().putString("token", t).apply()
        return t
    }

    private fun newToken(): String {
        val b = ByteArray(32)
        SecureRandom().nextBytes(b)
        return Base64.encodeToString(b, Base64.URL_SAFE or Base64.NO_PADDING or Base64.NO_WRAP)
    }

    fun channelOf(token: String): String {
        val d = MessageDigest.getInstance("SHA-256").digest(("kiwiremote:$token").toByteArray())
        return d.joinToString("") { "%02x".format(it) }.substring(0, 40)
    }

    fun server(c: Context): String = (sp(c).getString("server", null) ?: DEFAULT_SERVER).trimEnd('/')
    fun setServer(c: Context, s: String) {
        val v = s.trim().trimEnd('/')
        sp(c).edit().putString("server", if (v.startsWith("https://")) v else DEFAULT_SERVER).apply()
    }

    fun name(c: Context): String = sp(c).getString("name", null) ?: (Build.MODEL ?: "Celular")
    fun setName(c: Context, n: String) { sp(c).edit().putString("name", n.trim().take(40)).apply() }

    fun mcpUrl(c: Context) = "${server(c)}/mcp/${token(c)}"

    /** O usuário quer o controle ligado (sobrevive a reinício do celular). */
    fun enabled(c: Context) = sp(c).getBoolean("enabled", false)
    fun setEnabled(c: Context, on: Boolean) { sp(c).edit().putBoolean("enabled", on).apply() }

    fun linked(c: Context): List<Linked> {
        val raw = sp(c).getString("linked", "[]") ?: "[]"
        return try {
            val a = JSONArray(raw)
            (0 until a.length()).map {
                val o = a.getJSONObject(it)
                Linked(o.getString("token"), o.optString("name", "aparelho"), o.optString("platform", ""),
                    o.optString("server", ""), o.optBoolean("direct", false))
            }
        } catch (e: Exception) { emptyList() }
    }

    private fun saveLinked(c: Context, list: List<Linked>) {
        val a = JSONArray()
        list.take(12).forEach {
            a.put(JSONObject().put("token", it.token).put("name", it.name).put("platform", it.platform)
                .put("server", it.server).put("direct", it.direct))
        }
        sp(c).edit().putString("linked", a.toString()).apply()
    }

    fun addLinked(c: Context, l: Linked) {
        if (l.token == token(c)) return
        saveLinked(c, linked(c).filter { it.token != l.token } + l)
    }

    fun removeLinked(c: Context, token: String) { saveLinked(c, linked(c).filter { it.token != token }) }

    fun serverOf(c: Context, l: Linked) = l.server.ifEmpty { server(c) }

    // ---------- tela ao vivo (as 3 opções) ----------
    // 1. nuvem mais leve (padrão ligada)  2. direto no mesmo Wi-Fi (padrão ligada)  3. vídeo pela internet (padrão desligada)
    const val DEFAULT_PORT = 47800
    const val DEFAULT_STUN = "stun.l.google.com:19302, stun.cloudflare.com:3478"
    val QUALITY_NAMES = listOf("Baixa", "Média", "Alta")
    val FPS_CHOICES = listOf(3, 5, 10, 15, 20, 30)

    fun liveCloudFast(c: Context) = sp(c).getBoolean("live_cloud", true)
    fun setLiveCloudFast(c: Context, v: Boolean) { sp(c).edit().putBoolean("live_cloud", v).apply() }
    fun liveWifi(c: Context) = sp(c).getBoolean("live_wifi", true)
    fun setLiveWifi(c: Context, v: Boolean) { sp(c).edit().putBoolean("live_wifi", v).apply() }
    fun liveInternet(c: Context) = sp(c).getBoolean("live_internet", false)
    fun setLiveInternet(c: Context, v: Boolean) { sp(c).edit().putBoolean("live_internet", v).apply() }
    /** 0 = baixa, 1 = média, 2 = alta. */
    fun liveQuality(c: Context) = sp(c).getInt("live_quality", 1).coerceIn(0, 2)
    fun setLiveQuality(c: Context, v: Int) { sp(c).edit().putInt("live_quality", v.coerceIn(0, 2)).apply() }
    fun liveFps(c: Context) = sp(c).getInt("live_fps", 10).let { if (it in FPS_CHOICES) it else 10 }
    fun setLiveFps(c: Context, v: Int) { sp(c).edit().putInt("live_fps", v).apply() }
    fun livePort(c: Context) = sp(c).getInt("live_port", DEFAULT_PORT).let { if (it in 1024..65535) it else DEFAULT_PORT }
    fun setLivePort(c: Context, v: Int) { sp(c).edit().putInt("live_port", if (v in 1024..65535) v else DEFAULT_PORT).apply() }
    fun liveStun(c: Context): String = sp(c).getString("live_stun", null)?.takeIf { it.isNotBlank() } ?: DEFAULT_STUN
    fun setLiveStun(c: Context, v: String) { sp(c).edit().putString("live_stun", v.trim().take(200)).apply() }

    /** Lado maior da imagem da prévia (pixels) para a qualidade escolhida. */
    fun liveSide(c: Context) = when (liveQuality(c)) { 0 -> 540; 1 -> 720; else -> 1080 }
    fun liveJpeg(c: Context) = when (liveQuality(c)) { 0 -> 40; 1 -> 55; else -> 70 }

    /**
     * Lê um endereço MCP do KiwiRemote colado pelo usuário: https://servidor/mcp/TOKEN.
     * Devolve (servidor, token) ou null.
     */
    fun parseMcpUrl(raw: String): Pair<String, String>? {
        val m = Regex("^(https://[^\\s/]+(?:/[^\\s]*?)?)/mcp/([A-Za-z0-9_-]{20,128})/?$").find(raw.trim()) ?: return null
        return m.groupValues[1].trimEnd('/') to m.groupValues[2]
    }
}
