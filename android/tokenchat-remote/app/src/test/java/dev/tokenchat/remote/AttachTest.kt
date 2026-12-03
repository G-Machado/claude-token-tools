package dev.tokenchat.remote

import dev.tokenchat.remote.data.AttachRules
import dev.tokenchat.remote.data.Attachment
import dev.tokenchat.remote.data.Ops
import dev.tokenchat.remote.data.Snippets
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class AttachTest {
    private fun a(bytes: Int, name: String = "x.jpg") = Attachment(name, "image/jpeg", "", bytes)

    @Test fun fitKeepsSmallAndScalesLongEdge() {
        assertEquals(800 to 600, AttachRules.fitWithin(800, 600))
        assertEquals(1568 to 1176, AttachRules.fitWithin(4000, 3000))
        assertEquals(882 to 1568, AttachRules.fitWithin(2250, 4000))
    }

    @Test fun sampleSizeStaysAboveTarget() {
        assertEquals(1, AttachRules.sampleSize(1568, 1000))
        assertEquals(2, AttachRules.sampleSize(4000, 3000))
        assertEquals(4, AttachRules.sampleSize(8000, 6000))
    }

    @Test fun refuseCountsFilesSizeAndTotal() {
        assertNull(AttachRules.refuse(emptyList(), a(1000)))
        assertNotNull(AttachRules.refuse(emptyList(), a(AttachRules.FILE_MAX_BYTES + 1)))
        assertNotNull(AttachRules.refuse(List(3) { a(4 shl 20) }, a(1 shl 20)))
        assertNotNull(AttachRules.refuse(List(AttachRules.MAX_FILES) { a(1) }, a(1)))
    }

    @Test fun sendCarriesFilesOnlyWhenGiven() {
        assertFalse(Ops.send(3, "hi").containsKey("files"))
        val withFile = Ops.send(3, "", listOf(Attachment("p.png", "image/png", "AAAA", 3)))
        val f = (withFile["files"] as JsonArray)[0] as JsonObject
        assertEquals("p.png", f["name"]!!.jsonPrimitive.content)
        assertEquals("image/png", f["mime"]!!.jsonPrimitive.content)
        assertEquals("AAAA", f["b64"]!!.jsonPrimitive.content)
        assertEquals("", withFile["text"]!!.jsonPrimitive.content)
    }

    @Test fun snippetsRoundTripAndInsert() {
        val l = listOf("say \"hi\"", "/park")
        assertEquals(l, Snippets.decode(Snippets.encode(l)))
        assertEquals(Snippets.defaults, Snippets.decode(null))
        assertEquals(Snippets.defaults, Snippets.decode("not json"))
        assertEquals("/park", Snippets.insert("", "/park"))
        assertEquals("fix it continue", Snippets.insert("fix it", "continue"))
        assertEquals("fix it\ncontinue", Snippets.insert("fix it\n", "continue"))
    }
}
