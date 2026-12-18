package dev.tokenchat.remote.ui

import dev.tokenchat.remote.data.isQuest

import android.content.Context
import android.content.Intent
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.PairPayload
import dev.tokenchat.remote.data.PairResult
import dev.tokenchat.remote.data.Pairing
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import kotlinx.coroutines.launch

@Composable
private fun vpnOn(): Boolean {
    val ctx = LocalContext.current
    val cm = remember { ctx.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager }
    fun check() = cm.allNetworks.any { cm.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true }
    var on by remember { mutableStateOf(check()) }
    DisposableEffect(Unit) {
        val cb = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) { on = check() }
            override fun onLost(network: Network) { on = check() }
            override fun onCapabilitiesChanged(network: Network, caps: NetworkCapabilities) { on = check() }
        }
        cm.registerDefaultNetworkCallback(cb)
        onDispose { cm.unregisterNetworkCallback(cb) }
    }
    return on
}

/** First run: Tailscale check, scan the PC's QR, or type host + six digits. */
@Composable
fun PairScreen(app: TokenChatApp, initial: PairPayload?, onDone: () -> Unit = {}) {
    val c = LocalTokenColors.current
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var host by remember { mutableStateOf(initial?.hosts?.firstOrNull() ?: "") }
    var hosts by remember { mutableStateOf(initial?.hosts ?: emptyList()) }
    var name by remember { mutableStateOf(initial?.name) }
    var digits by remember { mutableStateOf(initial?.code ?: "") }
    var busy by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    val vpn = vpnOn()

    fun submit(code: String = digits, list: List<String> = (hosts + host).filter { it.isNotBlank() }) {
        if (code.length != 6 || list.isEmpty() || busy) return
        busy = true; error = null
        scope.launch {
            when (val r = Pairing.pair(app.connection.client, list, code, name)) {
                is PairResult.Ok -> { app.onPaired(r.paired); onDone() }
                PairResult.WrongCode -> { error = "Wrong code — check the PC's pairing window."; digits = "" }
                PairResult.TooMany -> error = "Too many tries. Pairing is shut for a minute."
                is PairResult.Unreachable -> error = if (isQuest) "Can't reach the PC (${r.detail}). Same Wi-Fi as the PC, and TokenChat running?"
                    else "Can't reach the PC (${r.detail}). Is Tailscale on, and TokenChat running?"
            }
            busy = false
        }
    }

    LaunchedEffect(initial) { if (initial != null) submit(initial.code, initial.hosts) }

    val scan = rememberLauncherForActivityResult(ScanContract()) { res ->
        val p = res.contents?.let(PairPayload::parse)
        if (p == null) { if (res.contents != null) error = "That QR isn't a TokenChat pairing code." ; return@rememberLauncherForActivityResult }
        hosts = p.hosts; host = p.hosts.first(); name = p.name; digits = p.code
        submit(p.code, p.hosts)
    }

    Column(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background).safeDrawingPadding().imePadding()
            .verticalScroll(rememberScrollState()).padding(20.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        Spacer(Modifier.height(24.dp))
        Text("Pair with your PC", style = MaterialTheme.typography.headlineSmall, color = c.text)
        Text("On the PC: TokenChat tray icon → Pair a phone…", color = c.faint)

        // Quest: no camera for the QR and usually on the home LAN, so only the typed path shows
        if (!isQuest) Step(1, "Tailscale is on", done = vpn) {
            Text(if (vpn) "A VPN is active on this phone." else "Turn Tailscale on so the phone can reach the PC away from home.", color = c.faint, fontSize = 14.sp)
            if (!vpn) TextButton(onClick = {
                val i = ctx.packageManager.getLaunchIntentForPackage("com.tailscale.ipn")
                    ?: Intent(Intent.ACTION_VIEW, android.net.Uri.parse("market://details?id=com.tailscale.ipn"))
                runCatching { ctx.startActivity(i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
            }) { Text("Open Tailscale") }
        }

        if (!isQuest) Step(2, "Scan the QR on the PC", done = false) {
            Button(
                onClick = {
                    scan.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setPrompt("Scan the TokenChat pairing QR").setBeepEnabled(false).setOrientationLocked(false))
                },
                enabled = !busy, modifier = Modifier.fillMaxWidth().height(52.dp),
            ) { Text("Scan QR", fontWeight = FontWeight.SemiBold) }
        }

        Step(if (isQuest) 1 else 3, if (isQuest) "Type the PC's address and code" else "Or type it in", done = false) {
            OutlinedTextField(
                value = host, onValueChange = { host = it.trim() },
                label = { Text(if (isQuest) "PC address (192.168.x.y:8765)" else "PC address (100.x.y.z:8765)") }, singleLine = true,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri), modifier = Modifier.fillMaxWidth(),
            )
            Spacer(Modifier.height(12.dp))
            DigitBoxes(digits, onChange = { digits = it; if (it.length == 6) submit(it) })
            Spacer(Modifier.height(12.dp))
            OutlinedButton(onClick = { submit() }, enabled = !busy && digits.length == 6 && (host.isNotBlank() || hosts.isNotEmpty()), modifier = Modifier.fillMaxWidth().height(48.dp)) {
                Text("Pair")
            }
        }

        if (busy) Row(verticalAlignment = Alignment.CenterVertically) {
            CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp); Spacer(Modifier.size(10.dp)); Text("Pairing…", color = c.dim)
        }
        error?.let { Text(it, color = c.red) }
    }
}

@Composable
private fun Step(n: Int, title: String, done: Boolean, content: @Composable () -> Unit) {
    val c = LocalTokenColors.current
    Column(Modifier.fillMaxWidth().background(c.card, RoundedCornerShape(14.dp)).padding(16.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(24.dp).background(if (done) c.green else c.sel, CircleShape), contentAlignment = Alignment.Center) {
                Text(if (done) "✓" else "$n", color = if (done) Color.Black else c.text, fontSize = 13.sp, fontWeight = FontWeight.Bold)
            }
            Spacer(Modifier.size(10.dp))
            Text(title, color = c.text, fontWeight = FontWeight.SemiBold)
        }
        Spacer(Modifier.height(10.dp))
        content()
    }
}

/** Six boxes over one hidden numeric field, so typing auto-advances and backspace walks back. */
@Composable
private fun DigitBoxes(value: String, onChange: (String) -> Unit) {
    val c = LocalTokenColors.current
    val focus = remember { FocusRequester() }
    BasicTextField(
        value = value,
        onValueChange = { v -> onChange(v.filter(Char::isDigit).take(6)) },
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword),
        textStyle = TextStyle(color = Color.Transparent),
        modifier = Modifier.focusRequester(focus),
        decorationBox = {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                repeat(6) { i ->
                    val ch = value.getOrNull(i)?.toString() ?: ""
                    val active = i == value.length
                    Box(
                        Modifier.weight(1f).height(56.dp).background(c.inset, RoundedCornerShape(10.dp))
                            .border(if (active) 2.dp else 1.dp, if (active) c.blue else c.line, RoundedCornerShape(10.dp)),
                        contentAlignment = Alignment.Center,
                    ) { Text(ch, fontSize = 24.sp, color = c.text, textAlign = TextAlign.Center, fontWeight = FontWeight.SemiBold) }
                }
            }
        },
    )
}
