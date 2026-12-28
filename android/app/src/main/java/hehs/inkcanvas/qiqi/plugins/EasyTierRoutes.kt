package hehs.inkcanvas.qiqi.plugins

import android.content.Context
import android.net.ConnectivityManager
import android.net.IpPrefix
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.os.Handler
import android.os.Looper
import java.io.Closeable
import java.net.InetAddress
import java.net.Socket

/** An explicit choice of an already configured VPN. A route never changes the system network. */
internal class EasyTierRoutes(context: Context) {
    data class Route(val network: Network, val label: String)

    private val manager = context.getSystemService(ConnectivityManager::class.java)

    @Suppress("DEPRECATION")
    fun candidates(address: InetAddress? = null): List<Route> = runCatching {
        val cm = manager ?: return@runCatching emptyList()
        cm.allNetworks.mapNotNull { network ->
            val link = cm.getLinkProperties(network)
            if (valid(network, link, address)) Route(network, link?.interfaceName ?: network.toString()) else null
        }
    }.getOrDefault(emptyList())

    fun open(route: Route, address: InetAddress): Socket {
        val cm = checkNotNull(manager)
        require(valid(route.network, cm.getLinkProperties(route.network), address))
        return route.network.socketFactory.createSocket()
    }

    fun watch(route: Route, address: InetAddress, lost: () -> Unit): Closeable {
        val cm = checkNotNull(manager)
        require(valid(route.network, cm.getLinkProperties(route.network), address))
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onLost(network: Network) { if (network == route.network) lost() }
            override fun onLinkPropertiesChanged(network: Network, properties: LinkProperties) {
                if (network == route.network && !valid(network, properties, address)) lost()
            }
            override fun onCapabilitiesChanged(network: Network, capabilities: NetworkCapabilities) {
                if (network == route.network && !capabilities.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) lost()
            }
        }
        val request = NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_VPN)
            .removeCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build()
        cm.registerNetworkCallback(request, callback, Handler(Looper.getMainLooper()))
        return Closeable { runCatching { cm.unregisterNetworkCallback(callback) } }
    }

    private fun valid(network: Network, properties: LinkProperties?, address: InetAddress?): Boolean =
        manager?.getNetworkCapabilities(network)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true &&
            properties?.routes?.any { approved(it.destination, address) } == true

    companion object {
        fun approved(prefix: IpPrefix, address: InetAddress?): Boolean {
            val requiredBits = privatePrefix(prefix.address)
            return requiredBits > 0 && prefix.prefixLength >= requiredBits &&
                (address == null || privatePrefix(address) > 0 && prefix.contains(address))
        }

        private fun privatePrefix(address: InetAddress): Int {
            val bytes = address.address
            if (bytes.size != 4) return 0
            val a = bytes[0].toInt() and 255
            val b = bytes[1].toInt() and 255
            return when {
                a == 10 -> 8
                a == 172 && b in 16..31 -> 12
                a == 192 && b == 168 -> 16
                else -> 0
            }
        }
    }
}
