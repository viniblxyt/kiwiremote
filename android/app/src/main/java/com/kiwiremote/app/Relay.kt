package com.kiwiremote.app

import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

/** Conversa com a ponte na Vercel. Tudo síncrono: chame fora da thread principal. */
object Relay {
    fun post(url: String, body: JSONObject, bearer: String? = null, timeoutMs: Int = 20000): JSONObject {
        val conn = URL(url).openConnection() as HttpURLConnection
        try {
            conn.requestMethod = "POST"
            conn.connectTimeout = 15000
            conn.readTimeout = timeoutMs
            conn.doOutput = true
            conn.setRequestProperty("Content-Type", "application/json")
            conn.setRequestProperty("Accept", "application/json, text/event-stream")
            if (bearer != null) conn.setRequestProperty("Authorization", "Bearer $bearer")
            conn.outputStream.use { it.write(body.toString().toByteArray(Charsets.UTF_8)) }
            val code = conn.responseCode
            val stream = if (code in 200..299) conn.inputStream else conn.errorStream
            val text = stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() } ?: ""
            val obj = try { JSONObject(text) } catch (e: Exception) { JSONObject().put("error", "HTTP $code") }
            if (code !in 200..299 && !obj.has("error")) obj.put("error", "HTTP $code")
            return obj
        } finally {
            conn.disconnect()
        }
    }

    fun app(server: String, op: String, token: String, body: JSONObject): JSONObject =
        post("$server/app/$op", body, token)

    /**
     * Chama uma ferramenta MCP no endereço de outro aparelho (tela "Controlar").
     * Devolve o "result" do MCP: { content: [...], isError }.
     */
    fun callTool(server: String, token: String, tool: String, args: JSONObject): JSONObject {
        val req = JSONObject()
            .put("jsonrpc", "2.0").put("id", System.nanoTime() % 1_000_000)
            .put("method", "tools/call")
            .put("params", JSONObject().put("name", tool).put("arguments", args))
        val res = post("$server/mcp/$token", req, null, 60000)
        res.optJSONObject("error")?.let { throw IOException(it.optString("message", "erro")) }
        if (res.has("error")) throw IOException(res.optString("error"))
        return res.optJSONObject("result") ?: throw IOException("resposta vazia")
    }

    fun textOf(result: JSONObject): String {
        val c = result.optJSONArray("content") ?: JSONArray()
        val sb = StringBuilder()
        for (i in 0 until c.length()) {
            val o = c.getJSONObject(i)
            if (o.optString("type") == "text") sb.append(o.optString("text")).append('\n')
        }
        return sb.toString().trim()
    }

    fun imageOf(result: JSONObject): String? {
        val c = result.optJSONArray("content") ?: return null
        for (i in 0 until c.length()) {
            val o = c.getJSONObject(i)
            if (o.optString("type") == "image") return o.optString("data")
        }
        return null
    }
}
