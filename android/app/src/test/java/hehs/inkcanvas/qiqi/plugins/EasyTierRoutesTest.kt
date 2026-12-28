package hehs.inkcanvas.qiqi.plugins

import android.net.IpPrefix
import android.net.InetAddresses
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class EasyTierRoutesTest {
    @Test fun onlyTheSelectedPrivateVpnSubnetMayReachTheTicketAddress() {
        fun approved(route: String, address: String): Boolean = EasyTierRoutes.approved(
            IpPrefix(InetAddresses.parseNumericAddress(route.substringBefore('/')), route.substringAfter('/').toInt()),
            InetAddresses.parseNumericAddress(address))
        assertTrue(approved("10.1.0.0/16", "10.1.2.3"))
        assertTrue(approved("172.16.0.0/12", "172.25.3.6"))
        assertTrue(approved("192.168.4.0/24", "192.168.4.5"))
        assertFalse(approved("192.168.4.0/24", "192.168.5.6"))
        assertFalse(approved("172.0.0.0/8", "172.31.3.6"))
        assertFalse(approved("0.0.0.0/0", "10.1.2.3"))
        assertFalse(approved("100.64.0.0/10", "100.95.131.116"))
        assertFalse(approved("127.0.0.0/8", "127.0.0.1"))
        assertFalse(approved("::/0", "::1"))
    }
}
