package dev.tokenchat.remote.data

import dev.tokenchat.remote.ui.theme.TokenColors
import dev.tokenchat.remote.ui.theme.parseArgb
import dev.tokenchat.remote.ui.theme.parseCss
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ApplyPatchTest {
    private fun text(id: Int, t: String) = Row.Text(id, false, t, false)
    private val base = listOf(text(1, "a"), text(2, "b"), text(3, "c"))

    @Test fun newRowAppends() {
        val out = applyPatch(base, Msg.Patch(listOf(text(4, "d")), null))
        assertEquals(listOf(1, 2, 3, 4), out.map { it.id })
    }

    @Test fun newRowWithOrderLandsWhereOrderSays() {
        val out = applyPatch(base, Msg.Patch(listOf(text(4, "d")), listOf(1, 4, 2, 3)))
        assertEquals(listOf(1, 4, 2, 3), out.map { it.id })
    }

    @Test fun changedRowReplacedInPlace() {
        val out = applyPatch(base, Msg.Patch(listOf(text(2, "B")), null))
        assertEquals(listOf("a", "B", "c"), out.map { (it as Row.Text).text })
    }

    @Test fun reorderDropsRowsTheOrderNoLongerNames() {
        val out = applyPatch(base, Msg.Patch(emptyList(), listOf(3, 1)))
        assertEquals(listOf(3, 1), out.map { it.id })
    }

    @Test fun orderNamingAnUnknownIdSkipsIt() {
        val out = applyPatch(base, Msg.Patch(emptyList(), listOf(1, 99, 2, 3)))
        assertEquals(listOf(1, 2, 3), out.map { it.id })
    }

    @Test fun nestedGroupChildChangeResendsTheTopRow() {
        val child = Row.Tool(6, false, "Grep", null, null, null, null, null, false, null, false, false, true)
        val group = Row.Group(5, false, "1 search", null, null, false, null, true, false, listOf(child))
        val rows = base + group
        val done = group.copy(running = false, children = listOf(child.copy(running = false, result = "3 hits")))
        val out = applyPatch(rows, Msg.Patch(listOf(done), null))
        val g = out.last() as Row.Group
        assertEquals(4, out.size)
        assertEquals("3 hits", (g.children.single() as Row.Tool).result)
    }

    @Test fun reducerFromWireJson() {
        val snap = Msg.parse("""{"type":"snapshot","tab":1,"items":[{"id":1,"k":"user","text":"go"},{"id":2,"k":"text","text":"x","streaming":true}]}""") as Msg.Snapshot
        val patch = Msg.parse("""{"type":"patch","items":[{"id":2,"k":"text","text":"xy","streaming":false},{"id":3,"k":"turn","summary":"ok"}],"order":[1,2,3]}""") as Msg.Patch
        val out = applyPatch(snap.items, patch)
        assertEquals(listOf(1, 2, 3), out.map { it.id })
        assertEquals("xy", (out[1] as Row.Text).text)
        assertTrue(out[2] is Row.Turn)
    }

    @Test fun colors() {
        assertEquals(0x80112233L, parseArgb("#80112233"))
        assertEquals(0xFF112233L, parseArgb("#112233"))
        assertEquals(0x80112233L, parseCss("#11223380"))
        assertEquals(0xFF112233L, parseCss("#112233"))
        assertNull(parseArgb("nope")); assertNull(parseCss(null))
        val c = TokenColors.fromJson("""{"colors":{"Card":"#FF010203","Yellow":"bad"}}""")
        assertEquals(TokenColors.Fallback.yellow, c.yellow)
        assertEquals(TokenColors.Fallback, TokenColors.fromJson("garbage"))
    }
}
