package dev.tokenchat.remote.data

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Fixtures follow the server's shapes (RemoteServer.cs, RemoteProjection.cs:112-164). */
class ProtocolTest {
    private inline fun <reified T : Msg> msg(json: String): T = Msg.parse(json) as T
    private fun row(json: String): Row = (msg<Msg.Snapshot>("""{"type":"snapshot","tab":1,"items":[$json]}""")).items.single()

    @Test fun hello() {
        val m = msg<Msg.Hello>("""{"type":"hello","name":"PC","version":"1.2.0.0","hosts":["http://100.70.1.2:8765/","http://192.168.0.5:8765/"]}""")
        assertEquals("PC", m.name)
        assertEquals(2, m.hosts.size)
        assertEquals(listOf("100.70.1.2:8765", "192.168.0.5:8765"), Hosts.order(m.hosts.reversed()))
    }

    @Test fun tabs() {
        val m = msg<Msg.Tabs>(
            """{"type":"tabs","side":[
                {"h":true,"name":"Game","color":"#FF8800","count":2,"folded":false,"state":"working"},
                {"tab":3,"here":true,"name":"fix","project":"Game","color":"#11223380","state":"waiting","depth":0,
                 "row":{"ctx":"42k","spend":"$0.31","model":"opus","effort":"high","cold":false,"spendFill":0.4,"spark":[[1,2,"#fff"]]}},
                {"tab":null,"name":"other window","depth":1}],
               "tabs":[{"id":3,"title":"fix","project":"Game","color":"#112233","state":"working","status":"Running","waiting":true,"ready":true}]}""",
        )
        val h = m.side[0] as SideRow.Header
        assertEquals(2, h.count)
        val s = m.side[1] as SideRow.Session
        assertEquals(3, s.tab); assertEquals("42k", s.row!!.ctx); assertEquals("$0.31", s.row.spend)
        assertNull((m.side[2] as SideRow.Session).tab)
        assertTrue(m.tabs.single().working); assertTrue(m.tabs.single().waiting)
    }

    @Test fun everyRowKind() {
        val u = row("""{"id":1,"k":"user","text":"hi","files":["a.png"]}""") as Row.User
        assertEquals(listOf("a.png"), u.files)
        assertTrue((row("""{"id":2,"k":"text","text":"**b**","streaming":true}""") as Row.Text).streaming)
        assertEquals("hmm", (row("""{"id":3,"k":"thinking","text":"hmm","streaming":false}""") as Row.Thinking).text)
        val t = row(
            """{"id":4,"k":"tool","verb":"Read","subject":"a.cs","detail":null,"command":"cat a.cs","outcome":"12 lines",
               "tokens":"1.2k","big":false,"result":"x","error":false,"interrupted":false,"running":false}""",
        ) as Row.Tool
        assertEquals("Read", t.verb); assertEquals("cat a.cs", t.command); assertNull(t.detail)
        val g = row(
            """{"id":5,"k":"group","title":"3 reads","aside":"2 ok","tokens":"3k","big":true,"state":"done","running":false,"failed":true,
               "children":[{"id":6,"k":"tool","verb":"Grep","running":true}]}""",
        ) as Row.Group
        assertTrue(g.failed); assertTrue((g.children.single() as Row.Tool).running)
        val seg = row("""{"id":7,"k":"segment","header":"Agent","children":[{"id":8,"k":"note","kind":"Info","text":"n"}]}""") as Row.Segment
        assertEquals("n", (seg.children.single() as Row.Note).text)
        assertEquals("Warning", (row("""{"id":9,"k":"note","kind":"Warning","text":"w","detail":"d"}""") as Row.Note).kind)
        assertTrue((row("""{"id":10,"k":"turn","summary":"done 12s","error":true,"detail":null}""") as Row.Turn).error)
        val p = row(
            """{"id":11,"k":"permission","tool":"Edit","summary":"a.cs","state":"Pending",
               "diff":[["Del","old"],["Add","new"]],"diffNote":null,"sessionLabel":"allow Edit for session"}""",
        ) as Row.Permission
        assertTrue(p.pending); assertEquals(DiffLine("Add", "new"), p.diff[1]); assertEquals("allow Edit for session", p.sessionLabel)
        val q = row(
            """{"id":12,"k":"question","state":"Pending","outcome":null,"relay":false,"questions":[
               {"text":"Which?","header":"Pick","multi":true,"options":[{"label":"A","description":"a","recommended":true},{"label":"B"}]}]}""",
        ) as Row.QuestionRow
        assertTrue(q.questions.single().multi); assertTrue(q.questions.single().options[0].recommended)
        assertFalse(q.questions.single().options[1].recommended)
        val c = row("""{"id":13,"k":"card","kind":"handoff","title":"T","text":"x","outcome":null,"actions":[{"label":"Go","key":"go","primary":true}]}""") as Row.Card
        assertEquals("go", c.actions.single().key)
        val un = row("""{"id":14,"k":"unknown","type":"FancyItem"}""") as Row.Unknown
        assertEquals("FancyItem", un.type)
        assertTrue(row("""{"id":15,"k":"text","text":"r","renewal":true}""").renewal)
    }

