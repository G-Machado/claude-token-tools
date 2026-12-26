package dev.tokenchat.remote.data

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.put

/**
 * The remote server's wire protocol (windows/token-chat RemoteServer.cs + RemoteProjection.cs).
 * Parsing is tolerant: unknown message types and row kinds become [Msg.Unknown] / [Row.Unknown],
 * missing fields take defaults, and nothing here throws on a well-formed JSON object.
 */
val ProtocolJson = Json { ignoreUnknownKeys = true; isLenient = true }

// ---- tolerant field access -------------------------------------------------------------------

internal fun JsonObject.str(key: String): String? =
    (this[key] as? JsonPrimitive)?.takeIf { it !is JsonNull }?.content

internal fun JsonObject.int(key: String): Int? = (this[key] as? JsonPrimitive)?.let { it.intOrNull ?: it.doubleOrNull?.toInt() }
internal fun JsonObject.dbl(key: String): Double? = (this[key] as? JsonPrimitive)?.doubleOrNull
internal fun JsonObject.bool(key: String): Boolean = (this[key] as? JsonPrimitive)?.booleanOrNull ?: false
internal fun JsonObject.obj(key: String): JsonObject? = this[key] as? JsonObject
internal fun JsonObject.arr(key: String): JsonArray = this[key] as? JsonArray ?: JsonArray(emptyList())
internal fun JsonObject.objs(key: String): List<JsonObject> = arr(key).mapNotNull { it as? JsonObject }
internal fun JsonObject.strs(key: String): List<String> =
    arr(key).mapNotNull { (it as? JsonPrimitive)?.takeIf { p -> p !is JsonNull }?.content }

// ---- transcript rows -------------------------------------------------------------------------

data class Option(val label: String, val description: String?, val recommended: Boolean)
data class Question(val text: String, val header: String?, val multi: Boolean, val options: List<Option>)
data class CardAction(val label: String, val key: String, val primary: Boolean)
data class DiffLine(val kind: String, val text: String)

/** One transcript row, by `k`. [id] is the row id within its tab (0 for attention-feed copies). */
sealed interface Row {
    val id: Int
    val renewal: Boolean

    data class User(override val id: Int, override val renewal: Boolean, val text: String, val files: List<String>) : Row
    data class Text(override val id: Int, override val renewal: Boolean, val text: String, val streaming: Boolean) : Row
    data class Thinking(override val id: Int, override val renewal: Boolean, val text: String, val streaming: Boolean) : Row
    data class Tool(
        override val id: Int, override val renewal: Boolean,
        val verb: String, val subject: String?, val detail: String?, val command: String?, val outcome: String?,
        val tokens: String?, val big: Boolean, val result: String?, val error: Boolean, val interrupted: Boolean,
        val running: Boolean,
    ) : Row
    data class Group(
        override val id: Int, override val renewal: Boolean,
        val title: String, val aside: String?, val tokens: String?, val big: Boolean, val state: String?,
        val running: Boolean, val failed: Boolean, val children: List<Row>,
    ) : Row
    data class Segment(override val id: Int, override val renewal: Boolean, val header: String?, val children: List<Row>) : Row
    data class Note(override val id: Int, override val renewal: Boolean, val kind: String, val text: String, val detail: String?) : Row
    data class Turn(override val id: Int, override val renewal: Boolean, val summary: String, val error: Boolean, val detail: String?) : Row
    data class Permission(
        override val id: Int, override val renewal: Boolean,
        val tool: String, val summary: String?, val state: String, val diff: List<DiffLine>, val diffNote: String?,
        val sessionLabel: String?,
    ) : Row {
        val pending get() = state == "Pending"
    }
    data class QuestionRow(
        override val id: Int, override val renewal: Boolean,
        val state: String, val outcome: String?, val relay: Boolean, val questions: List<Question>,
    ) : Row {
        val pending get() = state == "Pending"
    }
    data class Card(
        override val id: Int, override val renewal: Boolean,
        val kind: String?, val title: String?, val text: String?, val outcome: String?, val actions: List<CardAction>,
    ) : Row
    data class Unknown(override val id: Int, override val renewal: Boolean, val k: String?, val type: String?) : Row

