package app.asaaios

import android.annotation.SuppressLint
import android.app.Activity
import android.app.role.RoleManager
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.Toast
import androidx.activity.OnBackPressedCallback
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.FileProvider
import androidx.webkit.WebMessageCompat
import androidx.webkit.WebViewAssetLoader
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import java.io.ByteArrayInputStream
import java.io.File

/** Single activity. Hosts the shared shell in a hardened WebView. Works as a normal app and as the default home. */
class MainActivity : AppCompatActivity(), UiHooks {
    private lateinit var web: WebView
    private lateinit var host: Host
    private lateinit var stores: Stores
    private lateinit var llm: Llm
    private var replyProxy: androidx.webkit.JavaScriptReplyProxy? = null
    private var fileCallback: ValueCallback<Array<Uri>>? = null

    private val origin = "https://appassets.androidplatform.net"
    // Single runtime source for the windowing gate. The shell flavor hardwires it
    // on at build time; the software flavor reads the persisted setting in JS.
    private val shimTag = "<script>window.__ASA_BUILD_FLAVOR__='${BuildConfig.EDITION}';</script>" +
        "<script src=\"/assets/shared/bridge/asa-android-shim.js\"></script>"

    private val pickFile = registerForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        fileCallback?.onReceiveValue(uri?.let { arrayOf(it) }); fileCallback = null
    }
    private val homeRole = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { }

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        stores = Stores(this); llm = Llm(this, stores)
        host = Host(this, stores, AppRegistry(this), llm, this) { raw -> runOnUiThread { replyProxy?.postMessage(raw) } }

        if (!WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_LISTENER)) {
            Toast.makeText(this, "This device's WebView is too old for the secure bridge. Update Android System WebView.", Toast.LENGTH_LONG).show()
            finish(); return
        }

        val loader = WebViewAssetLoader.Builder().setDomain("appassets.androidplatform.net")
            .addPathHandler("/assets/", WebViewAssetLoader.AssetsPathHandler(this)).build()

        web = WebView(this)
        web.settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = true
            allowFileAccess = false
            allowContentAccess = false
            @Suppress("DEPRECATION")
            allowFileAccessFromFileURLs = false
            @Suppress("DEPRECATION")
            allowUniversalAccessFromFileURLs = false
            setGeolocationEnabled(false)
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            setSupportMultipleWindows(false)
            javaScriptCanOpenWindowsAutomatically = false
        }
        // Only the main frame of our own origin gets the bridge. Sandboxed app iframes (opaque origin) do not.
        WebViewCompat.addWebMessageListener(web, "AsaNative", setOf(origin)) { _, message: WebMessageCompat, _, isMain, proxy ->
            if (isMain) { replyProxy = proxy; message.data?.let { host.post(it) } }
        }
        web.webViewClient = object : WebViewClient() {
            override fun shouldInterceptRequest(view: WebView, req: WebResourceRequest): WebResourceResponse? {
                val url = req.url
                if (url.host != "appassets.androidplatform.net") return WebResourceResponse("text/plain", "utf-8", 403, "Blocked", emptyMap(), ByteArrayInputStream(ByteArray(0)))
                if (url.path == "/assets/shell/index.html") {
                    val html = assets.open("shell/index.html").bufferedReader().readText()
                    val patched = if (html.contains("<head>")) html.replaceFirst("<head>", "<head>$shimTag") else shimTag + html
                    return WebResourceResponse("text/html", "utf-8", ByteArrayInputStream(patched.toByteArray()))
                }
                return loader.shouldInterceptRequest(url)
            }
            override fun shouldOverrideUrlLoading(view: WebView, req: WebResourceRequest): Boolean {
                if (req.url.host == "appassets.androidplatform.net") return false
                if (req.url.scheme == "https") startActivity(Intent(Intent.ACTION_VIEW, req.url)) // links leave the shell
                return true
            }
        }
        web.webChromeClient = object : WebChromeClient() {
            override fun onShowFileChooser(w: WebView, cb: ValueCallback<Array<Uri>>, p: FileChooserParams): Boolean {
                fileCallback?.onReceiveValue(null); fileCallback = cb; pickFile.launch("*/*"); return true
            }
        }
        setContentView(web)
        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() { /* launcher convention: back does nothing on the home screen */ }
        })
        web.loadUrl("$origin/assets/shell/index.html")
        handleIntent(intent)
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); handleIntent(intent) }

    private fun handleIntent(i: Intent?) {
        val d = i?.data ?: return
        if (d.scheme == "asaaios" && d.host == "openrouter-callback") {
            val code = d.getQueryParameter("code") ?: return
            Thread {
                val err = OpenRouterAuth.finish(stores, code)
                runOnUiThread { Toast.makeText(this, err ?: "Signed in with OpenRouter.", Toast.LENGTH_LONG).show(); if (err == null) refreshModels() }
            }.start()
        }
    }

    private fun refreshModels() = host.post("{\"type\":\"models\",\"requestId\":\"native\"}")

    // ---- UiHooks ----
    override fun openSettings() = runOnUiThread {
        SettingsDialog(this, stores, llm, ::requestHome, { OpenRouterAuth.start(this, stores) }, ::refreshModels).show()
    }

    override fun shareFile(fileName: String, content: String) = runOnUiThread {
        val dir = File(cacheDir, "export").apply { mkdirs() }
        val f = File(dir, fileName).apply { writeText(content) }
        val uri = FileProvider.getUriForFile(this, "$packageName.files", f)
        startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("application/json").putExtra(Intent.EXTRA_STREAM, uri)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION), fileName))
    }

    private fun requestHome() {
        if (Build.VERSION.SDK_INT >= 29) {
            val rm = getSystemService(RoleManager::class.java)
            if (rm.isRoleAvailable(RoleManager.ROLE_HOME) && !rm.isRoleHeld(RoleManager.ROLE_HOME)) {
                homeRole.launch(rm.createRequestRoleIntent(RoleManager.ROLE_HOME)); return
            }
            Toast.makeText(this, "Already the home app, or the role is unavailable.", Toast.LENGTH_SHORT).show()
        } else startActivity(Intent(Settings.ACTION_HOME_SETTINGS))
    }

    override fun onDestroy() { if (::web.isInitialized) { (web.parent as? android.view.ViewGroup)?.removeView(web); web.destroy() }; super.onDestroy() }
}
