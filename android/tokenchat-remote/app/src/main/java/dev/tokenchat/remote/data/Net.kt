package dev.tokenchat.remote.data

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * Process-wide network watch: whether a VPN (Tailscale) is up, and a retry kick on every change, so
 * turning Tailscale or Wi-Fi on reconnects at once instead of after the backoff (up to 30s).
 */
class Net(ctx: Context, private val onChange: () -> Unit) {
    private val cm = ctx.getSystemService(ConnectivityManager::class.java)
    private val _vpn = MutableStateFlow(check())
    val vpn: StateFlow<Boolean> = _vpn.asStateFlow()

    private fun check() = cm.allNetworks.any { cm.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true }

    init {
        cm.registerDefaultNetworkCallback(object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) = changed()
            override fun onLost(network: Network) = changed()
            override fun onCapabilitiesChanged(network: Network, caps: NetworkCapabilities) {
                if (check() != _vpn.value) changed()
            }
        })
    }

    private fun changed() { _vpn.value = check(); onChange() }

    companion object {
        const val TAILSCALE = "com.tailscale.ipn"
    }
}
