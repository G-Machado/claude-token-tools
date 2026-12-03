package dev.tokenchat.remote.ui.components

import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.tokenchat.remote.data.ConnState
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** Green "live", amber "reconnecting…" with a spinner, grey "offline · seen 14:02". */
@Composable
fun ConnectionPill(state: ConnState, modifier: Modifier = Modifier) {
    val c = LocalTokenColors.current
    val (color, label) = when (state) {
        is ConnState.Live -> c.green to "live"
        is ConnState.Connecting -> c.yellow to "reconnecting…"
        is ConnState.Offline -> c.faint to when {
            state.unauthorized -> "token refused"
            state.lastSeen == 0L -> "offline"
            else -> "offline · seen " + SimpleDateFormat("HH:mm", Locale.getDefault()).format(Date(state.lastSeen))
        }
        ConnState.Idle -> c.faint to "idle"
    }
    Row(
        modifier.background(color.copy(alpha = 0.16f), RoundedCornerShape(50)).padding(horizontal = 10.dp, vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (state is ConnState.Connecting) CircularProgressIndicator(Modifier.size(10.dp), color = color, strokeWidth = 1.5.dp)
        else Box(Modifier.size(8.dp).background(color, CircleShape))
        Spacer(Modifier.width(6.dp))
        Text(label, color = color, fontSize = 12.sp)
    }
}

/** Running pulse, waiting yellow dot, idle grey dot, cold/exited hollow ring. */
@Composable
fun StateGlyph(state: String?, waiting: Boolean, cold: Boolean = false, modifier: Modifier = Modifier) {
    val c = LocalTokenColors.current
    when {
        waiting -> Box(modifier.size(10.dp).background(c.yellow, CircleShape))
        state == "working" || state == "starting" -> {
            val a by rememberInfiniteTransition(label = "pulse").animateFloat(
                0.35f, 1f, infiniteRepeatable(tween(700), RepeatMode.Reverse), label = "a",
            )
            Box(modifier.size(10.dp).alpha(a).background(c.green, CircleShape))
        }
        cold || state == "exited" -> Box(modifier.size(10.dp).border(1.5.dp, c.ghost, CircleShape))
        else -> Box(modifier.size(10.dp).background(c.faint, CircleShape))
    }
}

/** The 3dp project stripe. */
@Composable
fun Stripe(color: Color, modifier: Modifier = Modifier) = Box(modifier.width(3.dp).background(color, RoundedCornerShape(2.dp)))
