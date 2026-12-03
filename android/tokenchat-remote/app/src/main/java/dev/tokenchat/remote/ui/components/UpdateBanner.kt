package dev.tokenchat.remote.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.ConnState
import dev.tokenchat.remote.service.Updater

/** "Update 0.2.0 on the PC" with Install, while the PC serves a newer APK than this one; progress and failures in place. */
@Composable
fun UpdateBanner(app: TokenChatApp, conn: ConnState) {
    val c = dev.tokenchat.remote.ui.theme.LocalTokenColors.current
    val ctx = LocalContext.current
    val hello by app.store.hello.collectAsStateWithLifecycle()
    val st by Updater.state.collectAsStateWithLifecycle()
    val build = Updater.offer(ctx, hello?.app) ?: return
    val host = (conn as? ConnState.Live)?.host ?: return
    Row(
        Modifier.padding(horizontal = 12.dp, vertical = 6.dp).fillMaxWidth()
            .background(c.blue.copy(alpha = 0.14f), RoundedCornerShape(12.dp)).padding(start = 14.dp, end = 4.dp, top = 4.dp, bottom = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Text("Update ${build.name ?: ""} on the PC".replace("  ", " "), color = c.text)
            val sub = when (val s = st) {
                is Updater.State.Downloading -> "Downloading ${s.pct}%"
                Updater.State.Installing -> "Installing…"
                is Updater.State.Failed -> s.reason
                Updater.State.Idle -> build.size?.let { "%.1f MB · this phone has %s".format(it / 1_048_576.0, Updater.installedName(ctx)) }
            }
            if (sub != null) Text(sub, color = if (st is Updater.State.Failed) c.red else c.faint, fontSize = 13.sp)
        }
        val busy = st is Updater.State.Downloading || st is Updater.State.Installing
        TextButton(onClick = { Updater.install(app, host) }, enabled = !busy) {
            Text(if (st is Updater.State.Failed) "Retry" else "Install", color = if (busy) c.faint else c.blue)
        }
    }
}
