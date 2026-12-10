package dev.tokenchat.remote.data

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/**
 * The pure patch reducer: changed rows replace theirs by id (new ids append), then when [Msg.Patch.order]
 * is present the list is rebuilt in that order, dropping ids the order no longer names and skipping
 * ids it names that no row is known for. A nested change re-sends its whole top-level row, so
 * replacing by top-level id is enough.
 */
fun applyPatch(rows: List<Row>, patch: Msg.Patch): List<Row> {
    val changed = patch.items.associateBy { it.id }
    val replaced = rows.map { changed[it.id] ?: it }
    val known = rows.mapTo(HashSet()) { it.id }
    val merged = replaced + patch.items.filter { it.id !in known }
    val order = patch.order ?: return merged
    val byId = merged.associateBy { it.id }
    return order.mapNotNull { byId[it] }
}

/** A prompt typed while offline. */
data class Queued(val id: Long, val tab: Int, val text: String)

/** What the UI reads. Fed by [Connection.messages]; also the only place ops are sent from. */
class Store(private val connection: Connection, scope: CoroutineScope) {
    private val _hello = MutableStateFlow<Msg.Hello?>(null)
    private val _tabs = MutableStateFlow<List<TabInfo>>(emptyList())
    private val _side = MutableStateFlow<List<SideRow>>(emptyList())
    private val _usage = MutableStateFlow<List<Account>>(emptyList())
    private val _attention = MutableStateFlow<List<Pending>>(emptyList())
    private val _selected = MutableStateFlow<Int?>(null)
    private val _rows = MutableStateFlow<List<Row>>(emptyList())
    private val _projects = MutableStateFlow<Msg.Projects?>(null)
    private val _org = MutableStateFlow<Msg.Org?>(null)
    private val _manager = MutableStateFlow<ManagerInfo?>(null)
    private val _history = MutableStateFlow<Msg.History?>(null)
    /** Non-null while the organogram screen is open: the cards whose read comments it lists. */
    private var orgExpanded: Set<String>? = null
    /** Prompts typed while offline, oldest first; flushed in order on the next Live. */
    private val _outbox = MutableStateFlow<List<Queued>>(emptyList())
    private val _events = MutableSharedFlow<Msg>(extraBufferCapacity = 16)

    val hello: StateFlow<Msg.Hello?> = _hello.asStateFlow()
    val tabs: StateFlow<List<TabInfo>> = _tabs.asStateFlow()
    /** The manager tab's figures for the Manager nav item; null while none is open (or an older PC). */
    val manager: StateFlow<ManagerInfo?> = _manager.asStateFlow()
    val side: StateFlow<List<SideRow>> = _side.asStateFlow()
    val usage: StateFlow<List<Account>> = _usage.asStateFlow()
    val attention: StateFlow<List<Pending>> = _attention.asStateFlow()
    val selected: StateFlow<Int?> = _selected.asStateFlow()
    val rows: StateFlow<List<Row>> = _rows.asStateFlow()
    val projects: StateFlow<Msg.Projects?> = _projects.asStateFlow()
    val org: StateFlow<Msg.Org?> = _org.asStateFlow()
    val history: StateFlow<Msg.History?> = _history.asStateFlow()
    val outbox: StateFlow<List<Queued>> = _outbox.asStateFlow()
    /** One-shot messages: opened, turn, error, swapped. */
    val events: SharedFlow<Msg> = _events.asSharedFlow()
    val state get() = connection.state

    init {
        scope.launch { connection.messages.collect(::reduce) }
        scope.launch {
            // after a reconnect the server forgets which tab this client showed
            connection.state.collect {
                if (it !is ConnState.Live) return@collect
                _selected.value?.let { t -> connection.send(Ops.select(t)) }
                orgExpanded?.let { connection.send(Ops.org(it)) }
                flushOutbox()
            }
        }
    }

