package app.asaaios

import org.json.JSONArray
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL

/** Native HTTP used by the bridge `fetch` and by the LLM clients. */
object Net {
    const val MAX_BYTES = 8 * 1024 * 1024

    class HttpResult(val code: Int, val body: String)

    fun request(url: String, method: String = "GET", headers: Map<String, String> = emptyMap(), body: String? = null, timeoutMs: Int = 60_000): HttpResult {
        val u = URL(url)
        require(u.protocol == "https" || u.protocol == "http") { "Only http(s) is allowed." }
        val c = u.openConnection() as HttpURLConnection
        c.requestMethod = method
        c.connectTimeout = 15_000
        c.readTimeout = timeoutMs
        c.instanceFollowRedirects = true
        headers.forEach { (k, v) -> c.setRequestProperty(k, v) }
        if (body != null) { c.doOutput = true; c.outputStream.use { it.write(body.toByteArray()) } }
        val code = c.responseCode
        val stream = if (code in 200..399) c.inputStream else c.errorStream
        val bytes = stream?.use { s ->
            val buf = java.io.ByteArrayOutputStream()
            val tmp = ByteArray(16 * 1024)
            while (true) {
                val n = s.read(tmp); if (n < 0) break
                buf.write(tmp, 0, n)
                require(buf.size() <= MAX_BYTES) { "Response larger than 8 MB." }
            }
            buf.toByteArray()
        } ?: ByteArray(0)
        return HttpResult(code, String(bytes, Charsets.UTF_8))
    }

    /** Bridge `fetch`: JSON_API, HTML_REGEX, NONE. Returns the `data` value the shell passes to renderData. */
    fun fetchData(ds: JSONObject): Any {
        when (ds.optString("type")) {
            "NONE" -> return JSONObject().put("message", "No data source configured.")
            "JSON_API" -> {
                val r = request(ds.getString("url"), headers = mapOf("Accept" to "application/json"))
                require(r.code in 200..299) { "HTTP ${r.code}" }
                val t = r.body.trim()
                return if (t.startsWith("[")) JSONArray(t) else JSONObject(t)
            }
            "HTML_REGEX" -> {
                val r = request(ds.getString("url"))
                require(r.code in 200..299) { "HTTP ${r.code}" }
                val pattern = ds.optString("selectorOrRegex")
                val re = Regex(pattern)
                val names = Regex("\\(\\?<([A-Za-z][A-Za-z0-9]*)>").findAll(pattern).map { it.groupValues[1] }.toList()
                val matches = JSONArray()
                for (m in re.findAll(r.body).take(300)) {
                    val g = JSONObject()
                    for (n in names) m.groups[n]?.let { g.put(n, it.value) }
                    matches.put(JSONObject().put("index", m.range.first).put("value", m.value).put("groups", g))
                }
                return JSONObject().put("pattern", pattern).put("count", matches.length()).put("matches", matches)
            }
            else -> throw IllegalArgumentException("Data source type ${ds.optString("type")} is not supported on Android yet.")
        }
    }
}