    companion object {
        fun parse(o: JsonObject): Row {
            val id = o.int("id") ?: 0
            val rn = o.bool("renewal")
            return when (o.str("k")) {
                "user" -> User(id, rn, o.str("text") ?: "", o.strs("files"))
                "text" -> Text(id, rn, o.str("text") ?: "", o.bool("streaming"))
                "thinking" -> Thinking(id, rn, o.str("text") ?: "", o.bool("streaming"))
                "tool" -> Tool(
                    id, rn, o.str("verb") ?: "", o.str("subject"), o.str("detail"), o.str("command"), o.str("outcome"),
                    o.str("tokens"), o.bool("big"), o.str("result"), o.bool("error"), o.bool("interrupted"), o.bool("running"),
                )
                "group" -> Group(
                    id, rn, o.str("title") ?: "", o.str("aside"), o.str("tokens"), o.bool("big"), o.str("state"),
                    o.bool("running"), o.bool("failed"), o.objs("children").map(::parse),
                )
                "segment" -> Segment(id, rn, o.str("header"), o.objs("children").map(::parse))
                "note" -> Note(id, rn, o.str("kind") ?: "", o.str("text") ?: "", o.str("detail"))
                "turn" -> Turn(id, rn, o.str("summary") ?: "", o.bool("error"), o.str("detail"))
                "permission" -> Permission(
                    id, rn, o.str("tool") ?: "", o.str("summary"), o.str("state") ?: "Pending",
                    o.arr("diff").mapNotNull { l ->
                        (l as? JsonArray)?.takeIf { it.size >= 2 }?.let {
                            DiffLine((it[0] as? JsonPrimitive)?.content ?: "", (it[1] as? JsonPrimitive)?.content ?: "")
                        }
                    },
                    o.str("diffNote"), o.str("sessionLabel"),
                )
                "question" -> QuestionRow(
                    id, rn, o.str("state") ?: "Pending", o.str("outcome"), o.bool("relay"),
                    o.objs("questions").map { q ->
                        Question(
                            q.str("text") ?: "", q.str("header"), q.bool("multi"),
                            q.objs("options").map { Option(it.str("label") ?: "", it.str("description"), it.bool("recommended")) },
                        )
                    },
                )
                "card" -> Card(
                    id, rn, o.str("kind"), o.str("title"), o.str("text"), o.str("outcome"),
                    o.objs("actions").map { CardAction(it.str("label") ?: "", it.str("key") ?: "", it.bool("primary")) },
                )
                else -> Unknown(id, rn, o.str("k"), o.str("type"))
            }
        }
    }
}

// ---- tabs, sidebar, attention, projects ------------------------------------------------------

data class TabInfo(
    val id: Int, val title: String, val project: String?, val color: String?, val state: String,
    val status: String?, val waiting: Boolean, val ready: Boolean,
    /** The tool call a working tab is on ("Read Store.kt"); null while it thinks, writes or idles. */
    val step: String? = null,
    /** Session id (read marks key on it), last state change (ISO UTC), the latest reply's first line, title set by hand. */
    val sid: String? = null, val last: String? = null, val snippet: String? = null, val pinned: Boolean = false,
    /** A past session opened from History: no claude behind it, so no composer. */
    val readOnly: Boolean = false,
    /** The manager tab: left out of Sessions, its figures ride on the Manager nav item ([ManagerInfo]). */
    val manager: Boolean = false,
) {
    val working get() = state == "working"
}

/** The widget figures of a sidebar session row (the useful subset; the rest stays in [raw]). */
data class SideFigures(
    val ctx: String?, val spend: String?, val model: String?, val effort: String?, val cold: Boolean,
    val spendFill: Double?, val raw: JsonObject,
    /** CSS colours the PC paints ctx / spend / effort with (its own thresholds), the cache clock ("43m") and its colour. */
    val ctxColor: String? = null, val spendColor: String? = null, val effortColor: String? = null,
    val clock: String? = null, val clockColor: String? = null, val parked: Boolean = false,
)

