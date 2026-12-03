package dev.tokenchat.remote.service

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.net.Uri
import android.provider.Settings
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.AppBuild
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Request

/**
 * In-app update from the PC: `hello.app` names the versionCode of the debug APK the PC serves at
 * `/app.apk`; when it outranks ours, [state] offers it, [install] downloads it (Bearer token) and
 * hands it to PackageInstaller, which shows the system confirm. No FileProvider, no browser.
 */
object Updater {
    sealed interface State {
        data object Idle : State
        data class Downloading(val pct: Int) : State
        data object Installing : State
        data class Failed(val reason: String) : State
    }

    private val _state = MutableStateFlow<State>(State.Idle)
    val state: StateFlow<State> = _state.asStateFlow()

    fun installedCode(ctx: Context): Long =
        ctx.packageManager.getPackageInfo(ctx.packageName, 0).longVersionCode

    fun installedName(ctx: Context): String =
        ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName ?: "?"

    /** The PC's build, when it is newer than this one. */
    fun offer(ctx: Context, app: AppBuild?): AppBuild? = app?.takeIf { it.code > installedCode(ctx) }

    fun install(app: TokenChatApp, host: String) {
        val s = _state.value
        if (s is State.Downloading || s is State.Installing) return
        if (!app.packageManager.canRequestPackageInstalls()) {
            // one-time "Install unknown apps" switch for this app; the user comes back and taps again
            app.startActivity(
                Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${app.packageName}"))
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            )
            return
        }
        val token = app.paired.value?.token ?: run { _state.value = State.Failed("not paired"); return }
        _state.value = State.Downloading(0)
        app.scope.launch {
            _state.value = runCatching { withContext(Dispatchers.IO) { download(app, host, token) } }
                .fold({ State.Installing }, { State.Failed(it.message ?: it.javaClass.simpleName) })
        }
    }

    private fun download(app: TokenChatApp, host: String, token: String) {
        val req = Request.Builder().url("http://$host/app.apk").header("Authorization", "Bearer $token").build()
        app.connection.client.newCall(req).execute().use { r ->
            if (!r.isSuccessful) error(if (r.code == 404) "the PC has no APK built" else "HTTP ${r.code}")
            val body = r.body
            val total = body.contentLength()
            val pi = app.packageManager.packageInstaller
            val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
                setAppPackageName(app.packageName)
                if (total > 0) setSize(total)
                setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
            }
            val id = pi.createSession(params)
            pi.openSession(id).use { session ->
                session.openWrite("tokenchat.apk", 0, total).use { out ->
                    body.byteStream().use { input ->
                        val buf = ByteArray(64 * 1024)
                        var done = 0L
                        while (true) {
                            val n = input.read(buf)
                            if (n < 0) break
                            out.write(buf, 0, n)
                            done += n
                            if (total > 0) _state.value = State.Downloading((done * 100 / total).toInt())
                        }
                    }
                    session.fsync(out)
                }
                val cb = PendingIntent.getBroadcast(
                    app, id, Intent(app, UpdateResult::class.java),
                    PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_MUTABLE,
                )
                session.commit(cb.intentSender)
            }
        }
    }

    internal fun finished(status: Int, message: String?) {
        _state.value = when (status) {
            PackageInstaller.STATUS_SUCCESS -> State.Idle
            PackageInstaller.STATUS_FAILURE_ABORTED -> State.Idle   // the user tapped Cancel
            else -> State.Failed(message ?: "install failed ($status)")
        }
    }
}

/** PackageInstaller's callback: shows the system confirm when it asks, else records the outcome. */
class UpdateResult : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
        if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            @Suppress("DEPRECATION")
            val confirm = intent.getParcelableExtra<Intent>(Intent.EXTRA_INTENT) ?: return
            context.startActivity(confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            return
        }
        Updater.finished(status, intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE))
    }
}
