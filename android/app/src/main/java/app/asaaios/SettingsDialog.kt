package app.asaaios

import android.app.AlertDialog
import android.app.Dialog
import android.content.Context
import android.text.InputType
import android.view.View
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Spinner
import android.widget.Switch
import android.widget.TextView

/** Native settings: provider, BYOK key, model, base URL, ollama opt-in, default-home request, OpenRouter sign-in. */
class SettingsDialog(
    private val ctx: Context, private val stores: Stores, private val llm: Llm,
    private val requestHome: () -> Unit, private val signInOpenRouter: () -> Unit, private val onChanged: () -> Unit
) {
    private fun tv(t: String, bold: Boolean = false) = TextView(ctx).apply { text = t; if (bold) setTypeface(typeface, android.graphics.Typeface.BOLD); setPadding(0, 18, 0, 4) }

    fun show() {
        val col = LinearLayout(ctx).apply { orientation = LinearLayout.VERTICAL; setPadding(48, 24, 48, 24) }
        col.addView(tv("${BuildConfig.PRODUCT_NAME} · ${BuildConfig.OS_NAME}", true))

        val ollamaSwitch = Switch(ctx).apply { text = "Enable ollama (local LLM)"; isChecked = stores.ollamaEnabled() }
        val spinner = Spinner(ctx)
        val key = EditText(ctx).apply { inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD; hint = "API key" }
        val model = EditText(ctx).apply { hint = "Model" }
        val base = EditText(ctx).apply { hint = "Base URL"; inputType = InputType.TYPE_TEXT_VARIATION_URI }
        val orBtn = Button(ctx).apply { text = "Sign in with OpenRouter"; setOnClickListener { signInOpenRouter() } }
        var providers = llm.available()

        fun fill(p: Llm.Provider) {
            key.setText(""); key.hint = if (stores.hasKey(p.id)) "Key saved. Type to replace." else if (p.keyRequired) "API key" else "No key needed"
            key.visibility = if (p.keyRequired) View.VISIBLE else View.GONE
            model.setText(llm.modelFor(p)); base.setText(llm.baseUrlFor(p))
            base.visibility = if (p.baseUrlEditable) View.VISIBLE else View.GONE
            orBtn.visibility = if (p.oauth != null) View.VISIBLE else View.GONE
        }
        fun reload() {
            providers = llm.available()
            spinner.adapter = ArrayAdapter(ctx, android.R.layout.simple_spinner_dropdown_item, providers.map { it.label })
            spinner.setSelection(providers.indexOfFirst { it.id == llm.activeProvider().id }.coerceAtLeast(0))
        }
        spinner.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onItemSelected(p: AdapterView<*>?, v: View?, pos: Int, id: Long) { fill(providers[pos]) }
            override fun onNothingSelected(p: AdapterView<*>?) {}
        }
        reload()

        ollamaSwitch.setOnCheckedChangeListener { btn, on ->
            if (on && !stores.ollamaEnabled()) {
                btn.isChecked = false
                AlertDialog.Builder(ctx).setTitle("Run a local model?")
                    .setMessage("Local models need an ollama server reachable from this phone (for example Termux on the device, or a PC on your network). Even a small 3B model wants about 4 GB of free RAM and 2 GB of storage, and will be slow and hot on most phones. Cloud keys are the better default. Enable anyway?")
                    .setPositiveButton("Enable") { _, _ -> stores.setOllamaEnabled(true); btn.isChecked = true; reload() }
                    .setNegativeButton("Cancel", null).show()
            } else if (!on && stores.ollamaEnabled()) { stores.setOllamaEnabled(false); reload() }
        }

        col.addView(tv("Provider")); col.addView(spinner); col.addView(key); col.addView(orBtn)
        col.addView(tv("Model")); col.addView(model); col.addView(base)
        col.addView(tv("Local model (off by default)")); col.addView(ollamaSwitch)
        col.addView(tv("Home screen"))
        col.addView(Button(ctx).apply { text = "Make this my home app"; setOnClickListener { requestHome() } })

        val dlg: Dialog = AlertDialog.Builder(ctx).setView(ScrollView(ctx).apply { addView(col) })
            .setPositiveButton("Save") { _, _ ->
                val p = providers[spinner.selectedItemPosition]
                stores.set("provider", p.id)
                if (key.text.isNotEmpty()) stores.setKey(p.id, key.text.toString().trim())
                stores.set("model.${p.id}", model.text.toString().trim())
                if (p.baseUrlEditable) stores.set("baseUrl.${p.id}", base.text.toString().trim())
                onChanged()
            }.setNegativeButton("Close", null).create()
        dlg.show()
    }
}
