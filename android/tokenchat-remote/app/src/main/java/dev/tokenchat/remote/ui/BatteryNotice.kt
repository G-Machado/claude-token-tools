package dev.tokenchat.remote.ui

import android.annotation.SuppressLint
import android.content.Intent
import android.net.Uri
import android.os.PowerManager
import android.provider.Settings
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import dev.tokenchat.remote.TokenChatApp

/**
 * One-time screen: why the app asks to be exempt from battery optimisation. Without it Android may
 * refuse to start the watch service from the background and doze the socket, so alerts arrive late.
 */
@SuppressLint("BatteryLife")
@Composable
fun BatteryNotice(app: TokenChatApp) {
    val ctx = LocalContext.current
    val exempt = remember { ctx.getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(ctx.packageName) }
    var show by remember { mutableStateOf(!exempt && !app.prefs.batteryAsked) }
    if (!show) return
    fun done() { app.prefs.batteryAsked = true; show = false }
    AlertDialog(
        onDismissRequest = ::done,
        title = { Text("Stay connected in the background") },
        text = {
            Text(
                "While a session runs, TokenChat keeps one quiet connection to your PC so it can tell you " +
                    "when a session needs you or finishes, and let you Allow, Deny or reply from the notification.\n\n" +
                    "Android may pause that connection to save battery. Letting TokenChat run unrestricted keeps " +
                    "alerts on time; it only stays awake while something is running.",
            )
        },
        confirmButton = {
            TextButton(onClick = {
                done()
                runCatching {
                    ctx.startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:${ctx.packageName}")))
                }
            }) { Text("Allow") }
        },
        dismissButton = { TextButton(onClick = ::done) { Text("Not now") } },
    )
}