/** A board task under a project group: a queued one (plan_review | ready | blocked) or one finished today (completed). */
data class TaskBrief(val id: String, val title: String, val state: String)

sealed interface SideRow {
    /** [queued] the project's queued board tasks, [done] today's finished ones (the PC's organogram rows, now in the list). */
    data class Header(val name: String, val color: String?, val count: Int, val folded: Boolean, val state: String?,
        val queued: List<TaskBrief> = emptyList(), val done: List<TaskBrief> = emptyList()) : SideRow
    data class Session(
        val tab: Int?, val name: String, val project: String?, val color: String?, val state: String?, val depth: Int,
        val here: Boolean, val row: SideFigures?,
        /** A master session; a delegate's state ("running", "reported", …); null for neither. */
        val master: Boolean = false, val delegate: String? = null,
        /** The manager's words for a worker tab (tabs.json): "task · status · doing", and what it needs from the user. */
        val task: String? = null, val needs: String? = null,
        /** tab_health.py's state via tabs.json (warm | cold | cold (small) | blocked | cold+blocked | gone), its chip label
         *  ("warm 42m", "?" when over an hour old), and [exit] = cold+blocked: it never acts on a message, the user closes it. */
        val health: String? = null, val healthLabel: String? = null, val exit: Boolean = false,
    ) : SideRow

    companion object {
        fun parse(o: JsonObject): SideRow =
            if (o.bool("h")) Header(o.str("name") ?: "", o.str("color"), o.int("count") ?: 0, o.bool("folded"), o.str("state"),
                o.objs("queued").map(::brief), o.objs("done").map(::brief))
            else Session(
                o.int("tab"), o.str("name") ?: "", o.str("project"), o.str("color"), o.str("state"), o.int("depth") ?: 0,
                o.bool("here"),
                o.obj("row")?.let {
                    SideFigures(it.str("ctx"), it.str("spend"), it.str("model"), it.str("effort"), it.bool("cold"), it.dbl("spendFill"), it,
                        it.str("ctxC"), it.str("spendC"), it.str("effortC"), it.str("clock"), it.str("clockC"), it.bool("parked"))
                },
                o.bool("master"), o.str("delegate"), o.str("task"), o.str("needs"),
                o.str("health"), o.str("healthLabel"), o.bool("exit"),
            )

        private fun brief(o: JsonObject) = TaskBrief(o.str("id") ?: "", o.str("title") ?: "", o.str("state") ?: "")
    }
}

/** A pending permission or question from any tab, answered by [aid] without opening that tab. */
/** One limit window of a plan account: [fill] 0-1, CSS [color], "42%", resets in "3h37m". */
data class Gauge(val fill: Double, val color: String?, val pct: String, val resetsIn: String)

/** A plan account as the PC's sidebar header shows it, active first. */
data class Account(val active: Boolean, val n: String, val email: String?, val five: Gauge, val seven: Gauge) {
    companion object {
        private fun g(o: JsonObject?) = Gauge(o?.dbl("fill") ?: 0.0, o?.str("color"), o?.str("pct") ?: "-", o?.str("in") ?: "")
        fun parse(o: JsonObject) = Account(o.bool("active"), o.str("n") ?: "-", o.str("email"), g(o.obj("five")), g(o.obj("seven")))
    }
}

data class Pending(val aid: Int, val tab: Int?, val title: String?, val project: String?, val color: String?, val row: Row)

data class AppBuild(val code: Int, val name: String?, val size: Long?)

data class ProjectItem(val path: String, val name: String, val used: String?)

