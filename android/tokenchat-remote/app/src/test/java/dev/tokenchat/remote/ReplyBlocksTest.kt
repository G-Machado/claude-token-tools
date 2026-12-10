package dev.tokenchat.remote

import dev.tokenchat.remote.ui.components.BlockKind
import dev.tokenchat.remote.ui.components.PathChips
import dev.tokenchat.remote.ui.components.ReplyBlocks
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Mirrors TokenChat.Core.Tests ReplyBlocksTests.cs: keep the reply string identical so the keys stay shared. */
class ReplyBlocksTest {
    private val reply = """
        **Plan approved, step 1 started.**

        **You do**
        1. Commit the parser when happy
        2. [x] Reboot the phone,
           then reopen the app

        **Ticker**
        - -19 step 1 · -18 waiting

        **Done**
        - [x] `C:/Users/me/src/ReplyBlocks.cs:12` — parser added

        ### Blocked
        CloseRequest edits uncommitted

        **Basis**
        - confirmed by `dotnet test`
        ```
        **not a heading**
        ```
    """.trimIndent()

    @Test fun sectionsInOrderWithKinds() {
        val b = ReplyBlocks.parse(reply)
        assertEquals(listOf(BlockKind.Neutral, BlockKind.YouDo, BlockKind.Ticker, BlockKind.Done, BlockKind.Warn, BlockKind.Basis), b.map { it.kind })
        assertEquals(listOf("", "You do", "Ticker", "Done", "Blocked", "Basis"), b.map { it.title })
        assertTrue(b.last().markdown.contains("**not a heading**"))
    }

    @Test fun verdictLineIsNotAHeading() {
        assertNull(ReplyBlocks.headingOf("**Plan approved, step 1 started.**"))
        assertEquals("Basis", ReplyBlocks.headingOf("**Basis:**"))
        assertEquals("You do", ReplyBlocks.headingOf("## You do"))
        assertNull(ReplyBlocks.headingOf("**a** and **b**"))
    }

    @Test fun youDoItemsTickAndOfferActions() {
        val you = ReplyBlocks.parse(reply)[1]
        assertEquals(2, you.items.size)
        assertFalse(you.items[0].checked)
        assertTrue(you.items[1].checked)
        assertEquals("Reboot the phone, then reopen the app", you.items[1].text)
        assertEquals(listOf("commit"), you.items[0].actions)
        assertEquals(listOf("reboot"), you.items[1].actions)
        assertEquals("${you.key}/1", you.items[1].key)
    }

    @Test fun keyIsStable() = assertEquals("A9993E364706", ReplyBlocks.key("abc"))

    @Test fun kinds() {
        assertEquals(BlockKind.Done, ReplyBlocks.kindOf("logged to board"))
        assertEquals(BlockKind.Warn, ReplyBlocks.kindOf("Risks"))
        assertEquals(BlockKind.Neutral, ReplyBlocks.kindOf("Next"))
        assertEquals(BlockKind.Ticker, ReplyBlocks.kindOf("Ticker (3)"))
    }

    @Test fun pathChipsShortenToFileAndLine() {
        val hits = PathChips.find("see `C:/Users/me/src/ReplyBlocks.cs:12`, ~/.claude/CLAUDE.md and /c/x/y.txt. Not a/b.")
        assertEquals(listOf("ReplyBlocks.cs:12", "CLAUDE.md", "y.txt"), hits.map { it.label })
        assertEquals("C:/Users/me/src/ReplyBlocks.cs:12", hits[0].path)
        assertEquals("/c/x/y.txt", hits[2].path)
    }

    @Test fun backslashPath() {
        val h = PathChips.find("in C:\\Users\\me\\notes.md:3-9 now").single()
        assertEquals("notes.md:3-9", h.label)
    }

    @Test fun replyWithoutHeadingsIsOneNeutralBlock() {
        val b = ReplyBlocks.parse("just text\n\nmore").single()
        assertEquals(BlockKind.Neutral, b.kind)
    }
}