    fun reduce(m: Msg) {
        when (m) {
            is Msg.Hello -> _hello.value = m
            is Msg.Tabs -> { _tabs.value = m.tabs; _side.value = m.side; _usage.value = m.usage; _manager.value = m.manager }
            is Msg.Attention -> _attention.value = m.pending
            is Msg.Snapshot -> if (m.tab == null || m.tab == _selected.value) _rows.value = m.items
            is Msg.Patch -> _rows.update { applyPatch(it, m) }
            is Msg.Projects -> _projects.value = m
            is Msg.Org -> _org.value = m
            // also an event: the History screen tells a fresh answer from a cached one (an old PC never answers)
            is Msg.History -> { _history.value = m; _events.tryEmit(m) }
            is Msg.Opened, is Msg.TurnDone, is Msg.Error, is Msg.Swapped, is Msg.Commented -> _events.tryEmit(m)
            is Msg.Unknown -> Unit
        }
    }

    fun tab(id: Int?): TabInfo? = _tabs.value.firstOrNull { it.id == id }

    fun select(tab: Int) {
        if (_selected.value != tab) _rows.value = emptyList()
        _selected.value = tab
        connection.send(Ops.select(tab))
    }

    /** True when it went out now, false when it was queued for the next reconnect. With [files] nothing is
     *  queued (megabytes do not wait in memory): false means it did not go and the composer keeps it. */
    fun send(tab: Int, text: String, files: List<Attachment> = emptyList()): Boolean {
        if (files.isNotEmpty()) return _outbox.value.none { it.tab == tab } && connection.send(Ops.send(tab, text, files))
        if (_outbox.value.none { it.tab == tab } && connection.send(Ops.send(tab, text))) return true
        _outbox.update { it + Queued(System.nanoTime(), tab, text) }   // behind earlier queued prompts for this tab
        return false
    }

    fun unqueue(id: Long) = _outbox.update { q -> q.filterNot { it.id == id } }

    /** Sends queued prompts oldest first; stops at the first that fails (the socket dropped again). */
    fun flushOutbox() {
        while (true) {
            val next = _outbox.value.firstOrNull() ?: return
            if (!connection.send(Ops.send(next.tab, next.text))) return
            unqueue(next.id)
        }
    }

    fun stop(tab: Int) = connection.send(Ops.stop(tab))
    fun rename(tab: Int, title: String) = connection.send(Ops.rename(tab, title))
    fun close(tab: Int) = connection.send(Ops.close(tab))
    /** /park as a prompt: the session writes its checkpoint (queued like any prompt while offline). */
    fun park(tab: Int) = send(tab, "/park")
    fun permission(t: Target, decision: String) = connection.send(Ops.permission(t, decision))
    fun answer(t: Target, answers: Map<String, String>) = connection.send(Ops.answer(t, answers))
    fun decline(t: Target) = connection.send(Ops.decline(t))
    fun card(t: Target, key: String) = connection.send(Ops.card(t, key))
    fun requestProjects() = connection.send(Ops.projects())
    fun requestHistory() = connection.send(Ops.history())
    fun openPast(sid: String) = connection.send(Ops.historyOpen(sid))
    fun openOrg() { val e = orgExpanded ?: emptySet(); orgExpanded = e; connection.send(Ops.org(e)) }
    fun closeOrg() { orgExpanded = null; connection.send(Ops.orgClose()) }
    /** Shows or hides card [key]'s read comments. */
    fun toggleRead(key: String) {
        val e = orgExpanded ?: emptySet()
        orgExpanded = if (key in e) e - key else e + key
        connection.send(Ops.org(orgExpanded!!))
    }
    /** Shows or hides session card [key]'s queued board tasks under it. */
    fun toggleQueue(key: String) = connection.send(Ops.orgQueue(key))
    fun swap(n: String) = connection.send(Ops.swap(n))
    fun newSession(dir: String, prompt: String, model: String?, effort: String?) =
        connection.send(Ops.new(dir, prompt, model, effort))
}
