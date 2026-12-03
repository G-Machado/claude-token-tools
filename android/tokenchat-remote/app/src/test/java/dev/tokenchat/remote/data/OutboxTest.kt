package dev.tokenchat.remote.data

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Test

class OutboxTest {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)

    @Test fun offlineSendQueuesInOrderAndUnqueueDrops() {
        val store = Store(Connection(scope), scope)   // never started: no socket, every send fails
        assertFalse(store.send(3, "first"))
        assertFalse(store.send(3, "second"))
        assertFalse(store.send(5, "other tab"))
        assertEquals(listOf("first", "second", "other tab"), store.outbox.value.map { it.text })
        store.flushOutbox()   // still offline: nothing leaves
        assertEquals(3, store.outbox.value.size)
        store.unqueue(store.outbox.value[1].id)
        assertEquals(listOf("first", "other tab"), store.outbox.value.map { it.text })
    }
}
