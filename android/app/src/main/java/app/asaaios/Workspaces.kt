package app.asaaios

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

/** Android side of the .asaworkspace format. Mirrors Services/WorkspaceService.cs. */
class Workspaces(private val ctx: Context) {
    private val prefs = ctx.getSharedPreferences("asa_workspaces", Context.MODE_PRIVATE)

    private fun items(): MutableList<JSONObject> {
        val result = mutableListOf<JSONObject>()
        try {
            val array = JSONArray(prefs.getString("items", "[]") ?: "[]")
            for (i in 0 until array.length()) array.optJSONObject(i)?.let { result.add(it) }
        } catch (_: Exception) { /* corrupt local data: start clean */ }
        return result
    }

    private fun persist(list: List<JSONObject>) =
        prefs.edit().putString("items", JSONArray(list).toString()).apply()

    fun all(): JSONArray {
        val array = JSONArray()
        items().forEach { array.put(it) }
        return array
    }

    fun save(workspace: JSONObject): JSONObject {
        val error = validate(workspace)
        if (error != null) return failure(error)
        val list = items()
        list.removeAll { it.optString("name") == workspace.optString("name") }
        list.add(copy(workspace).put("savedAt", java.time.Instant.now().toString()))
        persist(list)
        return JSONObject().put("success", true).put("workspace", workspace)
    }

    fun delete(name: String): JSONObject {
        val list = items()
        val found = list.firstOrNull { it.optString("name") == name }
            ?: return failure("Workspace not found.")
        list.remove(found)
        persist(list)
        return JSONObject().put("success", true).put("workspace", found)
    }

    fun import(json: String): JSONObject {
        val workspace = try { JSONObject(json) } catch (_: Exception) { return failure("Not a valid workspace file.") }
        return save(workspace)
    }

    fun export(name: String): String =
        items().firstOrNull { it.optString("name") == name }?.toString(2) ?: ""

    private fun validate(w: JSONObject): String? {
        if (w.optString("format") != "asaasinator-workspace" || w.optInt("version") != 1)
            return "Unsupported workspace format."
        val name = w.optString("name")
        if (name.isEmpty() || name.length > 48) return "Workspace name must be 1–48 characters."
        if (w.optString("windowMode", "tabs") !in setOf("tabs", "floating")) return "Unknown window mode."
        val entries = w.optJSONArray("entries") ?: JSONArray()
        if (entries.length() > 50) return "A workspace can hold at most 50 entries."
        for (i in 0 until entries.length()) {
            val e = entries.optJSONObject(i) ?: return "Invalid entry."
            val kind = e.optString("kind")
            if (kind !in setOf("app", "web")) return "Unknown entry kind."
            val uri = e.optString("uri")
            if (uri.length > 512 || e.optString("label").length > 120) return "Entry fields are too long."
            if (kind == "app" && !uri.startsWith("asaasinator://", ignoreCase = true))
                return "App entries must use asaasinator:// URIs."
            if (kind == "web" && !(uri.startsWith("https://", ignoreCase = true) || uri.startsWith("http://", ignoreCase = true)))
                return "Web entries must use http or https."
        }
        return null
    }

    private fun copy(w: JSONObject): JSONObject {
        val out = JSONObject()
        w.keys().forEach { out.put(it, w.get(it)) }
        return out
    }

    private fun failure(error: String) = JSONObject().put("success", false).put("error", error)
}