/** One History row: a past session transcript on the PC (TokenChat.Core PastSession). [open]: a PC tab holds it now. */
data class PastItem(
    val sid: String, val title: String, val project: String, val cwd: String?, val `when`: String?,
    val cycles: Int, val cost: Double, val tokenChat: Boolean, val open: Boolean,
) {
    fun matches(q: String): Boolean = q.isBlank() || title.contains(q, true) || project.contains(q, true) || sid.startsWith(q.trim(), true)
}

/** The manager tab's figures for the Manager nav item: [state] working | idle | waiting | exited, [needs] = it waits
 *  on the user, [ctx] context in k (0 unknown), [cache] cache minutes left (-1 unknown). */
data class ManagerInfo(val tab: Int?, val state: String, val needs: Boolean, val ctx: Int, val cache: Int) {
    /** "84k · 42m", "" with neither (the desktop's ManagerTab.Badge). */
    val badge: String get() = if (ctx <= 0 && cache < 0) "" else "${if (ctx > 0) "${ctx}k" else "?"} · ${if (cache >= 0) "${cache}m" else "?"}"
}

/** One row of the task table above the organogram (TokenChat.Core BoardTask): [state] plan_review | in_progress | ready
 *  | blocked | completed (today only), [age] since it was updated ("12m"), [needs] what the user has to do ("" none). */
data class BoardRow(
    val id: String, val project: String, val title: String, val state: String, val owner: String, val age: String,
    val blockedBy: String, val needs: String,
    /** The caret's sections (each cut at 4k by the PC); "" from an older PC, which then shows no caret. */
    val brief: String = "", val plan: String = "", val summary: String = "",
)

/** One organogram card (TokenChat.Core OrgNode): kind manager | project | session | parked | more | comment | task.
 *  [read] counts the comments the manager has read; [expanded] = those are shown as comment children.
 *  [queued] = a session card whose queued board tasks are shown as task children; [state] = a task's board state
 *  (ready | blocked | plan_review), null on its "n more" / "nothing queued" row. */
data class OrgNode(
    val key: String, val kind: String, val title: String, val sub: String, val status: String, val accent: String,
    val dim: Boolean, val depth: Int, val canComment: Boolean, val read: Int, val expanded: Boolean, val waits: Boolean,
    val tab: Int?, val at: String?, val text: String?, val children: List<OrgNode>,
    val state: String? = null, val queued: Boolean = false,
) {
    companion object {
        fun parse(o: JsonObject): OrgNode = OrgNode(
            o.str("key") ?: "", o.str("kind") ?: "", o.str("title") ?: "", o.str("sub") ?: "", o.str("status") ?: "idle",
            o.str("accent") ?: "none", o.bool("dim"), o.int("depth") ?: 0, o.bool("canComment"), o.int("read") ?: 0,
            o.bool("expanded"), o.bool("waits"), o.int("tab"), o.str("at"), o.str("text"), o.objs("children").map(::parse),
            o.str("state"), o.bool("queued"),
        )
    }
}

// ---- server messages -------------------------------------------------------------------------

sealed interface Msg {
    /** [app] the APK the PC serves at /app.apk (its versionCode/versionName), null when it has none. */
    data class Hello(val name: String, val version: String?, val hosts: List<String>, val app: AppBuild? = null) : Msg
    data class Tabs(val side: List<SideRow>, val tabs: List<TabInfo>, val usage: List<Account> = emptyList(),
        val manager: ManagerInfo? = null) : Msg
    data class Snapshot(val tab: Int?, val items: List<Row>) : Msg
    /** [items] changed top-level rows (whole, children included); [order] the full top-level id order, when it moved. */
    data class Patch(val items: List<Row>, val order: List<Int>?) : Msg
    data class Attention(val pending: List<Pending>) : Msg
    data class TurnDone(val tab: Int?, val title: String?, val project: String?, val snippet: String?, val error: Boolean) : Msg
    data class Projects(val model: String?, val effort: String?, val items: List<ProjectItem>) : Msg
    data class Opened(val tab: Int) : Msg
    /** The answer to [Ops.history]: newest first, at most what the PC sends of [total]. */
    data class History(val total: Int, val items: List<PastItem>) : Msg
    data class Org(val header: String, val manager: OrgNode?, val projects: List<OrgNode>, val tasks: List<BoardRow> = emptyList()) : Msg
    data class Commented(val key: String, val ok: Boolean, val error: String?) : Msg
    data class Error(val text: String, val aid: Int?) : Msg
    /** The answer to [Ops.swap]: [error] null when the PC switched to account [n]. */
    /** [auto]: the PC switched by itself at its 5h threshold; [detail] says what it cost the open windows. */
    data class Swapped(val n: String, val error: String?, val auto: Boolean = false, val detail: String? = null) : Msg
    data class Unknown(val type: String?, val raw: JsonObject) : Msg

