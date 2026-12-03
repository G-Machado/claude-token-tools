package dev.tokenchat.remote.ui

import android.content.Intent
import android.provider.Settings as AndroidSettings
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.IconButton
import androidx.compose.material3.Icon
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.ConnState
import dev.tokenchat.remote.data.Hosts
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import dev.tokenchat.remote.ui.theme.MonoStyle

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun SettingsScreen(app: TokenChatApp, onBack: () -> Unit) {
    val c = LocalTokenColors.current
    val s by app.settings.value.collectAsStateWithLifecycle()
    val paired by app.paired.collectAsStateWithLifecycle()
    val conn by app.connection.state.collectAsStateWithLifecycle()
    val ctx = LocalContext.current
    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        topBar = {
            TopAppBar(
                colors = TopAppBarDefaults.topAppBarColors(containerColor = MaterialTheme.colorScheme.background),
                navigationIcon = { IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Back", tint = c.dim) } },
                title = { Text("Settings", fontSize = 18.sp, fontWeight = FontWeight.SemiBold) },
            )
        },
    ) { pad ->
        Column(Modifier.padding(pad).fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp)) {
            Section("PC") {
                Text(paired?.name ?: "—", fontWeight = FontWeight.SemiBold)
                val live = (conn as? ConnState.Live)?.host
                paired?.hosts.orEmpty().forEach { h ->
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(h, style = MonoStyle, color = if (h == live) c.green else c.dim, modifier = Modifier.weight(1f))
                        Text(if (Hosts.isTailnet(h)) "tailnet" else "LAN", fontSize = 11.sp, color = c.faint)
                    }
                }
                Text("Tailnet addresses are tried first, then the LAN.", fontSize = 12.sp, color = c.faint)
                Action("Re-pair this phone", c.red) { app.unpair() }
            }
            Section("Alerts") {
                Toggle("Needs you", "Permissions and questions, with Allow / Deny on the notification", s.alertNeeds) { v -> app.settings.update { it.copy(alertNeeds = v) } }
                Toggle("Turn finished", "The last lines, with an inline reply", s.alertTurns) { v -> app.settings.update { it.copy(alertTurns = v) } }
                Toggle("Plan limits", "The active account's 5-hour window at 75% and 90%, with a swap button", s.alertLimits) { v -> app.settings.update { it.copy(alertLimits = v) } }
                Action("Android notification settings", c.blue) {
                    ctx.startActivity(Intent(AndroidSettings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(AndroidSettings.EXTRA_APP_PACKAGE, ctx.packageName))
                }
            }
            Section("Background") {
                Choice(listOf("auto" to "While sessions run", "off" to "Never"), s.background) { v -> app.settings.update { it.copy(background = v) } }
                Text("“While sessions run” keeps one quiet connection open until nothing is running or waiting for a minute.", fontSize = 12.sp, color = c.faint)
            }
            Section("Snippets") {
                SnippetEditor(s.snippets) { l -> app.settings.update { it.copy(snippets = l) } }
            }
            Section("Look") {
                Text("Colours", fontSize = 13.sp, color = c.dim)
                Choice(listOf("pc" to "From the PC", "builtin" to "Built-in"), s.theme) { v -> app.settings.update { it.copy(theme = v) } }
                Text("Text size", fontSize = 13.sp, color = c.dim)
                Choice(listOf("0.9" to "Small", "1.0" to "Default", "1.15" to "Large", "1.3" to "Larger"), listOf("0.9", "1.0", "1.15", "1.3").minBy { kotlin.math.abs(it.toFloat() - s.textScale) }) { v ->
                    app.settings.update { it.copy(textScale = v.toFloat()) }
                }
            }
            Section("About") {
                val hello by app.store.hello.collectAsStateWithLifecycle()
                val upd by dev.tokenchat.remote.service.Updater.state.collectAsStateWithLifecycle()
                Fact("This app", "${dev.tokenchat.remote.service.Updater.installedName(ctx)} (${dev.tokenchat.remote.service.Updater.installedCode(ctx)})")
                Fact("TokenChat on the PC", hello?.version ?: "—")
                val build = hello?.app
                Fact("APK on the PC", build?.let { "${it.name ?: "?"} (${it.code})" } ?: "not offered")
                Fact("Connection", when (val k = conn) {
                    is ConnState.Live -> "live via ${k.host}"
                    is ConnState.Connecting -> "connecting (try ${k.attempt})"
                    is ConnState.Offline -> if (k.unauthorized) "refused: re-pair" else "offline"
                    else -> "idle"
                })
                val reason = when (val k = conn) { is ConnState.Connecting -> k.reason; is ConnState.Offline -> k.reason; else -> null }
                if (reason != null) Text("Last failure: $reason", fontSize = 12.sp, color = c.faint)
                if (upd is dev.tokenchat.remote.service.Updater.State.Failed) Text("Update failed: ${(upd as dev.tokenchat.remote.service.Updater.State.Failed).reason}", fontSize = 12.sp, color = c.red)
                val host = (conn as? ConnState.Live)?.host
                if (host != null && dev.tokenchat.remote.service.Updater.offer(ctx, build) != null)
                    Action("Install ${build?.name ?: "update"} from the PC", c.blue) { dev.tokenchat.remote.service.Updater.install(app, host) }
            }
        }
    }
}

