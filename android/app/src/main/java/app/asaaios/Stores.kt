package app.asaaios

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey
import org.json.JSONObject
import java.io.File

/** Non-secret settings (plain prefs) and API keys (EncryptedSharedPreferences, Android Keystore master key). */
class Stores(private val ctx: Context) {
    val settings: SharedPreferences = ctx.getSharedPreferences("asa_settings", Context.MODE_PRIVATE)

    private val secrets: SharedPreferences by lazy {
        val key = MasterKey.Builder(ctx).setKeyScheme(MasterKey.KeyScheme.AES256_GCM).build()
        EncryptedSharedPreferences.create(
            ctx, "asa_secrets", key,
            EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
            EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM
        )
    }

    fun getKey(provider: String): String = secrets.getString("key.$provider", "") ?: ""
    fun hasKey(provider: String): Boolean = getKey(provider).isNotEmpty()
    fun setKey(provider: String, value: String) {
        secrets.edit().apply { if (value.isEmpty()) remove("key.$provider") else putString("key.$provider", value) }.apply()
    }

    fun get(key: String, def: String = ""): String = settings.getString(key, def) ?: def
    fun set(key: String, value: String) { settings.edit().putString(key, value).apply() }
    fun ollamaEnabled(): Boolean = settings.getBoolean("ollamaEnabled", false) // off by default
    fun setOllamaEnabled(v: Boolean) { settings.edit().putBoolean("ollamaEnabled", v).apply() }

    /** Settings the shell may read or write over the bridge. Secrets are never in this map. */
    fun shellValues(): JSONObject {
        val o = JSONObject()
        for ((k, v) in settings.all) if (k.startsWith("shell.")) o.put(k.removePrefix("shell."), v)
        return o
    }

    // Per-app key/value storage (bridge storageGet/Set/Remove), namespaced by appId.
    fun appStorage(appId: String): SharedPreferences =
        ctx.getSharedPreferences("asa_app_" + appId.replace(Regex("[^a-z0-9-]"), "_"), Context.MODE_PRIVATE)
}

/** Saved apps: one `<name>.asaapp` JSON package per file under filesDir/apps. */
class AppRegistry(ctx: Context) {
    private val dir = File(ctx.filesDir, "apps").apply { mkdirs() }

    fun names(): List<String> = (dir.listFiles() ?: emptyArray()).filter { it.extension == "asaapp" }.map { it.nameWithoutExtension }.sorted()

    fun save(name: String, tier: String, manifest: JSONObject): JSONObject {
        val pkg = ManifestTools.buildPackage(name, tier, manifest)
        File(dir, "$name.asaapp").writeText(pkg.toString())
        return summary(pkg)
    }

    fun load(name: String): JSONObject? = File(dir, "$name.asaapp").takeIf { it.exists() }?.let { JSONObject(it.readText()) }
    fun delete(name: String): Boolean = File(dir, "$name.asaapp").delete()

    fun list(): List<JSONObject> = names().mapNotNull { load(it)?.let(::summary) }

    fun summary(pkg: JSONObject): JSONObject {
        val m = pkg.getJSONObject("manifest")
        val n = pkg.getString("name")
        return JSONObject().put("name", n).put("displayName", m.optString("appName", n))
            .put("tier", pkg.optString("tier", "free")).put("uri", ManifestTools.uriFor(n))
    }
}
