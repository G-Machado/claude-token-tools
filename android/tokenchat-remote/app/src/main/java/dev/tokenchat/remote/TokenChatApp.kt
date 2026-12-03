package dev.tokenchat.remote

import android.app.Application
import dev.tokenchat.remote.data.ConnState
import dev.tokenchat.remote.data.Connection
import dev.tokenchat.remote.data.Paired
import dev.tokenchat.remote.data.Prefs
import dev.tokenchat.remote.data.Store
import dev.tokenchat.remote.ui.theme.TokenColors
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.filterIsInstance
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Request

/** The process: one socket, one store, shared by every screen (and the Phase 4 service). */
class TokenChatApp : Application() {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    lateinit var prefs: Prefs; private set
    lateinit var connection: Connection; private set
    lateinit var store: Store; private set
    lateinit var settings: dev.tokenchat.remote.data.SettingsStore; private set

    private val _paired = MutableStateFlow<Paired?>(null)
    val paired: StateFlow<Paired?> = _paired.asStateFlow()
    /** True while MainActivity is started (on screen); notifications stay quiet then. */
    val foreground = MutableStateFlow(false)
    /** VPN up/down; also kicks the connection on any network change. */
    lateinit var net: dev.tokenchat.remote.data.Net
        private set
    private val _colors = MutableStateFlow(TokenColors.Fallback)
    val colors: StateFlow<TokenColors> = _colors.asStateFlow()

    override fun onCreate() {
        super.onCreate()
        instance = this
        prefs = Prefs(this)
        settings = dev.tokenchat.remote.data.SettingsStore(this)
        connection = Connection(scope)
        net = dev.tokenchat.remote.data.Net(this) { connection.retryNow() }
        store = Store(connection, scope)
        dev.tokenchat.remote.service.Alerts.start(this)
        dev.tokenchat.remote.service.LimitAlerts.start(this)
        dev.tokenchat.remote.widget.UsageWidget.start(this)
        dev.tokenchat.remote.service.Shortcuts.start(this)
        _colors.value = TokenColors.fromJson(prefs.themeJson)
        _paired.value = prefs.paired
        _paired.value?.let { connection.start(it.hosts, it.token) }
        scope.launch {
            connection.state.filterIsInstance<ConnState.Live>().collect { fetchTheme(it.host) }
        }
        scope.launch {
            // the server's own address list (hello.hosts) refreshes the stored one, keeping known hosts
            store.hello.collect { h ->
                val p = _paired.value ?: return@collect
                if (h == null || h.hosts.isEmpty()) return@collect
                val merged = dev.tokenchat.remote.data.Hosts.order(p.hosts + h.hosts)
                if (merged != p.hosts) { val np = p.copy(hosts = merged, name = h.name.ifEmpty { p.name }); prefs.paired = np; _paired.value = np }
            }
        }
    }

    fun onPaired(p: Paired) {
        prefs.paired = p
        _paired.value = p
        connection.start(p.hosts, p.token)
    }

    fun unpair() {
        stopService(android.content.Intent(this, dev.tokenchat.remote.service.WatchService::class.java))
        connection.stop()
        prefs.paired = null
        _paired.value = null
    }

    private suspend fun fetchTheme(host: String) = withContext(Dispatchers.IO) {
        runCatching {
            connection.client.newCall(Request.Builder().url("http://$host/theme.json").build()).execute().use { r ->
                if (r.isSuccessful) {
                    val body = r.body.string()
                    prefs.themeJson = body
                    _colors.value = TokenColors.fromJson(body)
                }
            }
        }
    }

    companion object {
        lateinit var instance: TokenChatApp; private set
    }
}
