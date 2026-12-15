package app.asaaios

import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant

/** Parses LLM output into an .asaapp manifest and validates it. Mirrors the schema in docs/FULL_DOCS.md section 11. */
object ManifestTools {
    private val THEMES = setOf("browser", "light", "midnight", "aurora", "nord", "cyberpunk")
    private val SOURCE_TYPES = setOf("JSON_API", "HTML_DOM", "HTML_REGEX", "NONE")
    const val MAX_BYTES = 400_000
    private val NAME_RE = Regex("^[a-z0-9-]{2,48}$")

    fun slug(s: String): String {
        val t = s.lowercase().replace(Regex("[^a-z0-9-]+"), "-").trim('-')
        return if (t.length >= 2) t.take(48).trim('-') else "app-" + Integer.toHexString(s.hashCode()).take(6)
    }

    fun nameFromUri(uri: String): String =
        slug(uri.removePrefix("asaasinator://").removeSuffix(".faketld"))

    fun uriFor(name: String) = "asaasinator://$name.faketld"
    fun validName(n: String) = NAME_RE.matches(n)

    /** Strip markdown fences and take the outermost JSON object. */
    fun extractJson(text: String): JSONObject {
        var t = text.trim()
        t = t.replace(Regex("^```[a-zA-Z]*\\s*"), "").replace(Regex("\\s*```$"), "")
        val a = t.indexOf('{'); val b = t.lastIndexOf('}')
        require(a >= 0 && b > a) { "Model reply contained no JSON object." }
        return JSONObject(t.substring(a, b + 1))
    }

    /** Normalizes ids, theme and data source, then validates. Throws IllegalArgumentException with a readable reason. */
    fun parseAndValidate(text: String): JSONObject = normalize(extractJson(text)).also { validate(it) }

    fun normalize(m: JSONObject): JSONObject {
        val name = m.optString("appName", "").ifBlank { m.optString("appId", "App") }
        m.put("appName", name)
        m.put("appId", slug(m.optString("appId", "").ifBlank { name }))
        val theme = m.optString("theme", "browser").lowercase()
        m.put("theme", if (theme in THEMES) theme else "browser")
        val ds = m.optJSONObject("dataSource") ?: JSONObject().put("type", "NONE")
        ds.put("type", ds.optString("type", "NONE").uppercase().replace("-", "_"))
        m.put("dataSource", ds)
        val ui = m.optJSONObject("ui") ?: JSONObject()
        var html = ui.optString("html", "")
        if (!html.contains("app-root")) html = "<div id='app-root'>$html</div>"
        ui.put("html", html).put("css", ui.optString("css", "")).put("js", ui.optString("js", ""))
        m.put("ui", ui)
        return m
    }

    fun validate(m: JSONObject) {
        val errs = ArrayList<String>()
        if (!m.has("appId") || m.getString("appId").isBlank()) errs += "appId missing"
        if (m.optString("appName").isBlank()) errs += "appName missing"
        val ds = m.optJSONObject("dataSource")
        if (ds == null) errs += "dataSource missing" else {
            val type = ds.optString("type")
            if (type !in SOURCE_TYPES) errs += "dataSource.type must be one of $SOURCE_TYPES"
            if (type != "NONE") {
                val url = ds.optString("url")
                if (!(url.startsWith("https://") || url.startsWith("http://"))) errs += "dataSource.url must be http(s)"
            }
        }
        val ui = m.optJSONObject("ui")
        if (ui == null) errs += "ui missing" else for (k in listOf("html", "css", "js")) if (!ui.has(k)) errs += "ui.$k missing"
        if (m.toString().toByteArray().size > MAX_BYTES) errs += "manifest larger than $MAX_BYTES bytes"
        require(errs.isEmpty()) { "Invalid manifest: " + errs.joinToString("; ") }
    }

    fun buildPackage(name: String, tier: String, manifest: JSONObject): JSONObject =
        JSONObject().put("format", "asaasinator-app").put("version", 1).put("exportedAt", Instant.now().toString())
            .put("name", name).put("tier", tier).put("manifest", manifest)

    /** Validates an imported .asaapp package and returns it. */
    fun parsePackage(json: String): JSONObject {
        require(json.length <= MAX_BYTES + 2000) { "Package too large." }
        val p = JSONObject(json)
        require(p.optString("format") == "asaasinator-app") { "Not an asaasinator-app package." }
        require(p.optInt("version") == 1) { "Unsupported package version." }
        require(validName(p.optString("name"))) { "Invalid package name." }
        validate(p.getJSONObject("manifest"))
        return p
    }

    fun preview(p: JSONObject): JSONObject {
        val m = p.getJSONObject("manifest")
        val ds = m.getJSONObject("dataSource")
        val warnings = JSONArray()
        if (ds.optString("type") == "HTML_DOM") warnings.put("HTML_DOM data sources are not supported on Android yet.")
        val src = if (ds.optString("type") == "NONE") JSONArray() else JSONArray().put(ds.optString("type") + " " + ds.optString("url"))
        return JSONObject().put("name", p.getString("name")).put("title", m.optString("appName"))
            .put("description", m.optString("description", "")).put("subtitle", m.optString("subtitle", ""))
            .put("theme", m.optString("theme")).put("dataSources", src).put("permissions", JSONArray()).put("warnings", warnings)
    }
}
