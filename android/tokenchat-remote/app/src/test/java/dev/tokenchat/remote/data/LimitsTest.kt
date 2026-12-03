package dev.tokenchat.remote.data

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class LimitsTest {
    private fun g(pct: String, fill: Double = 0.0) = Gauge(fill, null, pct, "1h")
    private fun acct(n: String, five: String, active: Boolean = false) = Account(active, n, null, g(five), g("10%"))

    @Test fun pctParsesTextAndFallsBackToFill() {
        assertEquals(42.0, Limits.pct(g("42%")), 0.0)
        assertEquals(55.0, Limits.pct(g("-", 0.55)), 0.001)
    }

    @Test fun alertsOncePerBandAndAgainAfterReset() {
        var told = 0
        fun feed(p: Double): Int? { val (t, a) = Limits.step(told, p); told = t; return a }
        assertNull(feed(60.0))
        assertEquals(75, feed(76.0))
        assertNull(feed(80.0))
        assertEquals(90, feed(91.0))
        assertNull(feed(95.0))
        assertNull(feed(5.0))          // window reset
        assertEquals(75, feed(77.0))
    }

    @Test fun jumpingStraightPast90AlertsOnceAt90() {
        assertEquals(90 to 90, Limits.step(0, 93.0))
    }

    @Test fun spareIsTheInactiveAccountWithMostRoom() {
        val list = listOf(acct("1", "92%", active = true), acct("2", "40%"), acct("3", "12%"), acct("4", "85%"))
        assertEquals("3", Limits.spare(list)?.n)
        assertNull(Limits.spare(listOf(acct("1", "92%", active = true), acct("2", "85%"))))
    }
}