    @Test fun unknownKindAndTypeAreTolerated() {
        assertTrue(row("""{"id":1,"k":"hologram","beam":3}""") is Row.Unknown)
        assertTrue(Msg.parse("""{"type":"editor","root":"x"}""") is Msg.Unknown)
        assertTrue(Msg.parse("""{"no":"type"}""") is Msg.Unknown)
        assertNull(Msg.parse("not json"))
        assertNull(Msg.parse("[1,2]"))
        // wrong-typed fields fall back to defaults instead of throwing
        val t = row("""{"id":"x","k":"tool","verb":5,"big":"yes","children":7}""") as Row.Tool
        assertEquals(0, t.id); assertEquals("5", t.verb); assertFalse(t.big)
    }

    @Test fun patchSnapshotAttention() {
        val p = msg<Msg.Patch>("""{"type":"patch","items":[{"id":2,"k":"text","text":"x"}],"order":[1,2]}""")
        assertEquals(listOf(1, 2), p.order)
        assertNull(msg<Msg.Patch>("""{"type":"patch","items":[]}""").order)
        val a = msg<Msg.Attention>(
            """{"type":"attention","pending":[
               {"aid":7,"tab":3,"title":"fix","project":"Game","color":"#112233","k":"permission","tool":"Bash","summary":"ls","state":"Pending"},
               {"aid":8,"tab":3,"k":"question","state":"Pending","questions":[]},
               {"tab":3,"k":"question"}]}""",
        )
        assertEquals(2, a.pending.size)
        assertEquals(7, a.pending[0].aid); assertTrue(a.pending[0].row is Row.Permission)
        assertTrue(a.pending[1].row is Row.QuestionRow)
    }

    @Test fun oneShotMessages() {
        val t = msg<Msg.TurnDone>("""{"type":"turn","tab":3,"title":"fix","project":"Game","snippet":"Done.","error":false}""")
        assertEquals("Done.", t.snippet)
        val pr = msg<Msg.Projects>("""{"type":"projects","model":"opus","effort":"high","items":[{"path":"C:/g","name":"g","used":"2h"}]}""")
        assertEquals("C:/g", pr.items.single().path)
        assertEquals(9, msg<Msg.Opened>("""{"type":"opened","tab":9}""").tab)
        val e = msg<Msg.Error>("""{"type":"error","text":"already answered","aid":7}""")
        assertEquals(7, e.aid)
        assertNull(msg<Msg.Error>("""{"type":"error","text":"x"}""").aid)
    }

    @Test fun ops() {
        assertEquals("""{"op":"select","tab":3}""", Ops.select(3).compact())
        assertEquals("""{"op":"send","tab":3,"text":"hi"}""", Ops.send(3, "hi").compact())
        assertEquals("""{"op":"stop","tab":3}""", Ops.stop(3).compact())
        assertEquals("""{"op":"permission","tab":3,"id":11,"decision":"Allowed"}""", Ops.permission(Target.InTab(3, 11), "Allowed").compact())
        assertEquals("""{"op":"permission","aid":7,"decision":"Denied"}""", Ops.permission(Target.ByAid(7), "Denied").compact())
        assertEquals("""{"op":"answer","aid":8,"answers":{"Which?":"A, B"}}""", Ops.answer(Target.ByAid(8), mapOf("Which?" to "A, B")).compact())
        assertEquals("""{"op":"decline","tab":3,"id":12}""", Ops.decline(Target.InTab(3, 12)).compact())
        assertEquals("""{"op":"card","aid":9,"key":"go"}""", Ops.card(Target.ByAid(9), "go").compact())
        assertEquals("""{"op":"projects"}""", Ops.projects().compact())
        assertEquals("""{"op":"new","dir":"C:/g","prompt":"go","model":"opus","effort":"high"}""", Ops.new("C:/g", "go", "opus", "high").compact())
    }

