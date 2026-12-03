package dev.tokenchat.remote.data

import org.junit.Assert.assertEquals
import org.junit.Test

class SearchTest {
    private fun tab(id: Int, title: String, snippet: String? = null) =
        TabInfo(id, title, "Game", null, "idle", null, false, true, snippet = snippet)

    private fun row(tab: Int?, name: String, project: String? = "Game", depth: Int = 0) =
        SideRow.Session(tab, name, project, null, "idle", depth, false, null)

    @Test fun matchesTitleProjectAndSnippetIgnoringCase() {
        val side = listOf(SideRow.Header("Game", null, 3, true, null), row(1, "Fix thruster"), row(2, "Radar scan", depth = 1), row(null, "parked one", "Tools"))
        val tabs = listOf(tab(1, "Fix thruster"), tab(2, "Radar scan", snippet = "The THRUSTER flame now fades"))
        assertEquals(listOf(1, 2), SessionSearch.filter(side, tabs, "thruster").map { it.tab })
        assertEquals(listOf<Int?>(null), SessionSearch.filter(side, tabs, "tools").map { it.tab })
        assertEquals(0, SessionSearch.filter(side, tabs, "radar").single().depth)   // flattened
    }

    @Test fun blankQueryIsEmptyAndOldServerFallsBackToTabs() {
        val tabs = listOf(tab(1, "Alpha"), tab(2, "Beta"))
        assertEquals(emptyList<SideRow.Session>(), SessionSearch.filter(emptyList(), tabs, "  "))
        assertEquals(listOf(2), SessionSearch.filter(emptyList(), tabs, "bet").map { it.tab })
    }
}

class StatusTest {
    @Test fun mostUrgentWins() {
        assertEquals(RowText.Kind.Needs to "Needs you · 2", RowText.status("working", false, 2, "Read a", "hi"))
        assertEquals(RowText.Kind.Needs to "Needs you", RowText.status("idle", true, 0, null, "hi"))
        assertEquals(RowText.Kind.Working to "Read a", RowText.status("working", false, 0, "Read a", "hi"))
        assertEquals(RowText.Kind.Working to "Thinking…", RowText.status("starting", false, 0, null, null))
        assertEquals(RowText.Kind.Idle to "hi", RowText.status("idle", false, 0, null, "hi"))
    }
}
