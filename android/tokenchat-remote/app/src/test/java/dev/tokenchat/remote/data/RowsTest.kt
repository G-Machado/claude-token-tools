package dev.tokenchat.remote.data

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Instant

class RowsTest {
    private fun tab(id: Int, last: String?, state: String = "idle", snippet: String? = "Done", sid: String? = "s$id") =
        TabInfo(id, "t$id", "Game", null, state, null, false, true, sid = sid, last = last, snippet = snippet)

    private val t0 = "2026-11-18T15:00:00.0000000Z"
    private val t1 = "2026-11-18T15:05:00.0000000Z"

    @Test fun agoBuckets() {
        val now = Instant.parse(t0).toEpochMilli()
        assertEquals("now", RowText.ago(t0, now + 30_000))
        assertEquals("5m", RowText.ago(t0, now + 5 * 60_000))
        assertEquals("3h", RowText.ago(t0, now + 3 * 3_600_000))
        assertEquals("2d", RowText.ago(t0, now + 2 * 86_400_000L))
        assertEquals("now", RowText.ago(t0, now - 10_000))   // PC clock ahead of the phone
        assertNull(RowText.ago(null, now))
        assertNull(RowText.ago("garbage", now))
    }

    @Test fun subtitleSkipsMissingParts() {
        assertEquals("Game · 5m · Build passes", RowText.subtitle("Game", "5m", "Build passes"))
        assertEquals("5m", RowText.subtitle("", "5m", null))
    }

    @Test fun firstSightingIsRead() {
        val seen = Unread.baseline(emptyMap(), listOf(tab(1, t0), tab(2, null)))!!
        assertEquals(mapOf("s1" to t0), seen)
        assertFalse(Unread.isUnread(tab(1, t0), seen))
        assertNull(Unread.baseline(seen, listOf(tab(1, t1))))   // known keys are not re-baselined
    }

    @Test fun laterActivityIsUnreadUntilMarked() {
        val seen = mapOf("s1" to t0)
        assertTrue(Unread.isUnread(tab(1, t1), seen))
        assertFalse(Unread.isUnread(tab(1, t1, state = "working"), seen))   // not until the turn ends
        assertFalse(Unread.isUnread(tab(1, t1, snippet = null), seen))
        val marked = Unread.markRead(seen, tab(1, t1))!!
        assertFalse(Unread.isUnread(tab(1, t1), marked))
        assertNull(Unread.markRead(marked, tab(1, t1)))
    }

    @Test fun keyFallsBackToTabId() = assertEquals("tab:4", Unread.key(tab(4, t0, sid = null)))

    @Test fun trimKeepsTheNewest() {
        val m = (0 until Unread.KEEP + 5).associate { "s$it" to "2026-11-18T15:%02d:00.0000000Z".format(it % 60) + it }
        val kept = Unread.trim(m)
        assertEquals(Unread.KEEP, kept.size)
        assertEquals(m.entries.maxByOrNull { it.value }!!.key in kept, true)
    }

    @Test fun tabsCarrySidLastSnippetPinned() {
        val m = Msg.parse(
            """{"type":"tabs","side":[],"usage":[],"tabs":[{"id":3,"title":"fix","state":"idle","sid":"abc","last":"$t0","snippet":"Build passes","pinned":true}]}""",
        ) as Msg.Tabs
        val t = m.tabs.single()
        assertEquals("abc", t.sid); assertEquals(t0, t.last); assertEquals("Build passes", t.snippet); assertTrue(t.pinned)
    }

    @Test fun renameAndCloseOps() {
        assertEquals("""{"op":"rename","tab":3,"title":"Sidebar rows"}""", Ops.rename(3, "Sidebar rows").compact())
        assertEquals("""{"op":"close","tab":3}""", Ops.close(3).compact())
    }
}
