package dev.tokenchat.remote.ui

import android.content.Intent
import android.net.Uri
import android.os.Build
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.ui.components.Stripe
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import dev.tokenchat.remote.ui.theme.cssColor

/** What another app shared into TokenChat: text for the composer and files for its attachment strip. */
data class Shared(val text: String, val uris: List<Uri>) {
    companion object {
        fun of(i: Intent?): Shared? {
            if (i == null || (i.action != Intent.ACTION_SEND && i.action != Intent.ACTION_SEND_MULTIPLE)) return null
            val text = listOfNotNull(i.getStringExtra(Intent.EXTRA_SUBJECT), i.getCharSequenceExtra(Intent.EXTRA_TEXT)?.toString())
                .filter { it.isNotBlank() }.distinct().joinToString("\n")
            val uris = if (i.action == Intent.ACTION_SEND_MULTIPLE) streams(i) else listOfNotNull(stream(i))
            return Shared(text, uris).takeIf { text.isNotBlank() || uris.isNotEmpty() }
        }

        @Suppress("DEPRECATION")
        private fun stream(i: Intent): Uri? =
            if (Build.VERSION.SDK_INT >= 33) i.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java) else i.getParcelableExtra(Intent.EXTRA_STREAM)

        @Suppress("DEPRECATION")
        private fun streams(i: Intent): List<Uri> =
            (if (Build.VERSION.SDK_INT >= 33) i.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java) else i.getParcelableArrayListExtra(Intent.EXTRA_STREAM))
                .orEmpty()
    }
}

/** Which session the shared content goes to; the chat then opens with it in the composer, unsent. */
@Composable
fun SharePicker(app: TokenChatApp, shared: Shared, onPick: (Int) -> Unit, onDismiss: () -> Unit) {
    val c = LocalTokenColors.current
    val tabs by app.store.tabs.collectAsStateWithLifecycle()
    val what = listOfNotNull(
        shared.uris.size.takeIf { it > 0 }?.let { "$it file${if (it == 1) "" else "s"}" },
        shared.text.takeIf { it.isNotBlank() }?.let { "text" },
    ).joinToString(" + ")
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Share $what to…", fontSize = 18.sp) },
        text = {
            if (tabs.isEmpty()) Text("No sessions open on the PC (or not connected yet).", color = c.faint)
            else LazyColumn(Modifier.heightIn(max = 420.dp)) {
                items(tabs, key = { it.id }) { t ->
                    Row(Modifier.fillMaxWidth().clickable { onPick(t.id) }.padding(vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                        Stripe(cssColor(t.color, c.faint), Modifier.height(28.dp))
                        Spacer(Modifier.width(10.dp))
                        Column(Modifier.weight(1f)) {
                            Text(t.title, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text(listOfNotNull(t.project, if (t.waiting) "waiting" else if (t.working) "running" else null).joinToString(" · "),
                                fontSize = 12.sp, color = if (t.waiting) c.yellow else c.faint, maxLines = 1)
                        }
                    }
                }
            }
        },
        confirmButton = {},
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancel") } },
        containerColor = c.card,
    )
}
