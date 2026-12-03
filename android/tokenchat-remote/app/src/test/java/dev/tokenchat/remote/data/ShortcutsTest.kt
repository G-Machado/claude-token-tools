package dev.tokenchat.remote.data

import dev.tokenchat.remote.service.Shortcuts
import org.junit.Assert.assertEquals
import org.junit.Test

class ShortcutsTest {
    private fun tab(id: Int, last: String?) = TabInfo(id, "t$id", null, null, "idle", null, false, true, last = last)

    @Test fun recentIsNewestFirstAndCapped() {
        val tabs = listOf(tab(1, "2026-12-01T10:00:00Z"), tab(2, null), tab(3, "2026-12-01T12:00:00Z"), tab(4, "2026-12-01T11:00:00Z"))
        assertEquals(listOf(3, 4, 1), Shortcuts.recent(tabs).map { it.id })
    }
}
