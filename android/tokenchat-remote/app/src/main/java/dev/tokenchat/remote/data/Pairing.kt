package dev.tokenchat.remote.data

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonObject
import okhttp3.FormBody
import okhttp3.OkHttpClient
import okhttp3.Request
import java.net.URLDecoder

/** The PC's QR: `tokenchat://pair?n=<pc>&c=<code>&h=<host:port>&h=...` (tailnet host first). */
data class PairPayload(val name: String?, val code: String, val hosts: List<String>) {
    companion object {
        fun parse(uri: String): PairPayload? {
            val s = uri.trim()
            if (!s.startsWith("tokenchat://pair", ignoreCase = true)) return null
            val query = s.substringAfter('?', "")
            val pairs = query.split('&').filter { it.isNotEmpty() }.map {
                URLDecoder.decode(it.substringBefore('='), "UTF-8") to URLDecoder.decode(it.substringAfter('=', ""), "UTF-8")
            }
            val code = pairs.firstOrNull { it.first == "c" }?.second?.filter(Char::isDigit) ?: return null
            if (code.length != 6) return null
            val hosts = Hosts.order(pairs.filter { it.first == "h" }.map { it.second })
            if (hosts.isEmpty()) return null
            return PairPayload(pairs.firstOrNull { it.first == "n" }?.second, code, hosts)
        }
    }
}

data class Paired(val token: String, val name: String, val hosts: List<String>)

sealed interface PairResult {
    data class Ok(val paired: Paired) : PairResult
    data object WrongCode : PairResult
    data object TooMany : PairResult
    data class Unreachable(val detail: String) : PairResult
}

/** The token, PC name and host list, in EncryptedSharedPreferences; plus the cached theme JSON. */
class Prefs(context: Context) {
    private val p: SharedPreferences = runCatching {
        EncryptedSharedPreferences.create(
            context, "tokenchat.secure",
            MasterKey.Builder(context).setKeyScheme(MasterKey.KeyScheme.AES256_GCM).build(),
            EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
            EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM,
        )
    }.getOrElse { context.getSharedPreferences("tokenchat.fallback", Context.MODE_PRIVATE) }

    var paired: Paired?
        get() {
            val token = p.getString("token", null) ?: return null
            val hosts = p.getString("hosts", "")!!.split('\n').filter { it.isNotBlank() }
            return Paired(token, p.getString("name", "PC")!!, hosts)
        }
        set(v) {
            p.edit().apply {
                if (v == null) { remove("token"); remove("name"); remove("hosts") }
                else { putString("token", v.token); putString("name", v.name); putString("hosts", v.hosts.joinToString("\n")) }
            }.apply()
        }

    /** The one-time battery-optimisation screen was shown (whatever the answer). */
    var batteryAsked: Boolean
        get() = p.getBoolean("batteryAsked", false)
        set(v) { p.edit().putBoolean("batteryAsked", v).apply() }

    var themeJson: String?
        get() = p.getString("theme", null)
        set(v) { p.edit().putString("theme", v).apply() }
}

object Pairing {
    /** POST /pair to each host in turn; the first that answers decides. */
    suspend fun pair(client: OkHttpClient, hosts: List<String>, code: String, fallbackName: String?): PairResult =
        withContext(Dispatchers.IO) {
            var last = "no host"
            for (host in Hosts.order(hosts)) {
                val req = Request.Builder().url("http://$host/pair")
                    .header("Accept", "application/json")
                    .post(FormBody.Builder().add("code", code).build()).build()
                val res = runCatching { client.newCall(req).execute() }.getOrElse { last = "$host: ${it.message}"; null } ?: continue
                res.use {
                    when (it.code) {
                        401 -> return@withContext PairResult.WrongCode
                        429 -> return@withContext PairResult.TooMany
                        in 200..299 -> {
                            val o = runCatching { ProtocolJson.parseToJsonElement(it.body.string()) as? JsonObject }.getOrNull()
                            val token = o?.str("token") ?: return@withContext PairResult.Unreachable("$host: no token (old server?)")
                            return@withContext PairResult.Ok(Paired(token, o.str("name") ?: fallbackName ?: "PC", Hosts.order(listOf(host) + hosts)))
                        }
                        else -> last = "$host: HTTP ${it.code}"
                    }
                }
            }
            PairResult.Unreachable(last)
        }
}
