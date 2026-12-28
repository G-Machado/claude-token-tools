# Hands-free voice chat: design

Board task claude-token-tools-33, 2026-12-28. Design only; no code has been written. Tags: **verified**
(read in code or on an official page), **reported** (a third-party source), **assumed** (not checked;
each one says how to check it).

Contents: 1 what Claude does, 2 what we already have, 3 architecture, 4 state machine, 5 components,
6 spoken summary and cost, 7 privacy, 8 phone, 9 phases, 10 risks.

## Decided by the user (do not reopen)

- Both the PC TokenChat and the phone app, PC first.
- Voice goes to the **focused** tab.
- The reply: local TTS speaks a 1-2 sentence spoken summary. The full reply stays on screen.
- Barge-in: the user's speech stops the TTS immediately. The words **queue** as the next message once
  the turn ends. A running turn is never interrupted.

## 1. How Claude's own voice mode handles continuous talk

Sources: the help article [Use voice mode](https://support.claude.com/en/articles/11101966-use-voice-mode),
the changelog [Give Claude tasks in voice mode](https://claude.com/changelog/request-work-in-voice-mode),
and [Introducing Claude Duet](https://claude.com/resources/articles/claude-duet). All verified, read 2026-12-28.

- **Endpointing:** hands-free mode "listens continuously and responds to natural pauses", and is
  "designed to handle natural pauses without cutting you off". Push-to-talk is the alternative.
- **Barge-in:** "If Claude does interrupt you, simply start speaking again—Claude will stop and listen."
  This stops speech. The pages say nothing about cancelling work in progress.
- **Talking during a task:** you can "keep talking while it works", and "Claude tells you about the
  results during the conversation". The pages don't say whether speech during a task is queued.
- **Duet** takes "typing or voice in one ongoing thread" and notifies you "when the task is complete or
  needs your review". No separate voice mode is described, and nothing says Duet's voice queues.
- **Not stated anywhere:**
  - whether the spoken reply is the full text or a summary;
  - any visible listening indicator, or whether the mic is off between turns.
  - Voice mode stays on "until you click the 'Stop' button".
- **Not available in Claude Code:** dictation exists there, voice mode does not (help article, verified).
  A feature request asks for exactly this loop ([claude-code#50720](https://github.com/anthropics/claude-code/issues/50720), reported).

What we take from this: continuous listening that ends on a pause, speech that stops the TTS, and the
work carrying on while the user talks. Queueing and the spoken summary are **our** design. Nothing says
Claude does it that way.

## 2. What already exists

| piece | where | state |
|---|---|---|
| STT engine | voice-nav `voicenav/stt.py:39` faster-whisper, CPU int8 | verified. CPU on purpose: Unity holds the 8 GB RTX 4060 (voice-nav CLAUDE.md) |
| Silence gate | `engine.py:158` RMS gate. `stt.py:83` `vad_filter=False` ("it clipped trailing words") | verified |
| Silero VAD model | `.venv/.../faster_whisper/assets/silero_vad_v6.onnx`, `faster_whisper/vad.py:295 SileroVADModel` | verified present, no new dependency |
| Pipe server | voice-nav `voicenav/ipc.py` + `engine.py`/`__main__.py` edits, **uncommitted** on 5ff18c3 | verified (`git status`) |
| Pipe client | TokenChat `TokenChat.Core/VoiceLink.cs:19` states Off/Starting/Recording/Transcribing; events `Text`, `Partial` | verified |
| Message queue | `SessionTab.SendAsync` (`SessionTab.cs:303`) queues when `!AtCleanPoint`. It drains on `ResultEvent` (`:883`); `TakeQueued` joins queued texts with blank lines (`:433`) | verified. **Barge-in queueing needs no new code** |
| Turn end | `SessionTab.TurnEnded` (`:907`), fired on `ResultEvent` (`:894`) | verified |
| Phone link | Kestrel :8765, WebSocket (`RemoteServer.cs:81,83`), Tailscale; op `send` (`:391`) | verified |
| Phone dictation | `ChatScreen.kt:245-301`: the one-shot `RecognizerIntent` dialog, no TTS | verified |

## 3. Architecture (PC)

```
 mic ─► voice-nav --serve (Python)                         TokenChat (C#)
        Silero VAD endpointing ─► faster-whisper ──pipe──► VoiceLink ─► VoiceLoop (state machine)
        speech_start / final{text,lang,conf}                              │  target = focused tab
                                                                          ▼
                                                     SessionTab.SendAsync (queues if busy)
                                                                          │ TurnEnded + result text
                                                                          ▼
                                    SpokenSummary (Answer layer) ─► Speaker (WinRT TTS) ─► speakers
                                    speech_start while Speaking ──► Speaker.Stop()  (barge-in)
```

- **Listening stays in voice-nav.** That is decided in token-chat-voice: no STT port to C#, and the pipe
  stays private to the client that started it.
- **Speaking lives in TokenChat.** Stopping on barge-in is then a local call with no pipe round trip.
  WinRT `Windows.Media.SpeechSynthesis` and SAPI are both callable from C#.

## 4. State machine (one per TokenChat window; bound to a tab per utterance)

States: **Off** (the brief's "idle") · **Listening** · **Sending** · **Waiting** · **Speaking** · **Queued**.

| from | event | to | action |
|---|---|---|---|
| Off | user toggles voice on | Listening | start `--serve` in continuous mode |
| any | user toggles off / window locked / idle timeout | Off | stop TTS, send pipe `stop`, mic closed |
| Listening | `speech_start` | Listening | lock **target = focused tab now** (switching tabs mid-sentence doesn't misroute it) |
| Listening | `final` passes the guard (§10 R1) | Sending | show the text in the composer preview with a ~1.5 s cancel (Esc / "cancel") |
| Sending | grace expires | Waiting | `target.SendAsync(text)` |
| Sending | cancel | Listening | drop the text |
| Waiting | `final` | Queued | `target.SendAsync(text)`; it lands in `Queued` by itself |
| Waiting / Queued | target `TurnEnded` with no queue left | Speaking | `Speaker.Say(SpokenSummary(result), lang)` |
| Queued | target `TurnEnded` with a queue | Waiting | the tab drains the queue (`:883`); skip the summary of the turn that was talked over |
| Speaking | `speech_start` (barge-in) | Listening | `Speaker.Stop()` immediately. The next `final` follows the Listening rows |
| Speaking | TTS finished | Listening | none |
| Waiting | the target opens a card (AskUserQuestion / permission) | Speaking | say "Claude is asking: <question>". In P1 the answer stays on screen; in P2 by voice |

Notes:
- "Queued" is really "Waiting with a queue". It gets its own state so the chip can say "1 queued".
- Turn ends on **other** tabs are silent in P1. A chime is P2.
- `AtCleanPoint` is false while a card is open (`ClaudeSession.cs:53`), so speech during a card queues
  behind it. That is why the card row above speaks the question.

## 5. Components and files

voice-nav (`~/source/repos/voice-nav`):
- `voicenav/ipc.py`, `engine.py`, `__main__.py` — **commit the pending pipe work first** (P1.0).
- `voicenav/vad.py` (new) — streaming Silero over 512-sample chunks at 16 kHz. Onset ≥ 250 ms of speech
  emits `speech_start`. Hangover ~800 ms of silence ends the utterance. Keep the 0.5 s pre-roll plus
  ~300 ms post-roll, then hand the whole segment to Whisper with `vad_filter` still off. This keeps the
  trailing words: the earlier clipping came from Whisper's internal VAD trimming, which this doesn't use
  (assumed; check in P1.1 with the System.Speech wav harness).
- `engine.py` — a `continuous` mode beside push-to-talk. The final event carries `lang` and
  `avg_logprob`/`no_speech_prob` from faster-whisper for the guard.
- `stt.py` — return the segment stats above (assumed available on faster-whisper `Segment`; check with grep).

TokenChat (`windows/token-chat/src`):
- `TokenChat.Core/VoiceLink.cs` — new ops `listen{mode:"continuous"}`; new events `SpeechStart`, `Final(text, lang, conf)`.
- `TokenChat.Core/VoiceLoop.cs` (new) — the §4 table as pure code with no WPF, unit-testable with fake events.
- `TokenChat.Core/SpokenSummary.cs` (new) — §6.
- `TokenChat.Core/Speaker.cs` (new) — WinRT `SpeechSynthesizer` → `MediaPlayer`. It picks a voice by
  `lang` (pt-BR / en-US) and `Stop()` cuts within one buffer.
- `TokenChat.App/SessionView.xaml(.cs)` — the voice chip (state + "n queued") and the toggle; it reuses
  the existing mic button.
- `TokenChat.App/MainWindow.xaml.cs` — exposes the focused tab to VoiceLoop.

Phone (P3): `Core/Remote/RemoteProjection.cs` (adds `spoken` to the turn), `android/.../ui/ChatScreen.kt`,
and a new `VoiceLoop.kt`.

## 6. Spoken summary: source and token cost

| source | Claude tokens per turn | latency | quality |
|---|---|---|---|
| **a. Answer layer of the reply** (text before the first `**Done**`/`**Basis**`, markdown and `file:line` stripped, first 2 sentences) | **0** | ~0 | good: `~/.claude/CLAUDE.md` "Presenting results" already makes the first 1-3 lines the answer |
| b. Ollama llama3.1:8b, local | 0 | 0.5-2.3 s on GPU (voice-nav CLAUDE.md, verified 2026-09-17) | good, but it competes with Unity for the GPU (5.3 GB of 8 GB); on CPU it is several seconds (assumed) |
| c. Haiku via `claude -p`, like `Titler.cs:54` | ~1-3k in / ~60 out per turn, uncached (assumed; price from `~/.claude/pricing-reference.md`) | a few seconds of process start (assumed) | best for long replies with no Answer layer |
| d. Ask the main model for a spoken line | output at 5× in the main window, plus a prompt/prefix change | none extra | **rejected**: it spends the most expensive tokens and breaks the cache prefix |

**Recommendation: (a) by default.** It costs zero Claude tokens, which sits inside every budget row. When
(a) yields nothing (a reply with no prose), say "Done, n changes" from the Done list. Option (c) is a P2
setting, off by default.

**Voice changes the cost in other ways.** A spoken prompt costs the same as a typed one. The real voice
costs are:
- **false sends** (§10 R1): each one is a full turn reading the whole window;
- **fragmentation**: thinking aloud in pieces becomes several turns.

Queueing already merges what is said during a turn into **one** message (`TakeQueued`), so it saves money.

## 7. Privacy

- **Off at launch, always.** Voice turns on only by an explicit toggle (button or hotkey) and is never
  restored from settings.
- **The state is always visible:** the chip on the target tab shows listening, sending, waiting, speaking
  or queued. A red dot in the title bar while the mic is open covers voice when the tab is out of view.
- **Auto-off:** after 10 min without speech, on Windows session lock, and when the last tab closes.
- **No audio leaves the machine**, and audio is never written to disk. serve.log should log levels and
  timings but not transcripts (assumed: check what `__main__.py:86`'s log writes today).
- Pipe events go only to the client that started `--serve` (already decided).
- **On the phone:** on-device recognition only (§8), plus the Android mic indicator and a
  foreground-service notification while listening.

## 8. Phone

Today the phone reaches the PC by WebSocket to `:8765` over Tailscale. It sends `send` ops and dictates
through the system `RecognizerIntent` dialog: one-shot, with no TTS (verified, §2).

| option | for | against |
|---|---|---|
| **A. On-device `SpeechRecognizer` loop + Android `TextToSpeech`** | no audio crosses the network; low latency; works when the PC's CPU is busy | a recognizer session ends on silence, so the loop restarts it; pt-BR on-device needs the language pack (assumed: check `createOnDeviceSpeechRecognizer`, API 31+, on the user's phone) |
| B. Stream mic PCM over the WebSocket to voice-nav | one STT and one VAD for both devices | audio over the network, Whisper CPU shared with the PC, a new binary channel, Tailscale jitter |

**Recommendation: A.** The PC computes the spoken summary (§6a) and sends it as `spoken` in the turn
projection, so the phone only speaks it. The state machine is the same as §4, but the target is the
phone's selected tab. Mic use in the background needs a `microphone`-type foreground service (Android 14
rule, reported). The app already runs a foreground service (memory: android-remote-app).

## 9. Phased tasks (one deliverable each)

**P1: PC MVP (headset assumed)**
1. **P1.0** Commit voice-nav's pending pipe work (`ipc.py`, `engine.py`, `__main__.py`). It needs the
   user's go, and the real-mic test is still open from token-chat-voice.
2. **P1.1** voice-nav continuous mode: `vad.py` + `speech_start`/`final{lang,conf}`. Test it with
   synthesized pt/en wavs that have pauses: no clipped tail words, and an 800 ms pause ends the utterance.
3. **P1.2** `VoiceLoop.cs` + the VoiceLink changes + the chip. Voice sends to the focused tab and queues
   while busy. Unit tests run over the §4 table.
4. **P1.3** `SpokenSummary.cs` (option a) + `Speaker.cs` (WinRT), with barge-in stopping the TTS on
   `speech_start`.
5. **P1.4** The false-send guard: thresholds on length, `no_speech_prob` and `avg_logprob`, plus the
   1.5 s cancel grace.

**P2: polish**
1. Barge-in on laptop speakers without a headset: Windows communications-mode capture (system AEC) or
   WebRTC AEC in voice-nav (R2).
2. Piper or Kokoro as an optional voice, after a latency check on this machine (R4).
3. Answer cards by voice ("first option", "yes").
4. A chime for other tabs' turn ends.
5. Haiku summary (option c) as a setting.

**P3: phone**
1. `spoken` field in `RemoteProjection.cs`.
2. `VoiceLoop.kt` with on-device `SpeechRecognizer` + `TextToSpeech`, a toggle, and the foreground mic service.

## 10. Risks

- **R1 False sends cost a full turn.** Whisper hallucinates on near-silence (voice-nav notes), and
  coughs, TV or a second person can trigger it. Mitigations: VAD onset ≥ 250 ms, the RMS gate, segment
  confidence, a minimum of 2 words, and the cancel grace. Count false sends during P1 testing.
- **R2 Echo.** On speakers, the TTS reaches the mic. VAD then fires `speech_start` and the TTS stops
  itself; Whisper may also transcribe the TTS and send it. Muting the mic while speaking prevents this,
  but it **breaks the barge-in the user decided on**. So P1 assumes a headset, and P2 adds AEC. If AEC
  isn't possible, use a raised VAD threshold while Speaking (assumed workable, untested).
- **R3 STT latency.** `small` takes 3.6-3.9 s on CPU and `--lang auto` doubles the encoder (voice-nav
  CLAUDE.md, verified). `base` multilingual is faster but less accurate. The GPU is taken by Unity.
  Measure end-of-speech to text in P1.1, with a budget of about 2 s.
- **R4 TTS quality vs footprint.** WinRT/SAPI voices are robotic but zero-install; pt-BR Maria is
  present (voice-nav CLAUDE.md). Piper is lighter and faster than Kokoro on CPU (~1.7 s vs ~3.7 s to
  first speech, [Picovoice benchmark](https://picovoice.ai/docs/benchmark/tts/), reported, language
  unstated). Kokoro sounds better but would want the GPU. Kokoro pt-BR quality and the Piper pt_BR
  voices are unchecked (assumed).
- **R5 The wrong tab gets the prompt.** The target locks at `speech_start` and the chip names the target
  tab. A tab switch during Sending keeps the locked target.
- **R6 Language mixing.** The TTS voice follows the utterance's detected `lang`, but a pt question with
  an en reply reads English with a pt voice. Detect on the summary text instead (a P1.3 choice: per-text
  detection is a cheap heuristic on accented characters and stopwords, assumed good enough).
