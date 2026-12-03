package dev.tokenchat.remote.ui.components

import android.content.Intent
import android.widget.Toast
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
import dev.tokenchat.remote.data.Hosts
import dev.tokenchat.remote.data.Net
import dev.tokenchat.remote.ui.theme.LocalTokenColors

/**
 * Why the app isn't live, under the top bar. Tailscale off while the PC has a tailnet address is the
 * usual cause away from home, so it gets its own banner with a button; otherwise the last failure
 * per address ("100.123.176.114 no route · 192.168.0.176 no answer") and Retry.
 */
@Composable
fun ConnectionHint(app: TokenChatApp, conn: ConnState) {
    if (conn is ConnState.Live || conn is ConnState.Idle) return
    if (conn is ConnState.Offline && conn.unauthorized) return   // the screen shows its own Re-pair banner
    val c = LocalTokenColors.current
    val ctx = LocalContext.current
    val vpn by app.net.vpn.collectAsStateWithLifecycle()
    val paired by app.paired.collectAsStateWithLifecycle()
    val tailnet = paired?.hosts?.any(Hosts::isTailnet) == true
    val reason = when (conn) { is ConnState.Connecting -> conn.reason; is ConnState.Offline -> conn.reason; else -> null }
    if (!vpn && tailnet) {
        Row(
            Modifier.padding(horizontal = 12.dp, vertical = 6.dp).fillMaxWidth()
                .background(c.yellow.copy(alpha = 0.14f), RoundedCornerShape(12.dp)).padding(start = 14.dp, end = 4.dp, top = 4.dp, bottom = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(Modifier.weight(1f)) {
                Text("Tailscale is off", color = c.text)
                Text("Away from home Wi-Fi the PC is only reachable through it.", color = c.faint, fontSize = 13.sp)
            }
            TextButton(onClick = {
                val i = ctx.packageManager.getLaunchIntentForPackage(Net.TAILSCALE)
                if (i != null) ctx.startActivity(i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                else Toast.makeText(ctx, "Tailscale isn't installed", Toast.LENGTH_SHORT).show()
            }) { Text("Open", color = c.yellow) }
        }
    } else if (reason != null) {
        Row(Modifier.padding(horizontal = 16.dp, vertical = 2.dp).fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text(reason, color = c.faint, fontSize = 12.sp, modifier = Modifier.weight(1f))
            TextButton(onClick = { app.connection.retryNow() }) { Text("Retry", color = c.blue, fontSize = 13.sp) }
        }
    }
}
