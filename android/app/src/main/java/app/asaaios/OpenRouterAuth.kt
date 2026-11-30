package app.asaaios

import android.content.Context
import android.net.Uri
import android.util.Base64
import androidx.browser.customtabs.CustomTabsIntent
import org.json.JSONObject
import java.security.MessageDigest
import java.security.SecureRandom

/** "Sign in with OpenRouter": PKCE flow through Chrome Custom Tabs. Result is stored as the OpenRouter key.
 *  UNVERIFIED against a live account: callback scheme acceptance by OpenRouter has not been tested. */
object OpenRouterAuth {
    const val CALLBACK = "asaaios://openrouter-callback"

    fun start(ctx: Context, stores: Stores) {
        val bytes = ByteArray(32).also { SecureRandom().nextBytes(it) }
        val verifier = Base64.encodeToString(bytes, Base64.URL_SAFE or Base64.NO_WRAP or Base64.NO_PADDING)
        val challenge = Base64.encodeToString(MessageDigest.getInstance("SHA-256").digest(verifier.toByteArray()),
            Base64.URL_SAFE or Base64.NO_WRAP or Base64.NO_PADDING)
        stores.set("or.verifier", verifier)
        val uri = Uri.parse("https://openrouter.ai/auth").buildUpon()
            .appendQueryParameter("callback_url", CALLBACK)
            .appendQueryParameter("code_challenge", challenge)
            .appendQueryParameter("code_challenge_method", "S256").build()
        CustomTabsIntent.Builder().build().launchUrl(ctx, uri)
    }

    /** Call off the main thread. Returns an error message or null on success. */
    fun finish(stores: Stores, code: String): String? = try {
        val verifier = stores.get("or.verifier")
        require(verifier.isNotEmpty()) { "No sign-in in progress." }
        val body = JSONObject().put("code", code).put("code_verifier", verifier).put("code_challenge_method", "S256")
        val r = Net.request("https://openrouter.ai/api/v1/auth/keys", "POST", mapOf("content-type" to "application/json"), body.toString())
        check(r.code in 200..299) { "OpenRouter: HTTP ${r.code}" }
        stores.setKey("openrouter", JSONObject(r.body).getString("key"))
        stores.set("or.verifier", "")
        null
    } catch (e: Exception) { e.message ?: "Sign-in failed." }
}