    @Test fun pairPayload() {
        val p = PairPayload.parse("tokenchat://pair?n=HOME%20PC&c=123456&h=192.168.0.5:8765&h=100.70.1.2:8765")!!
        assertEquals("HOME PC", p.name); assertEquals("123456", p.code)
        assertEquals(listOf("100.70.1.2:8765", "192.168.0.5:8765"), p.hosts)
        assertNull(PairPayload.parse("tokenchat://pair?c=12345&h=x:1"))
        assertNull(PairPayload.parse("tokenchat://pair?c=123456"))
        assertNull(PairPayload.parse("https://evil/?c=123456&h=x:1"))
    }

    @Test fun hosts() {
        assertTrue(Hosts.isTailnet("100.64.0.1:8765")); assertTrue(Hosts.isTailnet("100.127.9.9"))
        assertFalse(Hosts.isTailnet("100.128.0.1")); assertFalse(Hosts.isTailnet("192.168.0.5:8765"))
        assertEquals(listOf("1.2.3.4:8765"), Hosts.order(listOf("http://1.2.3.4:8765/", "1.2.3.4:8765", " ")))
    }
    @Test fun org_and_comment_ops() {
        val m = msg<Msg.Org>("""{"type":"org","header":"day 1.2M / 3.5M","manager":{"key":"M","kind":"manager","title":"manager",
            "sub":"live","status":"idle","accent":"green","dim":false,"depth":0,"canComment":true,"read":2,"expanded":false,"waits":false,
            "tab":4,"at":null,"text":null,"children":[{"key":"C:a.md","kind":"comment","title":"do x","sub":"sent 12:00 · waiting for the manager",
            "status":"asking","accent":"none","dim":false,"depth":0,"canComment":false,"read":0,"expanded":false,"waits":false,"tab":null,
            "at":"12:00","text":"do x","children":[]}]},"projects":[]}""")
        assertEquals("day 1.2M / 3.5M", m.header)
        val mgr = m.manager!!
        assertEquals(4, mgr.tab); assertEquals(2, mgr.read); assertTrue(mgr.canComment)
        assertEquals("asking", mgr.children.single().status); assertNull(mgr.children.single().tab)
        val c = msg<Msg.Commented>("""{"type":"commented","key":"M","ok":false,"error":"that card is gone"}""")
        assertFalse(c.ok); assertEquals("that card is gone", c.error)
        assertEquals("""{"op":"comment","key":"S:1","text":"hi"}""", Ops.comment("S:1", "hi").compact())
        assertEquals("""{"op":"org","expanded":["M"]}""", Ops.org(setOf("M")).compact())
    }

    @Test fun history() {
        val h = msg<Msg.History>("""{"type":"history","total":812,"items":[{"sid":"abc12345-x","title":"Fix the radar","project":"Pancreas",
            "cwd":"C:/p","when":"2026-12-09T17:08:34.5961997Z","cycles":3,"cost":1.25,"tokenchat":true,"open":false},
            {"sid":"def","title":"untitled · def","project":"","cwd":null,"when":null,"cycles":0,"cost":0,"tokenchat":false,"open":true}]}""")
        assertEquals(812, h.total); assertEquals(2, h.items.size)
        val a = h.items[0]
        assertEquals(1.25, a.cost, 0.0); assertEquals(3, a.cycles); assertTrue(a.tokenChat); assertFalse(a.open)
        assertTrue(a.matches("radar")); assertTrue(a.matches("pancreas")); assertTrue(a.matches("ABC1")); assertFalse(a.matches("zzz"))
        assertTrue(h.items[1].open); assertNull(h.items[1].cwd)
        assertEquals("5m", RowText.ago(a.`when`, java.time.Instant.parse("2026-12-09T17:13:40Z").toEpochMilli()))
        assertEquals("""{"op":"history"}""", Ops.history().compact())
        assertEquals("""{"op":"history-open","sid":"abc"}""", Ops.historyOpen("abc").compact())
    }
}
