package dev.tokenchat.remote.data

import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.serialization.json.JsonObject
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import java.util.concurrent.TimeUnit

sealed interface ConnState {
    data object Idle : ConnState
    /** [reason] why the previous round failed, null on the first try. */
    data class Connecting(val attempt: Int, val reason: String? = null) : ConnState
    data class Live(val host: String) : ConnState
    /** [lastSeen] epoch millis of the last live moment, 0 if never. [unauthorized] = the token was refused (re-pair). */
    data class Offline(val lastSeen: Long, val unauthorized: Boolean = false, val reason: String? = null) : ConnState
}

/** "http://100.1.2.3:8765/" or "100.1.2.3:8765" → "100.1.2.3:8765"; tailnet (100.64/10) hosts sort first. */
object Hosts {
    fun normalize(h: String): String =
        h.trim().removePrefix("http://").removePrefix("https://").removePrefix("ws://").trimEnd('/')

    fun isTailnet(host: String): Boolean {
        val parts = host.substringBefore(':').split('.')
        val a = parts.getOrNull(0)?.toIntOrNull() ?: return false
        val b = parts.getOrNull(1)?.toIntOrNull() ?: return false
        return a == 100 && b in 64..127
    }

    fun order(hosts: List<String>): List<String> =
        hosts.map(::normalize).filter { it.isNotEmpty() }.distinct().sortedByDescending(::isTailnet)
}

/**
 * The one WebSocket of the process (`ws://<host>/ws`, Bearer token, 20s ping). Dials every host at
 * once, the first that opens wins and the rest are cancelled; after a drop it backs off 1s → 30s.
 */
class Connection(
    private val scope: CoroutineScope,
    val client: OkHttpClient = OkHttpClient.Builder()
        .pingInterval(20, TimeUnit.SECONDS)
        .connectTimeout(5, TimeUnit.SECONDS)
        .build(),
) {
    private val _state = MutableStateFlow<ConnState>(ConnState.Idle)
    val state: StateFlow<ConnState> = _state.asStateFlow()
    private val _messages = MutableSharedFlow<Msg>(extraBufferCapacity = 256)
    val messages: SharedFlow<Msg> = _messages.asSharedFlow()

    @Volatile private var socket: WebSocket? = null
    private var loop: Job? = null
    private var lastSeen = 0L
    @Volatile private var kick: CompletableDeferred<Unit>? = null

    fun start(hosts: List<String>, token: String) {
        loop?.cancel()
        socket?.cancel()
        loop = scope.launch { run(Hosts.order(hosts), token) }
    }

    fun stop() {
        loop?.cancel(); loop = null
        socket?.close(1000, null); socket = null
        _state.value = ConnState.Offline(lastSeen)
    }

    /** Skip the current backoff wait (pull-to-reconnect, network came back). */
    fun retryNow() { kick?.complete(Unit) }

    /** False when there is no live socket (the caller may queue it). */
    fun send(op: JsonObject): Boolean = socket?.send(op.compact()) ?: false

    private suspend fun run(hosts: List<String>, token: String) {
        var backoff = 1_000L
        var attempt = 0
        var reason: String? = null
        while (true) {
            attempt++
            _state.value = ConnState.Connecting(attempt, reason)
            val won = CompletableDeferred<Pair<WebSocket, String>?>()
            val closed = CompletableDeferred<Unit>()
            val lock = Any()
            val errors = LinkedHashMap<String, String>()
            var unauthorized = false
            val winner = java.util.concurrent.atomic.AtomicReference<WebSocket?>(null)
            val sockets = hosts.map { host ->
                client.newWebSocket(
                    Request.Builder().url("ws://$host/ws").header("Authorization", "Bearer $token").build(),
                    object : WebSocketListener() {
                        override fun onOpen(webSocket: WebSocket, response: Response) {
                            synchronized(lock) {
                                if (winner.get() == null && !won.isCompleted) { winner.set(webSocket); won.complete(webSocket to host) }
                                else webSocket.cancel()
                            }
                        }
                        override fun onMessage(webSocket: WebSocket, text: String) {
                            if (webSocket === winner.get()) Msg.parse(text)?.let { _messages.tryEmit(it) }
                        }
                        override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                            if (webSocket === winner.get()) closed.complete(Unit)
                        }
                        override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                            if (webSocket === winner.get()) { closed.complete(Unit); return }
                            synchronized(lock) {
                                if (response?.code == 401) unauthorized = true
                                errors[host] = describe(t, response)
                                if (errors.size == hosts.size) won.complete(null)
                            }
                        }
                    },
                )
            }
            val w = withTimeoutOrNull(8_000) { won.await() }
            if (w != null) {
                sockets.filter { it !== w.first }.forEach { it.cancel() }
                socket = w.first
                _state.value = ConnState.Live(w.second)
                backoff = 1_000L
                attempt = 0
                closed.await()
                socket = null
                lastSeen = System.currentTimeMillis()
                reason = "connection dropped"
            } else {
                synchronized(lock) { won.complete(null); sockets.forEach { it.cancel() } }
                reason = synchronized(lock) {
                    if (hosts.isEmpty()) "no PC address saved, re-pair"
                    else hosts.joinToString(" · ") { "${it.substringBefore(':')} ${errors[it] ?: "no answer"}" }
                }
            }
            _state.value = ConnState.Offline(lastSeen, unauthorized, reason)
            val k = CompletableDeferred<Unit>().also { kick = it }
            withTimeoutOrNull(backoff) { k.await() }
            backoff = (backoff * 2).coerceAtMost(30_000L)
        }
    }

    private fun describe(t: Throwable, r: Response?): String = when {
        r?.code == 401 -> "token refused"
        r != null -> "HTTP ${r.code}"
        t is java.net.SocketTimeoutException -> "no answer"
        t is java.net.ConnectException -> if (t.message?.contains("ENETUNREACH") == true) "no route" else "refused"
        t is java.net.NoRouteToHostException -> "no route"
        t is java.net.UnknownHostException -> "unknown host"
        else -> t.javaClass.simpleName
    }
}
