package app.asaaios

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

/**
 * Android side of the shell's Theme Studio. Built-in themes are code-defined
 * and immutable; custom themes are validated before they are persisted and
 * can be edited, duplicated and deleted. Mirrors Services/ThemeService.cs.
 */
class Themes(private val ctx: Context) {
    private val prefs = ctx.getSharedPreferences("asa_themes", Context.MODE_PRIVATE)
    private val colorPattern = Regex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")
    private val radiusPattern = Regex("^\\d{1,3}px$")
    private val idPattern = Regex("^custom-[a-z0-9-]{1,48}$")
    private val backdrops = setOf("none", "blue", "warm", "aurora", "nord", "neon")

    private fun tokens(bg: String, grad: String, panel: String, panel2: String, border: String,
                       text: String, muted: String, accent: String, accent2: String,
                       ok: String, warn: String, err: String, radius: String) = JSONObject()
        .put("bg", bg).put("bgGrad", grad).put("panel", panel).put("panel2", panel2)
        .put("border", border).put("text", text).put("muted", muted)
        .put("accent", accent).put("accent2", accent2).put("ok", ok)
        .put("warn", warn).put("err", err).put("radius", radius)

    private val defaults: List<JSONObject> = listOf(
        def("browser", "Browser", tokens("#f1f3f6", "none", "#ffffff", "#f8f9fb", "#d9dee6", "#202124", "#5f6368", "#1a73e8", "#188038", "#188038", "#e37400", "#d93025", "10px")),
        def("light", "Light", tokens("#fbf7f0", "warm", "#fffdf9", "#faf5ec", "#e7dcc9", "#3b2f24", "#8a7a68", "#b45309", "#0f766e", "#188038", "#e37400", "#d93025", "14px")),
        def("midnight", "Midnight", tokens("#0a0e16", "blue", "#111827", "#151d2c", "#26324a", "#e8eefb", "#8b9ab3", "#5b8cff", "#22d3ee", "#34d399", "#fbbf24", "#fb7185", "14px")),
        def("aurora", "Aurora", tokens("#071018", "aurora", "#0d1b26", "#102431", "#1e4352", "#d8f3f7", "#7fb0bd", "#22d3ee", "#a78bfa", "#34d399", "#fbbf24", "#fb7185", "16px")),
        def("nord", "Nord", tokens("#2e3440", "nord", "#3b4252", "#434c5e", "#4c566a", "#eceff4", "#a9b4c6", "#88c0d0", "#a3be8c", "#a3be8c", "#ebcb8b", "#bf616a", "12px")),
        def("cyberpunk", "Cyberpunk", tokens("#08020f", "neon", "#12051e", "#1a0a2b", "#5b1a6b", "#fdf4ff", "#c084fc", "#ff2bd6", "#39ff14", "#39ff14", "#ffe066", "#ff4d6d", "4px")),
        def("dark", "Dark", tokens("#121317", "none", "#1c1e24", "#24272e", "#353944", "#f2f4f8", "#a0a8b8", "#7aa2f7", "#9ece6a", "#4ade80", "#fbbf24", "#fb7185", "12px"))
    )

    private fun def(id: String, name: String, tokens: JSONObject) = JSONObject()
        .put("id", id).put("name", name).put("builtin", true).put("tokens", tokens)

    private fun custom(): MutableList<JSONObject> {
        val result = mutableListOf<JSONObject>()
        val raw = prefs.getString("custom", "[]") ?: "[]"
        try {
            val array = JSONArray(raw)
            for (i in 0 until array.length()) {
                val item = array.optJSONObject(i) ?: continue
                result.add(item.put("builtin", false))
            }
        } catch (_: Exception) { /* corrupt local data: start clean */ }
        return result
    }

    private fun persist(items: List<JSONObject>) =
        prefs.edit().putString("custom", JSONArray(items).toString()).apply()

