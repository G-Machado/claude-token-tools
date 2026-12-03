package dev.tokenchat.remote.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.sp
import dev.tokenchat.remote.data.ProtocolJson
import dev.tokenchat.remote.data.obj
import dev.tokenchat.remote.data.str
import kotlinx.serialization.json.JsonObject

/** `#AARRGGBB` or `#RRGGBB` (theme.json, WPF order) → ARGB, or null. */
fun parseArgb(s: String?): Long? {
    val h = s?.trim()?.removePrefix("#") ?: return null
    return when (h.length) {
        6 -> h.toLongOrNull(16)?.let { 0xFF000000 or it }
        8 -> h.toLongOrNull(16)
        else -> null
    }
}

/** `#RRGGBB` or `#RRGGBBAA` (the sidebar rows, CSS order) → ARGB, or null. */
fun parseCss(s: String?): Long? {
    val h = s?.trim()?.removePrefix("#") ?: return null
    return when (h.length) {
        6 -> h.toLongOrNull(16)?.let { 0xFF000000 or it }
        8 -> h.toLongOrNull(16)?.let { ((it and 0xFF) shl 24) or (it ushr 8) }
        else -> null
    }
}

fun cssColor(s: String?, fallback: Color = Color.Gray): Color = parseCss(s)?.let { Color(it) } ?: fallback

/** TokenChat's own palette, every key of `/theme.json`. */
@Immutable
data class TokenColors(
    val card: Color, val inset: Color, val sel: Color, val line: Color, val track: Color, val thumb: Color,
    val text: Color, val dim: Color, val faint: Color, val ghost: Color,
    val green: Color, val yellow: Color, val orange: Color, val red: Color,
    val diffAdd: Color, val diffDel: Color, val blue: Color, val blueTint: Color, val yellowTint: Color, val greenTint: Color,
) {
    companion object {
        val Fallback = TokenColors(
            card = Color(0xFF1E1F22), inset = Color(0xFF17181A), sel = Color(0xFF2E3138), line = Color(0xFF34373D),
            track = Color(0xFF26282C), thumb = Color(0xFF4A4E56),
            text = Color(0xFFE6E6E6), dim = Color(0xFFB4B6BA), faint = Color(0xFF8A8D93), ghost = Color(0xFF5C5F66),
            green = Color(0xFF5FB86A), yellow = Color(0xFFE2B341), orange = Color(0xFFE08A3C), red = Color(0xFFE05A5A),
            diffAdd = Color(0xFF1F3A26), diffDel = Color(0xFF45232A), blue = Color(0xFF5B9BE6),
            blueTint = Color(0xFF1D2A3A), yellowTint = Color(0xFF3A3220), greenTint = Color(0xFF1E3324),
        )

        /** `{"colors":{"Card":"#AARRGGBB",...}}`; a missing or bad key keeps the fallback's. */
        fun fromJson(json: String?): TokenColors {
            val c = json?.let { runCatching { (ProtocolJson.parseToJsonElement(it) as? JsonObject)?.obj("colors") }.getOrNull() }
                ?: return Fallback
            fun k(name: String, d: Color) = parseArgb(c.str(name))?.let { Color(it) } ?: d
            val f = Fallback
            return TokenColors(
                k("Card", f.card), k("Inset", f.inset), k("Sel", f.sel), k("Line", f.line), k("Track", f.track), k("Thumb", f.thumb),
                k("Text", f.text), k("Dim", f.dim), k("Faint", f.faint), k("Ghost", f.ghost),
                k("Green", f.green), k("Yellow", f.yellow), k("Orange", f.orange), k("Red", f.red),
                k("DiffAdd", f.diffAdd), k("DiffDel", f.diffDel), k("Blue", f.blue),
                k("BlueTint", f.blueTint), k("YellowTint", f.yellowTint), k("GreenTint", f.greenTint),
            )
        }
    }
}

val LocalTokenColors = staticCompositionLocalOf { TokenColors.Fallback }

val Mono = FontFamily.Monospace

@Composable
fun TokenChatTheme(colors: TokenColors = TokenColors.Fallback, textScale: Float = 1f, content: @Composable () -> Unit) {
    val scheme = darkColorScheme(
        primary = colors.blue, onPrimary = Color.White, primaryContainer = colors.blueTint, onPrimaryContainer = colors.text,
        secondary = colors.yellow, onSecondary = Color.Black, secondaryContainer = colors.yellowTint, onSecondaryContainer = colors.text,
        tertiary = colors.green, tertiaryContainer = colors.greenTint,
        error = colors.red, onError = Color.White,
        background = colors.inset, onBackground = colors.text,
        surface = colors.inset, onSurface = colors.text, surfaceVariant = colors.card, onSurfaceVariant = colors.dim,
        surfaceContainer = colors.card, surfaceContainerHigh = colors.sel, surfaceContainerLow = colors.card,
        surfaceContainerHighest = colors.sel, surfaceContainerLowest = colors.inset,
        outline = colors.line, outlineVariant = colors.line,
    )
    val base = Typography()
    val type = base.copy(
        bodyLarge = base.bodyLarge.copy(fontSize = 16.sp, lineHeight = 23.sp),
        bodyMedium = base.bodyMedium.copy(fontSize = 15.sp, lineHeight = 21.sp),
    )
    val d = androidx.compose.ui.platform.LocalDensity.current
    CompositionLocalProvider(
        LocalTokenColors provides colors,
        androidx.compose.ui.platform.LocalDensity provides androidx.compose.ui.unit.Density(d.density, d.fontScale * textScale),
    ) {
        MaterialTheme(colorScheme = scheme, typography = type, content = content)
    }
}

val MonoStyle = TextStyle(fontFamily = Mono, fontSize = 13.sp, lineHeight = 18.sp)
