package dev.tokenchat.remote.data

import android.content.Context
import android.content.SharedPreferences
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.serialization.builtins.serializer

/**
 * The Settings screen's choices. Plain (unencrypted) prefs: nothing here is secret, and drafts
 * are written on every keystroke.
 */
data class Settings(
    val alertNeeds: Boolean = true,
    val alertTurns: Boolean = true,
    /** The active account's 5-hour window crossing 75% and 90%, with a one-tap swap. */
    val alertLimits: Boolean = true,
    /** "auto": watch while a session runs or waits; "off": never run the background service. */
    val background: String = "auto",
    /** "pc": the PC's /theme.json palette; "builtin": the app's own dark palette. */
    val theme: String = "pc",
    /** Multiplies the system font scale. */
    val textScale: Float = 1f,
    /** Prompt snippets: chips over the composer, tap inserts. */
    val snippets: List<String> = Snippets.defaults,
)

object Snippets {
    val defaults = listOf("continue", "/park", "run the tests and fix what fails")
    private val ser = kotlinx.serialization.builtins.ListSerializer(String.serializer())
    fun encode(l: List<String>) = kotlinx.serialization.json.Json.encodeToString(ser, l)
    fun decode(s: String?): List<String> = s?.let { runCatching { kotlinx.serialization.json.Json.decodeFromString(ser, it) }.getOrNull() } ?: defaults
    /** Appends [snippet] to [draft]: a space between unless the draft is empty or already ends in whitespace. */
    fun insert(draft: String, snippet: String) = if (draft.isEmpty() || draft.last().isWhitespace()) draft + snippet else "$draft $snippet"
}

class SettingsStore(context: Context) {
    private val p: SharedPreferences = context.getSharedPreferences("tokenchat.settings", Context.MODE_PRIVATE)
    private val _value = MutableStateFlow(load())
    val value: StateFlow<Settings> = _value.asStateFlow()

    private fun load() = Settings(
        alertNeeds = p.getBoolean("alertNeeds", true),
        alertTurns = p.getBoolean("alertTurns", true),
        alertLimits = p.getBoolean("alertLimits", true),
        background = p.getString("background", "auto")!!,
        theme = p.getString("theme", "pc")!!,
        textScale = p.getFloat("textScale", 1f),
        snippets = Snippets.decode(p.getString("snippets", null)),
    )

    fun update(f: (Settings) -> Settings) {
        val s = f(_value.value)
        p.edit().putBoolean("alertNeeds", s.alertNeeds).putBoolean("alertTurns", s.alertTurns).putBoolean("alertLimits", s.alertLimits)
            .putString("background", s.background).putString("theme", s.theme).putFloat("textScale", s.textScale)
            .putString("snippets", Snippets.encode(s.snippets)).apply()
        _value.value = s
    }

    val reads = ReadMarks(p)

    fun draft(tab: Int): String = p.getString("draft.$tab", "") ?: ""
    fun saveDraft(tab: Int, text: String) {
        p.edit().apply { if (text.isEmpty()) remove("draft.$tab") else putString("draft.$tab", text) }.apply()
    }
}

/** The phone's read marks ([Unread]), JSON in prefs key `seen`. */
class ReadMarks(private val p: SharedPreferences) {
    private val ser = kotlinx.serialization.builtins.MapSerializer(
        String.serializer(), String.serializer())
    private val _seen = MutableStateFlow(
        p.getString("seen", null)?.let { runCatching { kotlinx.serialization.json.Json.decodeFromString(ser, it) }.getOrNull() } ?: emptyMap())
    val seen: StateFlow<Map<String, String>> = _seen.asStateFlow()

    fun baseline(tabs: List<TabInfo>) { Unread.baseline(_seen.value, tabs)?.let(::put) }
    fun markRead(t: TabInfo) { Unread.markRead(_seen.value, t)?.let(::put) }

    private fun put(m: Map<String, String>) {
        p.edit().putString("seen", kotlinx.serialization.json.Json.encodeToString(ser, m)).apply()
        _seen.value = m
    }
}
