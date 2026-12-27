package hehs.inkcanvas.qiqi.plugins

import org.junit.Assert.*
import org.junit.Test

// Synthetic loopback certificate only, with no retained private key or live listener.
private const val TEST_CERTIFICATE =
    "MIIBLjCB1aADAgECAgh5zs7VaNyoqzAKBggqhkjOPQQDAjASMRAwDgYDVQQDEwdJbmtDYXN0MCAXDTIwMDEwMTAwMDAwMFoYDzIw" +
    "OTkwMTAxMDAwMDAwWjASMRAwDgYDVQQDEwdJbmtDYXN0MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAER9VwWHWRbjEjrPmQGC6_" +
    "2B4rHl0_vHvEN8akk2l_skbkcfH5kBOeOnyIhl7jf89NVgc7tdM-o0TVfi2WlxTy9KMTMBEwDwYDVR0RBAgwBocEfwAAATAKBggq" +
    "hkjOPQQDAgNIADBFAiEAn84i0RoToh-lncr1AGTaNmJV6NPVUPq6a1Vcgv-TGeACIEonPJ1tdSPiC_4h12U6SkKm2zz8hvjqGir9" +
    "BThDUUUs"

internal fun invitation(mode: String = "pages", expires: Long = System.currentTimeMillis() + 120000L): String =
    "INKCAST2|$mode|127.0.0.1|32000|$expires|${"X".repeat(32)}|$TEST_CERTIFICATE"

class InkCastConnectionTest {
    @Test fun pageTicketsRemainDistinctAndCannotExchangeInk() {
        val pages = InkCastInvitation.parse(invitation())
        assertEquals(InkCastMode.PAGES, pages.mode)
        assertEquals("{\"Version\":2,\"Type\":\"pair\",\"Mode\":\"pages\",\"Token\":\"${"X".repeat(32)}\"}\n",
            pages.greeting())
        for (bytes in listOf(null, byteArrayOf(1))) {
            InkCastConnection().use { client ->
                assertThrows(IllegalArgumentException::class.java) { client.exchange(pages, bytes) { fail() } }
            }
        }
        for (mode in listOf("push", "pull")) {
            val file = InkCastInvitation.parse(invitation(mode))
            assertEquals(mode, file.mode.wire)
            InkCastConnection().use { client ->
                assertThrows(IllegalArgumentException::class.java) { client.openPages(file) { fail() } }
            }
        }
    }

    @Test fun invalidInvitationsAreRejectedWithoutOpeningSockets() {
        val now = System.currentTimeMillis()
        val valid = invitation(expires = now + 120000L)
        for (ticket in listOf(
            invitation("page"), invitation("PAGES"), invitation("push|pages"),
            invitation(expires = now), invitation(expires = now + 150001L),
            valid.replace("127.0.0.1", "8.8.8.8"), valid.replace("127.0.0.1", "localhost"),
            valid.replace("|32000|", "|80|"), valid.replaceFirst("XXX", "X X"), "$valid|extra"
        )) {
            assertThrows(IllegalArgumentException::class.java) { InkCastInvitation.parse(ticket, now) }
        }
    }

    @Test fun onlySingleRelativeStepsOrStatusAreEncoded() {
        for (step in -1..1) {
            assertEquals("{\"Version\":2,\"Type\":\"page\",\"Step\":$step}\n",
                InkCastPageState.request(step).toString(Charsets.US_ASCII))
        }
        for (step in listOf(-2, 2, Int.MIN_VALUE, Int.MAX_VALUE)) {
            assertThrows(IllegalArgumentException::class.java) { InkCastPageState.request(step) }
        }
    }

    @Test fun fixedFramesRefuseUnknownDuplicateOverflowAndOutOfRangeFields() {
        val good = """{"Version":2,"Type":"pages","Index":1,"Count":3,"Busy":false}"""
        assertEquals(InkCastPageState(1, 3, false), InkCastPageState.decode(good))
        for (bad in listOf(
            good.replace("pages", "page"), good.replace("2,", "1,"), good.replace("false", "0"),
            good.replace(":1,", ":0,"), good.replace(":1,", ":4,"), good.replace(":1,", ":01,"),
            good.replace(":3,", ":2147483648,"), good.replace(":3,", ":-1,"),
            good.replace("false", "true,\"Busy\":false"), good.replace("false", "false,\"Action\":\"push\""),
            good + "\r", good + "\n", good + good
        )) assertThrows(IllegalArgumentException::class.java) { InkCastPageState.decode(bad) }
    }

    @Test fun busyAndPageLimitsStillAllowManualRefresh() {
        val first = InkCastPageState(1, 2, false)
        val last = InkCastPageState(2, 2, false)
        assertTrue(first.permits(1))
        assertFalse(first.permits(-1))
        assertFalse(last.permits(1))
        assertTrue(last.permits(-1))
        for (state in listOf(InkCastPageState(1, 1, false), InkCastPageState(2, 3, true))) {
            assertFalse(state.permits(-1))
            assertFalse(state.permits(1))
            assertFalse(state.permits(2))
            assertTrue(state.permits(0))
        }
    }

    @Test fun cancelledAndUnapprovedConnectionsCannotSend() {
        val client = InkCastConnection()
        assertThrows(IllegalStateException::class.java) { client.page(0) }
        client.close()
        client.close()
        val ticket = InkCastInvitation.parse(invitation())
        assertThrows(IllegalArgumentException::class.java) { client.openPages(ticket) { fail() } }
        assertThrows(IllegalStateException::class.java) { client.page(1) }
    }
}