    companion object {
        fun parse(text: String): Msg? {
            val el = runCatching { ProtocolJson.parseToJsonElement(text) }.getOrNull() as? JsonObject ?: return null
            return parse(el)
        }

        fun parse(o: JsonObject): Msg = when (o.str("type")) {
            "hello" -> Hello(o.str("name") ?: "", o.str("version"), o.strs("hosts"),
                o.obj("app")?.let { a -> a.int("code")?.let { AppBuild(it, a.str("name"), a.dbl("size")?.toLong()) } })
            "tabs" -> Tabs(
                o.objs("side").map(SideRow::parse),
                o.objs("tabs").map {
                    TabInfo(
                        it.int("id") ?: 0, it.str("title") ?: "", it.str("project"), it.str("color"),
                        it.str("state") ?: "idle", it.str("status"), it.bool("waiting"), it.bool("ready"),
                        it.str("step"), it.str("sid"), it.str("last"), it.str("snippet"), it.bool("pinned"),
                        it.bool("readOnly"), it.bool("manager"),
                    )
                },
                o.objs("usage").map(Account::parse),
                o.obj("managerInfo")?.let { ManagerInfo(it.int("tab"), it.str("state") ?: "idle", it.bool("needs"), it.int("ctx") ?: 0, it.int("cache") ?: -1) },
            )
            "snapshot" -> Snapshot(o.int("tab"), o.objs("items").map(Row::parse))
            "patch" -> Patch(
                o.objs("items").map(Row::parse),
                (o["order"] as? JsonArray)?.mapNotNull { (it as? JsonPrimitive)?.intOrNull },
            )
            "attention" -> Attention(
                o.objs("pending").mapNotNull { p ->
                    p.int("aid")?.let { aid -> Pending(aid, p.int("tab"), p.str("title"), p.str("project"), p.str("color"), Row.parse(p)) }
                },
            )
            "turn" -> TurnDone(o.int("tab"), o.str("title"), o.str("project"), o.str("snippet"), o.bool("error"))
            "projects" -> Projects(
                o.str("model"), o.str("effort"),
                o.objs("items").map { ProjectItem(it.str("path") ?: "", it.str("name") ?: "", it.str("used")) },
            )
            "opened" -> o.int("tab")?.let { Opened(it) } ?: Unknown("opened", o)
            "history" -> o.objs("items").map {
                PastItem(it.str("sid") ?: "", it.str("title") ?: "", it.str("project") ?: "", it.str("cwd"), it.str("when"),
                    it.int("cycles") ?: 0, it.dbl("cost") ?: 0.0, it.bool("tokenchat"), it.bool("open"))
            }.let { History(o.int("total") ?: it.size, it) }
            "org" -> Org(o.str("header") ?: "", o.obj("manager")?.let(OrgNode::parse), o.objs("projects").map(OrgNode::parse),
                o.objs("tasks").map {
                    BoardRow(it.str("id") ?: "", it.str("project") ?: "", it.str("title") ?: "", it.str("state") ?: "", it.str("owner") ?: "",
                        it.str("age") ?: "", it.str("blockedBy") ?: "", it.str("needs") ?: "",
                        it.str("brief") ?: "", it.str("plan") ?: "", it.str("summary") ?: "")
                })
            "commented" -> Commented(o.str("key") ?: "", o.bool("ok"), o.str("error"))
            "error" -> Error(o.str("text") ?: "", o.int("aid"))
            "swapped" -> Swapped(o.str("n") ?: "", o.str("error"), o.bool("auto"), o.str("detail"))
            else -> Unknown(o.str("type"), o)
        }
    }
}

