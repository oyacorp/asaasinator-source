package app.asaaios

import android.content.Context
import android.content.Intent
import org.json.JSONArray
import org.json.JSONObject
import java.util.concurrent.Executors

interface UiHooks {
    fun openSettings()
    fun shareFile(fileName: String, content: String)
}

/** Implements shared/BRIDGE_API.md on Android. Wire format: JSON strings with `type` and `requestId` (same as the desktop IPC). */
class Host(
    private val ctx: Context,
    private val stores: Stores,
    private val registry: AppRegistry,
    private val llm: Llm,
    private val ui: UiHooks,
    private val send: (String) -> Unit
) {
    private val pool = Executors.newFixedThreadPool(3)
    private val themes = Themes(ctx)
    private val workspaces = Workspaces(ctx)

    fun post(raw: String) { pool.execute { dispatch(raw) } }

    private fun reply(type: String, req: JSONObject, build: JSONObject.() -> Unit = {}) {
        val o = JSONObject().put("type", type).put("requestId", req.optString("requestId")); o.build(); send(o.toString())
    }
    private fun fail(req: JSONObject, e: Throwable, type: String = "error") =
        reply(type, req) { put("success", false).put("ok", false).put("error", e.message ?: e.javaClass.simpleName) }

    private fun currentTheme(): String = stores.get("shell.theme", "browser").ifBlank { "browser" }

    private fun workspaceResult(req: JSONObject, type: String, result: JSONObject) {
        reply(type, req) {
            put("success", result.optBoolean("success"))
            val ws = result.optJSONObject("workspace")
            if (ws != null) put("workspace", ws)
            val error = result.optString("error")
            if (error.isNotEmpty()) put("error", error)
        }
    }

    private fun themeResult(req: JSONObject, type: String, result: JSONObject) {
        reply(type, req) {
            put("success", result.optBoolean("success"))
            val theme = result.optJSONObject("theme")
            if (theme != null) put("theme", theme)
            val error = result.optString("error")
            if (error.isNotEmpty()) put("error", error)
        }
        if (result.optBoolean("success"))
            reply("themeList", JSONObject()) { put("themes", themes.all()).put("current", currentTheme()) }
    }

    private fun dispatch(raw: String) {
        val m = try { JSONObject(raw) } catch (e: Exception) { return }
        try {
            when (val t = m.optString("type")) {
                "__shimReady", "ready" -> hostReady(m)
                "capabilities" -> reply("capabilities", m) { put("capabilities", caps()) }
                "ping" -> reply("pong", m)
                "models" -> reply("models", m) { val a = llm.modelList(); put("free", JSONArray()).put("paid", JSONArray()).put("all", a) }
                "storefront" -> reply("storefront", m) { put("storefront", JSONObject().put("dataSources", JSONArray()).put("templates", JSONArray()).put("apps", JSONArray()).put("models", JSONArray())) }
                "appList" -> reply("appList", m) { put("apps", JSONArray(registry.list())) }
                "appSave" -> appSave(m)
                "appOpen" -> appOpen(m)
                "appDelete" -> { registry.delete(ManifestTools.nameFromUri(m.getString("name"))); reply("appDeleted", m) { put("success", true) }; reply("appList", JSONObject()) { put("apps", JSONArray(registry.list())) } }
                "appExport" -> appExport(m)
                "appInspect" -> reply("packagePreview", m) { put("preview", ManifestTools.preview(ManifestTools.parsePackage(m.getString("json")))) }
                "appImport" -> appImport(m)
                "settingsGet" -> reply("settings", m) { put("values", stores.shellValues()) }
                "settingsSet" -> {
                    val key = m.getString("key")
                    val value = m.optString("value")
                    stores.set("shell.$key", if (key == "defaultLaunch" && value != "devbrowser") "shell" else value)
                    reply("settings", m) { put("values", stores.shellValues()) }
                }
                "setTheme" -> { stores.set("shell.theme", m.optString("theme")) }
                "themeList" -> reply("themeList", m) { put("themes", themes.all()).put("current", currentTheme()) }
                "themeSave" -> themeResult(m, "themeSaved", themes.save(m.getJSONObject("theme")))
                "themeDelete" -> themeResult(m, "themeDeleted", themes.delete(m.optString("id")))
                "themeDuplicate" -> themeResult(m, "themeDuplicated", themes.duplicate(m.optString("id"), m.optString("name").ifBlank { null }))
                "workspaceList" -> reply("workspaceList", m) { put("workspaces", workspaces.all()) }
                "workspaceSave" -> workspaceResult(m, "workspaceSaved", workspaces.save(m.getJSONObject("workspace")))
                "workspaceDelete" -> workspaceResult(m, "workspaceDeleted", workspaces.delete(m.optString("name")))
                "workspaceImport" -> workspaceResult(m, "workspaceImported", workspaces.import(m.optString("json")))
                "workspaceExport" -> {
                    val json = workspaces.export(m.optString("name"))
                    if (json.isEmpty()) reply("workspaceExported", m) { put("success", false).put("error", "Workspace not found.") }
                    else { ui.shareFile(m.optString("name") + ".asaworkspace", json); reply("workspaceExported", m) { put("success", true).put("json", json) } }
                }
                "browserNavigate" -> {
                    val url = m.optString("url")
                    if (url.startsWith("http://", true) || url.startsWith("https://", true)) {
                        ctx.startActivity(Intent(Intent.ACTION_VIEW, android.net.Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                        reply("browserState", m) { put("success", true).put("url", url) }
                    } else reply("browserState", m) { put("success", false).put("error", "Only http(s) links open on Android.") }
                }
                "generate" -> generate(m)
                "fetch" -> fetch(m)
                "storageGet" -> reply("storageResult", m) { put("success", true).put("value", stores.appStorage(m.getString("appId")).getString(m.getString("key"), null) ?: JSONObject.NULL) }
                "storageSet" -> { stores.appStorage(m.getString("appId")).edit().putString(m.getString("key"), m.optString("value")).apply(); reply("storageResult", m) { put("success", true) } }
                "storageRemove" -> { stores.appStorage(m.getString("appId")).edit().remove(m.getString("key")).apply(); reply("storageResult", m) { put("success", true) } }
                "launchPackage" -> launchPackage(m)
                "nativeSettings" -> ui.openSettings()
                // Filesystem access is desktop-only. Answer cleanly so the shell
                // shows a disabled toggle instead of a generic bridge error.
                "devFsState" -> reply("devFsState", m) { put("enabled", false).put("root", "") }
                "devFsDisable" -> reply("devFsDisable", m) { put("success", true).put("enabled", false).put("root", "") }
                "devFsEnable", "devFsChooseRoot", "devFsRead", "devFsWrite", "devFsList" ->
                    reply(t, m) { put("success", false).put("error", "Dev filesystem access is not supported on Android.") }
                else -> reply("error", m) { put("success", false).put("ok", false).put("error", "Message type '$t' is not supported on Android.") }
            }
        } catch (e: Throwable) { fail(m, e) }
    }

    private fun caps() = JSONObject().put("host", "android").put("bridgeVersion", 1)
        .put("dataSourceTypes", JSONArray(listOf("JSON_API", "HTML_REGEX", "NONE")))
        .put("messages", JSONArray(listOf("models", "appList", "appSave", "appOpen", "appDelete", "appExport", "appInspect", "appImport",
            "settingsGet", "settingsSet", "generate", "fetch", "storageGet", "storageSet", "storageRemove", "launchPackage", "nativeSettings",
            "themeList", "themeSave", "themeDelete", "themeDuplicate", "devFsState",
            "workspaceList", "workspaceSave", "workspaceDelete", "workspaceImport", "workspaceExport", "browserNavigate")))

    fun hostReady(req: JSONObject) = reply("hostReady", req) {
        put("providers", JSONArray(llm.available().map { it.label })).put("plugins", JSONArray())
            .put("theme", currentTheme()).put("defaultLaunch",
                if (stores.get("shell.defaultLaunch", "shell") == "devbrowser") "devbrowser" else "shell")
            .put("appControlsThemeDefault", if (BuildConfig.EDITION == "shell") "off" else "on")
            .put("mountMode", "iframe").put("streaming", false)
            .put("host", "android").put("bridgeVersion", 1).put("capabilities", caps())
            .put("brand", JSONObject().put("productName", BuildConfig.PRODUCT_NAME).put("osName", BuildConfig.OS_NAME))
    }

    private fun appSave(m: JSONObject) {
        val manifest = ManifestTools.normalize(m.getJSONObject("manifest")).also { ManifestTools.validate(it) }
        val name = m.optString("name").ifBlank { manifest.getString("appId") }.let { ManifestTools.slug(it) }
        val app = registry.save(name, m.optString("tier", "free"), manifest)
        reply("appSaved", m) { put("success", true).put("app", app).put("uri", ManifestTools.uriFor(name)) }
    }

    private fun appOpen(m: JSONObject) {
        val pkg = registry.load(ManifestTools.nameFromUri(m.getString("uri")))
        if (pkg == null) reply("appResolved", m) { put("success", false).put("error", "No saved app with that name.") }
        else reply("appResolved", m) { put("success", true).put("manifest", pkg.getJSONObject("manifest")) }
    }

    private fun appExport(m: JSONObject) {
        val manifest = ManifestTools.normalize(m.getJSONObject("manifest")).also { ManifestTools.validate(it) }
        val name = ManifestTools.slug(m.optString("name").ifBlank { manifest.getString("appId") })
        val json = ManifestTools.buildPackage(name, m.optString("tier", "free"), manifest).toString(2)
        ui.shareFile("$name.asaapp", json) // WebView cannot download blobs; the host hands the file to the share sheet
        reply("appExportResult", m) { put("success", true).put("json", json).put("fileName", "$name.asaapp") }
    }

    private fun appImport(m: JSONObject) {
        val pkg = ManifestTools.parsePackage(m.getString("json"))
        val name = pkg.getString("name")
        val app = registry.save(name, pkg.optString("tier", "free"), pkg.getJSONObject("manifest"))
        reply("appImported", m) { put("success", true).put("manifest", pkg.getJSONObject("manifest")).put("app", app).put("uri", ManifestTools.uriFor(name)) }
    }

    private fun generate(m: JSONObject) {
        val manifest = llm.generate(m.getString("prompt"), m.optString("modelId").ifBlank { null })
        reply("generateResult", m) { put("success", true).put("manifest", manifest) }
    }

    private fun fetch(m: JSONObject) {
        val data = Net.fetchData(m.getJSONObject("dataSource"))
        reply("fetchResult", m) { put("success", true).put("data", data) }
    }

    private fun launchPackage(m: JSONObject) {
        val pkg = m.getString("package")
        val intent = ctx.packageManager.getLaunchIntentForPackage(pkg)
        if (intent == null) { reply("launchResult", m) { put("success", false).put("error", "Package not installed or not launchable: $pkg") }; return }
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        ctx.startActivity(intent)
        reply("launchResult", m) { put("success", true) }
    }
}