/** The chips over the composer: tap one to edit it in the field below, ✕ to delete, Add/Save to keep the field. */
@Composable
private fun SnippetEditor(snippets: List<String>, onChange: (List<String>) -> Unit) {
    val c = LocalTokenColors.current
    var field by androidx.compose.runtime.saveable.rememberSaveable { androidx.compose.runtime.mutableStateOf("") }
    var editing by androidx.compose.runtime.saveable.rememberSaveable { androidx.compose.runtime.mutableStateOf(-1) }
    if (snippets.isEmpty()) Text("No snippets: the chip row above the composer is hidden.", fontSize = 12.sp, color = c.faint)
    snippets.forEachIndexed { i, sn ->
        Row(Modifier.fillMaxWidth().background(if (i == editing) c.sel else c.inset, RoundedCornerShape(10.dp))
            .clickable { editing = i; field = sn }.padding(start = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(sn, maxLines = 2, modifier = Modifier.weight(1f).padding(vertical = 8.dp))
            IconButton(onClick = {
                onChange(snippets.filterIndexed { j, _ -> j != i })
                if (editing == i) { editing = -1; field = "" } else if (editing > i) editing--
            }) { Icon(Icons.Filled.Close, contentDescription = "Delete snippet", tint = c.faint, modifier = Modifier.size(18.dp)) }
        }
    }
    Row(verticalAlignment = Alignment.CenterVertically) {
        androidx.compose.material3.OutlinedTextField(field, { field = it }, Modifier.weight(1f), maxLines = 4,
            placeholder = { Text(if (editing >= 0) "Edit snippet" else "New snippet", color = c.ghost) })
        androidx.compose.material3.TextButton(enabled = field.isNotBlank(), onClick = {
            val t = field.trim()
            onChange(if (editing in snippets.indices) snippets.mapIndexed { j, o -> if (j == editing) t else o } else snippets + t)
            field = ""; editing = -1
        }) { Text(if (editing >= 0) "Save" else "Add") }
        if (editing >= 0) androidx.compose.material3.TextButton(onClick = { field = ""; editing = -1 }) { Text("Cancel") }
    }
}

/** One label/value line in About. */
@Composable
private fun Fact(label: String, value: String) {
    val c = LocalTokenColors.current
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Text(label, color = c.dim, fontSize = 14.sp, modifier = Modifier.weight(1f))
        Text(value, color = c.text, fontSize = 14.sp)
    }
}

@Composable
private fun Section(title: String, content: @Composable () -> Unit) {
    val c = LocalTokenColors.current
    Column {
        Text(title.uppercase(), fontSize = 11.sp, color = c.faint, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(start = 4.dp, bottom = 6.dp))
        Column(Modifier.fillMaxWidth().background(c.card, RoundedCornerShape(14.dp)).padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) { content() }
    }
}

@Composable
private fun Toggle(title: String, sub: String, on: Boolean, onChange: (Boolean) -> Unit) {
    val c = LocalTokenColors.current
    Row(Modifier.fillMaxWidth().clickable { onChange(!on) }, verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(title)
            Text(sub, fontSize = 12.sp, color = c.faint)
        }
        Switch(on, onChange, colors = SwitchDefaults.colors(checkedTrackColor = c.blue))
    }
}

/** Segmented pills; the selected one filled. */
@Composable
private fun Choice(options: List<Pair<String, String>>, selected: String, onPick: (String) -> Unit) {
    val c = LocalTokenColors.current
    Row(Modifier.fillMaxWidth().background(c.inset, RoundedCornerShape(50)).padding(3.dp)) {
        options.forEach { (key, label) ->
            val on = key == selected
            Text(label, fontSize = 13.sp, color = if (on) c.text else c.dim, fontWeight = if (on) FontWeight.SemiBold else FontWeight.Normal,
                modifier = Modifier.weight(1f).background(if (on) c.sel else c.inset, RoundedCornerShape(50)).clickable { onPick(key) }
                    .padding(vertical = 8.dp), textAlign = androidx.compose.ui.text.style.TextAlign.Center)
        }
    }
}


@Composable
private fun Action(label: String, color: androidx.compose.ui.graphics.Color, onClick: () -> Unit) {
    Text(label, color = color, fontWeight = FontWeight.Medium, modifier = Modifier.fillMaxWidth().clickable(onClick = onClick).padding(vertical = 6.dp))
}