// ---- client ops ------------------------------------------------------------------------------

/** Where an op on a card lands: a row of the shown tab, or a pending item of the attention feed. */
sealed interface Target {
    data class InTab(val tab: Int, val id: Int) : Target
    data class ByAid(val aid: Int) : Target
}

object Ops {
    private fun op(name: String, tab: Int? = null, body: kotlinx.serialization.json.JsonObjectBuilder.() -> Unit = {}) =
        buildJsonObject { put("op", name); if (tab != null) put("tab", tab); body() }

    private fun kotlinx.serialization.json.JsonObjectBuilder.target(t: Target) = when (t) {
        is Target.InTab -> { put("tab", t.tab); put("id", t.id) }
        is Target.ByAid -> put("aid", t.aid)
    }

    fun select(tab: Int) = op("select", tab)
    fun send(tab: Int, text: String, files: List<Attachment> = emptyList()) = op("send", tab) {
        put("text", text)
        if (files.isNotEmpty()) put("files", kotlinx.serialization.json.JsonArray(files.map { f ->
            buildJsonObject { put("name", f.name); put("mime", f.mime); put("b64", f.b64) }
        }))
    }
    fun stop(tab: Int) = op("stop", tab)
    /** Names the PC tab by hand; Haiku stops retitling it. */
    fun rename(tab: Int, title: String) = op("rename", tab) { put("title", title) }
    /** Closes the PC tab, as its sidebar row's close button (the claude process ends). */
    fun close(tab: Int) = op("close", tab)

    /** [decision]: Allowed | AllowedForSession | Denied. */
    fun permission(t: Target, decision: String) = op("permission") { target(t); put("decision", decision) }

    /** [answers] keyed by question text, values the chosen labels joined by ", " (as the page sends them). */
    fun answer(t: Target, answers: Map<String, String>) = op("answer") {
        target(t)
        put("answers", JsonObject(answers.mapValues { JsonPrimitive(it.value) }))
    }

    fun decline(t: Target) = op("decline") { target(t) }
    fun card(t: Target, key: String) = op("card") { target(t); put("key", key) }
    fun projects() = op("projects")
    /** The PC's past sessions; an older TokenChat ignores it (no reply). */
    fun history() = op("history")
    /** Opens past session [sid] on the PC (its tab, else a read-only one); the server answers `opened`. */
    fun historyOpen(sid: String) = op("history-open") { put("sid", sid) }
    /** Show the organogram: the server sends it now and again whenever it changes, until [orgClose]. [expanded]: card
     *  keys whose read comments to list. */
    fun org(expanded: Set<String>) = op("org") { put("expanded", kotlinx.serialization.json.JsonArray(expanded.map { JsonPrimitive(it) })) }
    fun orgClose() = op("org-close")
    /** Shows or hides a session card's queued board tasks. */
    fun orgQueue(key: String) = op("org-queue") { put("key", key) }
    /** A comment on organogram card [key]: a note in the manager's inbox. */
    fun comment(key: String, text: String) = op("comment") { put("key", key); put("text", text) }
    /** Switch the PC to plan account [n] (one the usage list shows as not active). */
    fun swap(n: String) = op("swap") { put("n", n) }
    fun new(dir: String, prompt: String, model: String?, effort: String?) = op("new") {
        put("dir", dir); put("prompt", prompt)
        if (model != null) put("model", model)
        if (effort != null) put("effort", effort)
    }
}

fun JsonElement.compact(): String = ProtocolJson.encodeToString(JsonElement.serializer(), this)
