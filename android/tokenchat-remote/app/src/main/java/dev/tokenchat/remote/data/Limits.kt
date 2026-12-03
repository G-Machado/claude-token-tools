package dev.tokenchat.remote.data

/**
 * The 5-hour limit alert's decisions, pure so they test without Android. Bands are 0 (under 75%), 75 and 90:
 * an alert fires when the active account enters a higher band than the last one told, and the told band
 * follows the gauge back down (the window reset), so the next climb alerts again.
 */
object Limits {
    val BANDS = intArrayOf(75, 90)

    /** "42%" → 42.0; falls back to the fill when the text is "-" or empty. */
    fun pct(g: Gauge): Double = g.pct.trim().removeSuffix("%").trim().toDoubleOrNull() ?: (g.fill * 100)

    fun band(pct: Double): Int = BANDS.lastOrNull { pct >= it } ?: 0

    /** (the band now told, the band to alert or null). */
    fun step(told: Int, pct: Double): Pair<Int, Int?> {
        val b = band(pct)
        return when {
            b > told -> b to b
            b < told -> b to null
            else -> told to null
        }
    }

    /** The signed-in account to swap to: not active, the most 5-hour room, at least 20% left (as the PC's LimitSwap). */
    fun spare(accounts: List<Account>): Account? =
        accounts.filter { !it.active && pct(it.five) <= 80 }.minByOrNull { pct(it.five) }
}
