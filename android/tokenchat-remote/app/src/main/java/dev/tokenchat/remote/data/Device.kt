package dev.tokenchat.remote.data

import android.os.Build

/** Meta Quest (Horizon OS): a 2D panel with no usable camera for QR, usually on the home LAN, not Tailscale. */
val isQuest: Boolean by lazy {
    val m = Build.MANUFACTURER.lowercase()
    m == "oculus" || m == "meta" || Build.MODEL.lowercase().startsWith("quest")
}
