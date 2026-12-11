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

    /**
     * Lê um endereço MCP do KiwiRemote colado pelo usuário: https://servidor/mcp/TOKEN.
     * Devolve (servidor, token) ou null.
     */
    fun parseMcpUrl(raw: String): Pair<String, String>? {
        val m = Regex("^(https://[^\\s/]+(?:/[^\\s]*?)?)/mcp/([A-Za-z0-9_-]{20,128})/?$").find(raw.trim()) ?: return null
        return m.groupValues[1].trimEnd('/') to m.groupValues[2]
    }
}
