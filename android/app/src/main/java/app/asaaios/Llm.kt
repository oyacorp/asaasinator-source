package app.asaaios

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

/** One BYOK client for the four providers (plus opt-in ollama). Keys come from Stores and never reach the WebView. */
class Llm(private val ctx: Context, private val stores: Stores) {
    class Provider(val id: String, val label: String, val protocol: String, val baseUrl: String, val defaultModel: String,
                   val keyRequired: Boolean, val optIn: Boolean, val baseUrlEditable: Boolean, val oauth: String?)

    val providers: List<Provider> by lazy {
        val arr = JSONObject(ctx.assets.open("shared/catalog/providers.json").bufferedReader().readText()).getJSONArray("providers")
        (0 until arr.length()).map {
            val o = arr.getJSONObject(it)
            Provider(o.getString("id"), o.getString("label"), o.getString("protocol"), o.getString("baseUrl"), o.getString("defaultModel"),
                o.optBoolean("keyRequired", true), o.optBoolean("optIn", false), o.optBoolean("baseUrlEditable", false), o.optString("oauth").ifEmpty { null })
        }
    }
    val systemPrompt: String by lazy { ctx.assets.open("shared/prompts/system-prompt.txt").bufferedReader().readText() }

    fun provider(id: String) = providers.first { it.id == id }
    fun available() = providers.filter { !it.optIn || stores.ollamaEnabled() }

    fun activeProvider(): Provider {
        val id = stores.get("provider", "openrouter")
        return available().firstOrNull { it.id == id } ?: available().first()
    }
    fun modelFor(p: Provider) = stores.get("model.${p.id}", p.defaultModel).ifBlank { p.defaultModel }
    fun baseUrlFor(p: Provider) = if (p.baseUrlEditable) stores.get("baseUrl.${p.id}", p.baseUrl).ifBlank { p.baseUrl } else p.baseUrl

    /** Model entries in the shape the shell's model dropdown expects. */
    fun modelList(): JSONArray {
        val a = JSONArray()
        for (p in available()) a.put(JSONObject().put("id", p.id).put("label", "${p.label} · ${modelFor(p)}").put("tier", "extra")
            .put("keyRequired", false) // key is held natively; generate reports a clear error if missing
            .put("contextK", 128).put("note", if (stores.hasKey(p.id) || !p.keyRequired) "Key set." else "Set the key under Device settings."))
        return a
    }

    fun generate(prompt: String, providerId: String?): JSONObject {
        val p = providerId?.let { id -> available().firstOrNull { it.id == id } } ?: activeProvider()
        val key = stores.getKey(p.id)
        if (p.keyRequired && key.isEmpty()) throw IllegalStateException("No API key for ${p.label}. Open Device settings and add one.")
        val text = complete(p, key, systemPrompt, prompt)
        return ManifestTools.parseAndValidate(text)
    }

    private fun complete(p: Provider, key: String, system: String, user: String): String {
        val model = modelFor(p); val base = baseUrlFor(p).trimEnd('/')
        return when (p.protocol) {
            "anthropic-messages" -> {
                val body = JSONObject().put("model", model).put("max_tokens", 8192).put("system", system)
                    .put("messages", JSONArray().put(JSONObject().put("role", "user").put("content", user)))
                val r = Net.request("$base/messages", "POST", mapOf("x-api-key" to key, "anthropic-version" to "2023-06-01", "content-type" to "application/json"), body.toString(), 180_000)
                check(r.code in 200..299) { "${p.label}: HTTP ${r.code} ${r.body.take(200)}" }
                JSONObject(r.body).getJSONArray("content").getJSONObject(0).getString("text")
            }
            "gemini-generate" -> {
                val body = JSONObject()
                    .put("systemInstruction", JSONObject().put("parts", JSONArray().put(JSONObject().put("text", system))))
                    .put("contents", JSONArray().put(JSONObject().put("role", "user").put("parts", JSONArray().put(JSONObject().put("text", user)))))
                    .put("generationConfig", JSONObject().put("responseMimeType", "application/json"))
                val r = Net.request("$base/models/$model:generateContent", "POST", mapOf("x-goog-api-key" to key, "content-type" to "application/json"), body.toString(), 180_000)
                check(r.code in 200..299) { "${p.label}: HTTP ${r.code} ${r.body.take(200)}" }
                JSONObject(r.body).getJSONArray("candidates").getJSONObject(0).getJSONObject("content").getJSONArray("parts").getJSONObject(0).getString("text")
            }
            else -> { // openai-chat: OpenRouter, any OpenAI-compatible endpoint, ollama
                val body = JSONObject().put("model", model).put("messages", JSONArray()
                    .put(JSONObject().put("role", "system").put("content", system))
                    .put(JSONObject().put("role", "user").put("content", user)))
                if (p.id != "ollama") body.put("response_format", JSONObject().put("type", "json_object"))
                val h = HashMap<String, String>(); h["content-type"] = "application/json"
                if (key.isNotEmpty()) h["Authorization"] = "Bearer $key"
                val r = Net.request("$base/chat/completions", "POST", h, body.toString(), 300_000)
                check(r.code in 200..299) { "${p.label}: HTTP ${r.code} ${r.body.take(200)}" }
                JSONObject(r.body).getJSONArray("choices").getJSONObject(0).getJSONObject("message").getString("content")
            }
        }
    }
}