    fun all(): JSONArray {
        val array = JSONArray()
        defaults.forEach { array.put(it) }
        custom().forEach { array.put(it) }
        return array
    }

    fun find(id: String): JSONObject? = all().let { array ->
        (0 until array.length()).map { array.getJSONObject(it) }.firstOrNull { it.optString("id") == id }
    }

    fun isBuiltin(id: String): Boolean = defaults.any { it.optString("id") == id }

    fun save(theme: JSONObject): JSONObject {
        val id = theme.optString("id").trim()
        if (id.isNotEmpty() && isBuiltin(id)) return failure("Built-in themes cannot be edited. Duplicate one to make your own.")
        val name = theme.optString("name").trim()
        if (name.isEmpty() || name.length > 48) return failure("Theme name must be 1–48 characters.")
        val values = theme.optJSONObject("tokens") ?: return failure("Theme tokens are missing.")
        val error = validate(values)
        if (error != null) return failure(error)

        val items = custom()
        var target = items.firstOrNull { it.optString("id") == id }
        if (id.isNotEmpty() && target == null && !idPattern.matches(id))
            return failure("Theme id must start with 'custom-' and contain only lowercase letters, digits and dashes.")
        val finalTarget = target ?: JSONObject().put("id", newId(name, items)).put("builtin", false).also { items.add(it) }
        finalTarget.put("name", name).put("tokens", copy(values)).put("builtin", false)
        persist(items)
        return JSONObject().put("success", true).put("theme", finalTarget)
    }

    fun delete(id: String): JSONObject {
        if (isBuiltin(id)) return failure("Built-in themes cannot be deleted.")
        val items = custom()
        val removed = items.firstOrNull { it.optString("id") == id } ?: return failure("Theme not found.")
        items.remove(removed)
        persist(items)
        return JSONObject().put("success", true).put("theme", removed)
    }

    fun duplicate(id: String, requestedName: String?): JSONObject {
        val source = find(id) ?: return failure("Theme not found.")
        val base = (if (requestedName.isNullOrBlank()) source.optString("name") + " copy" else requestedName.trim())
        val items = custom()
        var name = base
        var suffix = 2
        while (allNames().contains(name)) { name = "$base $suffix"; suffix++ }
        val copy = JSONObject().put("id", newId(name, items)).put("name", name)
            .put("builtin", false).put("tokens", copy(source.getJSONObject("tokens")))
        items.add(copy)
        persist(items)
        return JSONObject().put("success", true).put("theme", copy)
    }

    private fun allNames(): Set<String> = all().let { array ->
        (0 until array.length()).map { array.getJSONObject(it).optString("name") }.toSet()
    }

    private fun newId(name: String, existing: List<JSONObject>): String {
        var slug = name.lowercase().replace(Regex("[^a-z0-9]+"), "-").trim('-')
        if (slug.isEmpty()) slug = "theme"
        if (slug.length > 36) slug = slug.take(36).trim('-')
        var id = "custom-$slug"
        var suffix = 2
        while (existing.any { it.optString("id") == id }) { id = "custom-$slug-$suffix"; suffix++ }
        return id
    }

    private fun validate(t: JSONObject): String? {
        val colors = listOf("bg", "panel", "panel2", "border", "text", "muted", "accent", "accent2", "ok", "warn", "err")
        if (colors.any { !colorPattern.matches(t.optString(it)) }) return "Colors must be hex values such as #1a73e8 or #fff."
        if (!backdrops.contains(t.optString("bgGrad"))) return "Unknown backdrop preset."
        if (!radiusPattern.matches(t.optString("radius"))) return "Corner radius must be a pixel value such as 12px."
        return null
    }

    private fun copy(t: JSONObject): JSONObject {
        val out = JSONObject()
        t.keys().forEach { out.put(it, t.get(it)) }
        return out
    }

    private fun failure(error: String) = JSONObject().put("success", false).put("error", error)
}
