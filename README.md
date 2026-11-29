# Android v2.8.43 — smoother experimental software lyrics

Software renderer now uses two alternating bounded bitmap surfaces per display slot (not an explicit GPU fence). Device total RAM >=2304 MiB selects up to 1920x1080 main raster (~15.8 MiB for two buffers), smaller devices retain 1280x720 (~7.0 MiB), compact 640x360 (~1.8 MiB). Uniform scale with exact 1:1 rendering where possible. Lightweight software scrolling may briefly use display refresh rate on higher-RAM devices when native drawing EWMA <=8ms and current system memory healthy; after three >12ms frames, block boost 2.5 seconds. Existing economy/protection caps take priority. Hardware and Stabilized unchanged. Logs backend, raster size, software cost, and boost state. Visual fidelity and actual CPU/memory tradeoff require Shield/ONN testing; no Windows changes.

---

# Android v2.8.42 — glyph-cache rendering experiments

New Lyric renderer choice: Hardware (unchanged/default), Stabilized (scale increments 1/64, integer-pixel translation, half-pixel shadow blur), Software (test) (original renderer draws into one reusable ARGB bitmap per display slot, capped at 1280x720 main and 640x360 compact, then composited on hardware canvas; ~3.5 and 0.9 MiB pixel storage respectively). Software mode does not also quantize transforms, allowing separate comparisons. Existing word effects, playback clocks, shader-free setting and guards retained. Backend and raster size logged; hardware fallback on bitmap allocation failure. Software may have lower sharpness, different glow appearance, higher CPU use or bitmap upload cost; unverified on devices. No Windows changes. Compare Software with normal lyric rendering and Black background after reboot.

---

# Android v2.8.41 — resource diagnostics

New Animation settings choice Diagnostic lyric rendering: Normal (default) or Shader-free. Shader-free forces Highlight Only while enabled and uses discrete solid alpha fills instead of native lyric gradients. The original user effect remains saved. Logs background setting, artwork identity/dimensions, renderer attach/detach, layout identity, bounded weakly tracked resource counts and observed bitmap bytes, native heap reserved/free size, and shader reuse. Weak reachability is not proof of leaks or comprehensive bitmap allocation accounting. Normal mode unchanged, no threshold or Windows changes. Optional native profiler availability check: `adb shell perfetto --query` (look for `android.heapprofd`); actual native profiling depends on device build support. Test with shader-free and Black after reboot, retain original settings for normal use.

---

# Android v2.8.40 — common lyric renderer memory mitigation

All effects including lightweight Enlargement/Underline resolve to Highlight Only whenever the memory guard is active; temporary recovery is still allowed under the existing v2.8.39 policy. Limit lightweight rendering to about 30 fps normally, 20 fps in Economy, and 15 fps under fallback. Cache up to 128 immutable lyric fill gradients per renderer with one-pixel sweep position quantization and exact opacity, recording hit/miss counts. Disable text glow shadows while protected. Retain two 2 MiB logs. No changes to memory thresholds, playback, layout, timing, artwork transitions or Windows. Shader reuse is an experimental mitigation, not a proven root-cause fix. First test Highlight Only from a fresh process.

---

# Android v2.8.39 — device-aware memory protection

Use fresh Android system memory samples (every 5 seconds while rendering, expire after 20 seconds). Higher-RAM profile requires at least 2304 MiB reported total RAM; relaxed +64 MiB allowance requires >=512 MiB available and twice Android's low-memory threshold, no low-memory flag. Unknown or lower-RAM devices retain +48 MiB and enter Economy at +24 MiB or 128 MiB instead of +32 MiB or 144 MiB. Unchanged 192 MiB emergency ceiling and rapid growth guard. One automatic recovery per process on roomy healthy devices after 60 continuous seconds below baseline +24 MiB and <=144 MiB, remains in Economy. A second trip or emergency/low-memory condition latches. No Windows or renderer changes. Experimental thresholds; actual device RAM classification and runtime safety must be verified.

---

# Android v2.8.38 — adaptive animation economy

Before existing protection trips, apply a latched lower-cost rendering level after two consecutive 5-second checkpoints at +32 MiB or 144 MiB native heap, once startup baseline is established. Keep 192 MiB absolute ceiling and +48 MiB sustained-growth fallback unchanged. Economy reduces rays, trail density, frame rate and Sparkles extra halo pass while retaining ignition core, word timing and both vocal lanes. Record render costs across styles and asynchronous process PSS, native/Dalvik PSS, reported graphics memory, and system available memory every 15 seconds when rendering. PSS and graphics accounting may be incomplete on some Android devices. No Windows changes. Test on Shield before ONN.

---

# Android v2.8.37 — startup-aware memory protection

Keep v2.8.36 rendering unchanged. Sample native heap every 500 ms while lyrics draw, log all styles and post-fallback every five seconds. Absolute 192 MiB native-heap ceiling and two consecutive 20 MiB/5s growth windows remain active during startup; establish fixed baseline after 90 seconds from last five checkpoints (median, minimum 96 MiB); trip for +48 MiB over baseline at three consecutive five-second checkpoints. No reset on track/effect switch. Protect advanced effects with latched Highlight Only fallback. These are conservative experimental policy choices, not proven device-wide safe memory limits; native heap counters exclude some graphics and other system allocations. Tests replay rounded Shield samples and exercise emergency ceiling, sustained growth and latch. Real Shield/ONN validation required. No Windows changes.

---

# Android v2.8.36 — shared animation resources and protection status

v2.8.35 Shield log showed native heap 92→139 MiB during Fireworks across two tracks, then 140 MiB after 11 seconds of Sparkles. Guard successfully kept Deezer playing. Share immutable particle textures and shaders across renderers, reuse separate main/compact raster surfaces across tracks, avoid gradient allocations for fully sung/unsung syllables, preserve active word gradient. Persistent protection status in animation settings, post-trip memory samples every five seconds while lyrics draw. Original 48 MiB / higher-heap 24 MiB safeguard unchanged, including latched fallback until process restart. Memory growth may include normal caches; exact remaining allocation source and sustained stability not yet established. No Windows changes.

---

# Android v2.8.35 — native particle memory stability test

Shield diagnostics showed Fireworks native heap growth from 143 MiB to 944 MiB in about 50 seconds, followed by Deezer process death. Replace particle hardware layers/primitive recording with two reusable 960×540 ARGB software surfaces (~3.96 MiB pixel storage per renderer). Preserve group opacity and the Sparkles core exception; composite once to the hardware canvas. Soap bubbles also use this raster. Particle sharpness may differ from full-resolution rendering. A process-wide guard samples native heap every 500 ms while advanced styles run and latches Highlight Only if growth reaches 48 MiB (or 24 MiB above baseline at 256 MiB total). Toast and log explain the fallback; force-stop/reopen Melisma to reset it, and reboot if the TV is still under pressure. It cannot guarantee reclamation or prevent all OOMs. No Windows changes. Verify with real Shield/ONN logs and uninterrupted playback; original exact native allocation site not yet proven.

---

# Android v2.8.34 — animation stability test

Auto starts at Balanced and lowers animation density and frame rate under measured drawing load, recovering slowly. High retains full counts with a frame cap. Reduce repeated target filtering, sorting, path draw overhead and per-burst palette allocations. Persist bounded asynchronous memory/CPU/render and media-session logs without song names. Preserve all effects, playback time, overlapping vocals, alpha rules and Windows. Diagnostic logs are local app-private files plus logcat. No confirmed root cause; real Shield/ONN test required. No audio engine changes.

---

# Android v2.8.33 — smouldering Sparkles core

Remove the two solid ignition discs. A small white-hot radial gradient feathers continuously to zero, with gently varying elliptical dimensions driven by playback time. Keep the existing compact halo and capped 50% streak layer. Fireworks, other effects, word timing and settings unchanged. Actual appearance and readability need device testing.

---

# Android v2.8.32 — brighter ignition and fireworks

Sparkles: a separate bounded halo layer gives at most 75% combined opacity; tiny white ignition dot (radius 8.5% of font height, further limited by word width) can reach 100%. Secondary vocals retain their reduced intensity. Fireworks: brighter ignition, stronger streaks, wider luminous trails and white particle tips within the existing 50% shared cap. Other effects and timing unchanged. Readability, visual quality and performance need real playback testing.

---

# Android v2.8.31 — concentrated Sparkles core

Nearly double the white ignition diameter, concentrate the bloom, add four sharp glint axes, and paint the pure-white center last. Sparkles only; existing 50% combined particle opacity and all other effects unchanged. Visual review required; transparency limits maximum displayed luminance.

---

# Android v2.8.30 — white-hot sparks

Sparkles uses a neutral white core and white-hot new particles, cooling to warm colors late in life. Fireworks have brighter points and curved two-segment trails. Smoke wisps are narrower and more turbulent; Outlined has a stronger contour. Warped and playback timing unchanged. Shared particle opacity cap remains 50%. Visual quality and device performance require testing.

---

# Android v2.8.29 — Warped, Smoke and Outlined

Three new styles. Warped uses a bounded slice transform of existing glyphs, Outlined draws progressive glyph contours, Smoke emits neutral textured wisps. Denser Sparkles and irregular Fireworks. Random first, saved names retained, 50% particle alpha and independent overlapping vocals. Actual glyph alignment and TV rendering performance require testing.

---

# Android v2.8.28 — Sparkles and Fireworks

Match Windows v0.6.43: warm moving sparkler ignition and detached multicolor fireworks with varied shapes and falling trails. Fixed emission times sampled from lyric playback; independent overlapping vocal owners, shared 50% group opacity, Random first and previous saved settings retained. Actual TV rendering/performance require testing.

---

# Android v2.8.27 — Random first and overlapping vocal refinements

Match Windows v0.6.42. Random first, saved enum names unchanged. Secondary effects 80% intensity and 78% size; electric/fire cores bounded to timed words, brighter embers/electrons and more cloud swirl. Explicit texture preparation and bounded local animation-startup.log in app-private files, plus logcat. Native remembered layout already includes the lyric document as a key. Real playback and first-launch testing required.

---

# Android v2.8.26 — independent overlapping vocal effects

Use the original renderer's per-line activity intervals instead of only the scroll focus index. Up to two vocal heads and independent trails, including backing-role lines. Secondary effects are smaller and subtler; all heads and trails are composited in one 50% layer. Preserve source timings, layout, smooth interludes and Random. Startup activation remains under investigation; device performance and real overlap testing required.

---

# Android v2.8.25 — shared highlight progress

Energy heads use the same timed unit state and progress as the lyric fill; prefer first unfinished highlighted unit on overlap and retain the last unit during a still-active line. Log selected/resolved effect and render/skip reason under MelismaAnimation, without per-frame logging. Refine cloud wisps, fire tongues, lightning and electron depth. Startup failure not reproduced, device testing required.

---

# Android v2.8.24 — active-line energy ownership

Match Windows v0.6.39. Leading effects only target the current line; residual particles use historical line ownership and fade on prior lines. No head on interlude. Read selected animation during drawing, rather than relying solely on SideEffect. Expanded longer-lived gas cloud, brighter fire core, denser atomic particles, stronger lightning. Startup root cause not proven; device visuals and performance need testing.

---

# Android v2.8.23 — Colorful gas cloud and textured particles

Match Windows v0.6.38. Ten fixed choices and Random last. New multicolor cloud uses cached 64px fractal-density textures and persistent word-following trails. Fire uses textured flame and brighter embers, atomic orbits use depth-dependent brightness and textured particles, electrical channels have sharper cores and a backward bias. Group alpha remains <=50%. Visual quality and ARM32 performance require device testing.

---

# Android v2.8.22 — persistent energy trails

Match Windows v0.6.37. Head follows word/syllable timing across its width; uniform scale for core, independent historical particles over 440ms, residual energy across row changes and gaps, expanded soft bounds and a single 127/255 group alpha. Random last without changing saved enum names. Actual visuals and ARM32 frame pacing need testing.

---

# Android v2.8.21 — continuous energy handoffs

Match Windows v0.6.36: playback-time overlay trajectory, stretch from previous to current word, hold through short gaps, crossfade at row wrap, fade longer gaps. Hierarchical branching lightning, more flame turbulence and orbital detail. Retain 50% maximum group opacity and normal lyric spacing. Actual visual quality and ARM32 performance require device testing.

---

# Android v2.8.20 — on-word translucent energy overlays

Restore the normal row layout; remove the dedicated lane patch from the active workflow. Composite all three enhanced energy effects directly on the active word in a bounded saveLayerAlpha at maximum 127/255 opacity. Stronger branching lightning, larger turbulent flame and luminous orbital particles. No lyric timing changes. Actual visual quality and ARM32/64 performance need testing.

---

# Android v2.8.18 — translucent cinematic energy effects

Fireball, Electricity and Atomic field now sit above actual glyph ascent with separate clearances. Cached radial-gradient light, translucent turbulent plume, thin lightning filaments and fading orbit streaks replace solid shapes. Preserve real playhead timing and other effects; visual quality and ARM32 frame pacing require device testing.

---

# Android v2.8.17 — Fireball, Electricity and Atomic field

Three native playhead-driven word effects, also in Random. Fireball travels between adjacent same-row word centers and tilts based on normalized movement speed, settling upright. Electricity uses localized cyan paths with continuous movement, no full-screen flashes. Atomic field is a stylized nucleus with rotating orbital paths and moving electrons. These are real-time vector approximations of the concept artwork, not baked images. Preserve all prior effects, timing and interludes. Test on ARM32/64 devices.

---

# Melisma Android v2.8.16 — smooth interlude centering

Gradually scroll from the dot row to the next vocal during the last two seconds of the instrumental gap, finishing 120 ms before the vocal timestamp. Preserve the three-dot cue, including final landing and fade. All seven effects remain available. Same motion curve as Windows. Test real verse transitions and device frame pacing; no lyric timing or audio modifications.

---

# Melisma Universal Android v2.8.15 — Soap bubbles and word-effect fixes

Settings → Lyrics display → Animation style → Soap bubbles. Translucent outlined bubbles rise from timed syllables, drift and fade over 1.8 seconds, maximum 18 per frame. Random includes bubbles. Alternative word fill and markers use the same reported playhead; Glow uses explicit translucent outlines rather than relying on shadow+shader support. Candidate fixes require affected-song and device verification. Existing centered Lyrics layout, original enlargement, audio and lyric sources unchanged.

---

# Melisma Universal v2.8.14 — centered Lyrics mode

Full Lyrics mode now centers each wrapped lyric row, its timed syllables, translations, romanization, interlude dots and credits on the full lyric viewport. All animation styles including Random use the same centered word geometry. Cinema, compact and popup layouts retain their prior alignment. No changes to playback, lyric lookup or timing. Test visually on phones and TVs, including wrapped lyrics, enlargement, ball markers and three-dot gaps.

---

# Melisma Universal v2.8.13 — visual lyric animation test

Settings → Lyrics display → Animation style adds Enlargement (existing default), Bouncing ball, Underline, Glow, Highlight only and Random. Random picks one moving effect per recording and excludes immediate repeats. Existing Calculate/Animate timing setting remains separate. Both phone and TV use the native lyric renderer; alternative effects follow timed syllables and preserve line-only behavior. Test remote focus, wrapping, timing, long notes, phone layout, and both ARM architectures. Keep prior builds; not yet visually verified.

---

# Melisma 32-bit / Android TV compatibility builds

## v2.8.12.1 — Android TV Cloud Sync focus hotfix

**[v2.8.12.1 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/45040623974)** — once the workflow succeeds, download artifact `melisma-universal-v2.8.12.1-test-v2.11.0`, then extract `melisma-universal-v2.8.12.1-TEST.apk`.

**Fix:** Opening Settings → Cloud sync on Android TV expanded the contents but pressing **Down** stayed on the heading. TV navigation already requires each section to register an explicit first-focus target. v2.8.12 introduced its own controls without registering that target. The fix connects **Firebase Project ID** to the section's D-pad Down focus route, then adds visible TV focus outlines and scroll-into-view to all five inputs and four action buttons. No other section or phone layout is changed.

**Remote test:** Open Settings → Cloud sync, press **Down** to focus Firebase Project ID. Verify subsequent D-pad navigation reaches Android App ID, API key, Save Firebase configuration, Account email, Account password, and Sign in / Sync now / Sign out, auto-scrolling to the selected field. Test Back from on-screen keyboard and leaving Settings. Do not publish your account password or API configuration screenshots with sensitive fields visible.

The existing v2.8.11 saved local corrections, Firebase sync implementation, album/background fades and experimental Amazon TV auto-next are preserved.

## v2.8.12 — Optional Firebase cloud sync of lyrics corrections

**[v2.8.12 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/45038481467)** — after the build succeeds, download **Artifacts → `melisma-universal-v2.8.12-test-v2.11.0`** and extract `melisma-universal-v2.8.12-TEST.apk`.

This experimental build adds a TV-friendly **Settings → Cloud sync** section for optional **Firebase Authentication + Cloud Firestore** synchronization. Local v2.8.11 source/timing corrections still work normally without an account or connectivity. Cloud only replicates each recording's selected lyrics provider, and its per-provider ±ms correction, including explicit reset/Automatic tombstones. Different songs/providers use different cloud documents. The Firebase Android SDK handles sign-in persistence, active remote updates, and offline write queues.

**No Firebase project, credentials or users are provided with the APK.** To activate cloud sync, create your own Firebase project, enable email/password Auth, install restrictive rules in [firebase/firestore.rules](firebase/firestore.rules), register the **`com.melisma.app.debug`** Android package, then enter the Firebase project ID, Android app ID, and Web API key in Melisma and sign in with the **same Firebase account on each TV**. Complete instructions: [Cloud sync setup and security](docs/cloud-sync.md).

**Notes:** Cloud connectivity and multi-device behavior remain to be tested against a real Firebase project. QR pairing is deferred until a secure pairing backend exists; v2.8.12 uses a one-time email/password sign-in on each device. Melisma's existing 3.4s cover fades, 1–10s background transitions, TV controls, 32-bit Amazon auto-next, and settings backup are unchanged. Upstream remains pinned to the tested **Melisma v2.11.0** code base.

## v2.8.11 — Remember lyric source and timing per song (local memory)

**[Melisma Universal v2.8.11 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/45023150441)** — from the successful workflow run, download artifact `melisma-universal-v2.8.11-test-v2.11.0` and extract `melisma-universal-v2.8.11-TEST.apk`.

**Repeat songs no longer need repeat adjustments (Android TV):**
- The **preferred lyrics provider was already saved per track** using Melisma's existing source-choice store; that behavior remains unchanged and takes priority over automatic source rankings when available.
- **±ms changes now auto-save** for the current track and **selected lyrics source**, including changes made from both the quick timing panel and the full Settings timing control.
- Switching to another provider with **L↻** loads that provider's previously saved timing; switching back restores the first provider's separate correction. The **Automatic** source mode has its own independent correction.
- When the same recording returns in a playlist, Melisma restores the saved source and timing automatically; restarting the app or TV does not erase them. The existing **Reset** button clears only that song/source's timing correction.
- Timing entries are stored in normal local SharedPreferences, and thus included in Melisma's **Settings backup/export and restore**. No cloud account or network service is used in v2.8.11; synchronization between devices is reserved for v2.8.12.
- Song identity follows Melisma's existing stable cache key (Spotify track ID when exposed; otherwise normalized title, artist, and duration bucket). Different recordings with different durations normally have separate corrections. Small metadata differences may still prevent a match; this avoids blindly applying a live recording's correction to a studio version.
- Changes to the TV timing feature do **not** affect the phone's existing global sync slider. **v2.8.7's** successful fixed **3.4s album cover** and adjustable background fades, v2.8.10 overlay toolbar, and experimental 32-bit Amazon Music 1-second Auto-Next remain unchanged.
- The build is pinned to the known working **Melisma v2.11.0** upstream foundation. Upstream v2.12.0 requires a separate compatibility review before the TV patch sequence can be upgraded.

**Test:** Choose a familiar track, adjust ±ms by +350, change source using L↻, make another correction, switch back, then leave and replay the first song. Restart Melisma and replay it again. The first provider should still have its +350ms adjustment. Reset that source to 0 and verify that other providers and other songs keep their corrections. Export Settings for a backup before testing an uninstall.

## v2.8.10 — Reclaim Android TV screen height: toolbar as overlay

**[Melisma Universal v2.8.10 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/42054650349)** — after the successful build, download artifact `melisma-universal-v2.8.10-test-v2.11.0`, then extract `melisma-universal-v2.8.10-TEST.apk`.

**Fix:** On TV with top controls selected, the v2.8.8 label fix increased the always-reserved toolbar height from 56dp to 94dp, causing the full-height Cinema cover and lyrics to be pushed down even after the controls auto-hid. v2.8.10 moves the TV top toolbar to a **floating overlay** and removes the permanent vertical gap. The lyric/cover canvas takes the entire screen and does not shift when the bar appears or hides. Buttons and their focus descriptions still appear temporarily at the top and can overlay the upper content while visible. The optional top-right clock keeps its existing 105dp clearance.

The bottom-toolbar position and all non-TV layouts are unchanged, as are the v2.8.7 fixed **3.4s cover** and adjustable **1–10s background** fades, v2.8.9 TV menu cleanup, source switching, and experimental 32-bit Amazon auto-next.

**Test:** In Cinema with Top toolbar and auto-hide on, let controls hide, then confirm the cover fills more height and lyric lines can use the upper screen without a blank band. Press Up to reopen toolbar, focus a button, check help text, then let it hide; the underlying cover/lyrics should not jump. Test Clock on/off as needed.

## v2.8.9 — First-pass TV-only toolbar and Settings cleanup

**[Melisma Universal v2.8.9 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/41940774555)** — after a successful build, download **Artifacts → `melisma-universal-v2.8.9-test-v2.11.0`**, extract `melisma-universal-v2.8.9-TEST.apk`.

As approved, **hide rather than delete** controls on Android TV (using the existing Leanback TV detection). On phones and other non-TV devices, all previous controls remain intact. Saved preferences and playback logic are unchanged.

- **TV top toolbar:** Hide **Popup lyrics** and **Select lines to copy**. Keep **Import lyrics file**, **Next Lyrics L↻**, **±ms**, View/Cinema, return-to-current-line, lookup, Settings, Exit, etc.
- **TV Settings sections hidden:** **Popup lyrics**, **Android Auto**.
- **TV Settings rows hidden:** **Compact mode** (split screen); **Highlight the line you hold** (touch); **Tap a line to jump there** (touch); **Hold the background still in the floating window**; **Copy all the lyrics** (clipboard).
- Keep **View**, **Background**, **Timing**, **Players to follow**, **Language**, **Where lyrics come from**, provider tokens, battery savings, storage/backup, About and Developer available on TV. Reorganizing Advanced settings is reserved for a separate, reviewed pass.
- Keep **v2.8.7's independently working 3.4s visible cover crossfade and user-adjustable 1–10s background transition**, v2.8.8 focus/caption fixes, and the **experimental 1s Amazon Music Auto-Next on 32-bit TVs**.

**Test:** Verify the two TV-only headings and touch-only controls are absent. Confirm Import lyrics and the other toolbar buttons remain, and the TV descriptions/background-navigation fixes still work. Check a track change to confirm the independent fades remain smooth.

## v2.8.8 — Visible TV toolbar descriptions and Background settings scroll fix

**[Melisma Universal v2.8.8 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/41929404089)** — after the successful build, download artifact `melisma-universal-v2.8.8-test-v2.11.0` and extract `melisma-universal-v2.8.8-TEST.apk`.

**TV remote fixes:**
- **Top toolbar labels:** The v2.8.6 button-focus descriptions were being obscured because the surrounding fixed TV bar still reserved just 56dp. That space is now **94dp**, leaving room for a one-line caption beneath the buttons. Moving focus onto ±ms, L↻, Settings, Exit, etc. updates the label. Blur events from the previous button cannot erase a label just set by the next button; the caption clears when focus leaves the toolbar.
- **Settings → View → Background:** Opening the Background group with the TV remote now directs focus to the first **Style** chip after the expansion begins. The existing TV focus auto-scroll brings that control into the visible viewport instead of leaving the new section's first controls above the screen, requiring Up key presses.
- No edits to the successful v2.8.7 independent **3.4-second physical cover crossfade** and the adjustable **1–10-second background transition** (e.g. 7.4s). The experimental 1-second Amazon Music Auto-Next on 32-bit TV, Next Lyrics, provider ordering and quick lyric timing remain intact.

**Test:** In Lyrics/Cinema view, move the TV remote highlight across several *top* toolbar buttons without pressing OK. Check that a short caption appears directly below the toolbar and follows focus. In Settings open View, navigate down to Background, press OK: the first Style choice should be selected and visible. Check the previously working cover/background transition timings on a song change.

## v2.8.7 — Independent cover/background fades and continuous Cinema artwork

**[Melisma Universal v2.8.7 test build (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/41925381738)** — once the workflow succeeds, download **Artifacts → `melisma-universal-v2.8.7-test-v2.11.0`**, then extract `melisma-universal-v2.8.7-TEST.apk`.

**Fixes after v2.8.6 testing:**
- **Background duration restored:** Full-screen **Cover Art background** crossfades now follow **Settings → Background Transition** (for example, your 7.4-second value), just like all other backgrounds. v2.8.6 unintentionally overrode this one style with 3.4 seconds.
- **Visible cover art is independent:** The large Cinema cover and compact Now Playing image continue to have a hard-coded **3.4-second** crossfade, regardless of the background setting.
- **No blank cover during song handoffs:** In Cinema view the media panel now stays composed while the next song's lyrics load, preserving the old artwork and its crossfade state. An initially available vetted cover is rendered immediately instead of fading up from a blank frame each time the panel is reconstructed.
- All prior TV descriptions, Next Lyrics shortcut, source ordering, vertical timing control, clock, and the opt-in experimental Amazon Music Auto-Next (1 second, **32-bit Android TV only**) remain intact.

**Important test:** Set the background slider to **7.4 seconds**, select **Cover Art** background, and play consecutive songs in Cinema view. The cover image should crossfade in ~**3.4s** while the background takes ~**7.4s**. The previous cover should not disappear during a brief lyrics loading indicator. Also test a non-Cinema view and note any remaining brief session loss at track handoff.

## v2.8.6 — TV toolbar focus descriptions and fixed 3.4-second cover-art transition

**[Melisma Universal v2.8.6 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/41921627132)** — after a successful build, under **Artifacts** download `melisma-universal-v2.8.6-test-v2.11.0` and extract `melisma-universal-v2.8.6-TEST.apk`.

- **Top toolbar on Android TV:** A short description appears in a dedicated row **underneath** the controls when the remote focuses an icon or chip (including **±ms**, **L↻**, Settings and Exit). Descriptions vanish when the toolbar focus leaves. A fixed caption height prevents the lyrics and controls from jumping while navigating between buttons. Non-TV layouts are unchanged.
- **Actual album cover images:** The large cover in Cinema and the small thumbnail in Lyrics/Now Playing now transition using a **fixed 3,400ms crossfade** instead of abruptly switching. The renderer holds the last good cover through transient null metadata and lets rapid artwork updates settle before fading.
- **Cover Art background style:** Its full-screen cover artwork crossfade is **fixed to 3.4 seconds**, separately from the adjustable Background Transition. Other background styles, including the Living/animated fields, retain their saved **1–10-second** transition setting.
- To reduce double-fetched artwork flashes, the panels reuse the same vetted cover the background already uses, rather than the raw media-session cover on every metadata update.
- Retains the **experimental 1-second Amazon Music Auto-Next on 32-bit TV only**, lyric-source cycling, remote reorder controls, vertical ±ms timing, clock, auto-hide and Exit from v2.8.5.

**TV testing:** Focus several top toolbar buttons with the D-pad and check the caption underneath without pressing OK. Let several Amazon/Deezer songs change in Cinema and Cover Art background modes; verify the visible covers fade over about **3.4 seconds** while sound and lyrics remain uninterrupted. Also check an animated background with a custom transition setting to confirm it remains adjustable.

## v2.8.5 — Next Lyrics on the TV remote, Amazon Auto-Next marked Experimental

**[Melisma Universal v2.8.5 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/41912088297)** — after the successful build, open **Artifacts**, download `melisma-universal-v2.8.5-test-v2.11.0` and extract `melisma-universal-v2.8.5-TEST.apk`.

**What's new**
- **Main toolbar → L↻** (next to **±ms**): select with the TV D-pad and press OK to try another enabled, configured lyrics provider for the **current song**. Known sources that returned **no lyrics** or **failed** are skipped. Untried sources are eligible. The selected provider is stored for that one track without changing the global provider order.
- The quick selector cycles available providers and **Automatic**; once Automatic is reached, the next press starts from the beginning of the provider list, even if the auto-selected source is in the middle. Melisma already announces which source supplied the lyrics when a source switch resolves.
- **Less blanking:** while an alternative source is being looked up, the previous lyrics remain displayed for that same song. Ordinary track changes still use their normal loading screen. The per-song timing offset resets to **0 ms** when the quick button switches sources, to make it easier to judge each source's original sync.
- **Settings → View:** **Amazon Music Auto-Next (Experimental)** now clearly warns that it may cause a Prime skip-limit message. It remains **Off by default**, appears only on **32-bit Android TV**, and retains the successful **1-second threshold**. No changes to source playback or artwork fades.
- Keeps v2.8.4's D-pad **Up / Down / Top** provider ordering buttons, vertical lyrics timing control, clock, Exit and autohide.

**TV test:** While a song is playing, focus **L↻** and press OK; note that the lyrics source changes but Amazon/Deezer music keeps playing. Press again to cycle, including Automatic. For tracks where no other providers have lyrics, the existing words should remain usable. Verify that the Auto-Next toggle says **Experimental** on the 32-bit Onn, and that the Nvidia Shield has no Auto-Next toggle.

## v2.8.4 — Remote lyric-source ordering and vertical TV timing

**[Melisma Universal v2.8.4 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/41903622363)** — after a successful build, under **Artifacts**, extract `melisma-universal-v2.8.4-TEST.apk` from `melisma-universal-v2.8.4-test-v2.11.0`.

**Android TV remote improvements:**
- **Settings → Where lyrics come from:** Each lyric source now has remote-focusable **↑**, **↓**, and **Top** buttons. Navigate using the D-pad and press **OK** to move that source upward, downward, or directly to the top; order saves immediately. Existing drag handle remains available for touch/pointer devices. Source priority breaks ties; Melisma still selects the best available lyric match when sources disagree.
- **Main toolbar → ±ms (Lyric timing):** The track-specific timing control is now **vertical**, with a centered 0ms position and a moving marker. When focused, press **Down** to make lyrics appear *earlier* (positive offset, +50ms per press); press **Up** to make them *later* (negative offset, −50ms per press). Press **Left** to focus Done, **Right** to focus the timing nudge buttons, or Back to close. The existing ±50 and Reset buttons remain.
- Existing **Amazon Music Auto-Next at 1.0 seconds** continues to be opt-in and restricted to **32-bit Android TV**; the 64-bit Shield is unaffected by that workaround. No changes were made to the artwork-fade code after a single reported abrupt change in 45 minutes of testing.

**On-device checks:** In Settings, select a provider's **Top** button using the TV remote and verify it moves to the first row. Open ±ms; check that **Down** increases the offset and **Up** decreases it while the visual thumb moves correspondingly, and that Done and Back still close the panel.

## v2.8.3 — Amazon Music Auto-Next at 1 second (32-bit Android TV only)

**[Melisma Universal v2.8.3 test APK — GitHub Actions](https://github.com/MixterVee/Melisma-32bit/actions/runs/41893721648)** — after the workflow completes successfully, scroll to **Artifacts**, download `melisma-universal-v2.8.3-test-v2.11.0`, and extract `melisma-universal-v2.8.3-TEST.apk`.

The v2.8.2 **500ms** experiment advanced several tracks on the Onn 4K Pro before eventually stopping. This test changes only the threshold to **1,000ms** before a song's reported end to improve the chance Amazon Music still exposes a working background media session.

- The existing opt-in toggle under **Settings → View → Amazon Music auto-next (32-bit TV test)** still starts **Off** by default; the label now says **1.0s**.
- Remains **32-bit Android TV OS only** — 64-bit Nvidia Shield is unaffected, even with a universal APK. No changes for other music apps.
- Retains previous one-command-per-track limit and 75ms polling, while skipping inactive media sessions, unsupported Next controls and tracks without reliable duration.
- All v2.8.2 clock, display, language, navigation and exit features remain unchanged.
- This is a test workaround, not a guaranteed solution; some songs with abrupt endings may lose up to their final second.

**Test:** Enable the toggle on your Onn 4K Pro, play an Amazon Music playlist with Melisma open, and let multiple songs advance. If it fails, report approximately how many tracks played successfully; that will help distinguish timing failure from media-session loss.

## v2.8.2 — Amazon Music 0.5-second auto-next experiment (32-bit Android TV only)

**[Melisma Universal v2.8.2 test build (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/41888026187)** — once the build completes successfully, open **Artifacts** and extract `melisma-universal-v2.8.2-TEST.apk` from `melisma-universal-v2.8.2-test-v2.11.0`.

This opt-in workaround is designed for the Onn 4K Pro and TCL 32-bit Android TV installations where Amazon Music plays one full song in the background and then stops.

- **Settings → View → Amazon Music auto-next (32-bit TV test)**: Off by default. Toggle it On to test automatic **Next** when Melisma detects **0.5 seconds remaining** in an actively playing Amazon Music song.
- Checks approximately every **75 milliseconds**, uses the existing media-session playback clock and Next transport, and sends **no more than one** command per song unless the track changes or playback is explicitly restarted from the beginning.
- **System-specific safety:** the feature and Settings switch require a 32-bit Android TV operating system (`SUPPORTED_64_BIT_ABIS` must be empty), not merely a 32-bit APK. **64-bit Nvidia Shield devices are unaffected**, even if this switch has previously been stored.
- Only recognizes Amazon Music media sessions, never Deezer, Spotify or Emby. Unknown-duration tracks, tracks shorter than 15 seconds, inactive sessions and sessions that cannot accept Next are skipped.
- **Known limitation:** skips up to the final half-second of each track. Actual delivery and timing depend on the source player's media session; this is an experiment, not a guaranteed fix.
- Preserves v2.8.1 transparent clock, main-toolbar Exit, saved language preferences and auto-hide, and all previous background transition patches.

**Suggested test:** On your 32-bit Onn, enable the switch, launch Amazon Music, switch to Melisma, and let several playlist tracks approach their end without pressing anything. Verify that each advances. On the Shield, this option will not appear.

## v2.8.1 — transparent clock, Exit on main toolbar, and language defaults Off

**[Melisma Universal v2.8.1 Android TV test APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41843691636)** — open **Artifacts** and download `melisma-universal-v2.8.1-test-v2.11.0`; extract `melisma-universal-v2.8.1-TEST.apk`.

- **Clock:** removed the black translucent rounded background. The time is now plain white text over the artwork, at the same top-right position and with the device's configured 12/24-hour format.
- **Exit:** moved the confirmed **Exit Melisma** action out of Settings and into the **main toolbar**, immediately after the Settings gear (look for the door-and-arrow icon; scroll toolbar horizontally if required). Confirmation still exits Melisma without stopping music in the source app.
- **Language defaults for new installs / previously unset preferences:** Romanization **Off**, Furigana **Off** (already its default), automatic Hokkien recognition **Off**, and lyric translation **Off** rather than Provider. Existing explicitly saved preferences are **not reset**; turn them off once under **Settings → Language** if they were saved as On.
- Preserves v2.8's optional five-second auto-hide, Android TV remote focus, v2.7.5 player-specific seeking and Open app wording, and the tested album-art transitions.

**Test on Shield/Onn:** enable Clock and Auto-hide in Settings → View, confirm the floating clock has no dark box, press Up/OK to reveal the toolbar, select the Exit icon and confirm that the music app keeps playing. For language defaults, check a clean-install profile; an existing profile uses previously saved values.

## v2.8 — optional clock, clean-screen mode, and Exit

**[Melisma Universal v2.8 Android TV test APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41832807911)** — under **Artifacts**, download `melisma-universal-v2.8-test-v2.11.0` and extract `melisma-universal-v2.8-TEST.apk`.

In **Settings → View** there are two new independently saved options (both default OFF):
- **Clock in top-right corner:** displays the device's local time in its configured 12/24-hour format. Remains visible when the controls are hidden.
- **Auto-hide all playback controls:** on Android TV, five seconds after the last remote interaction the top action row, Lyrics bottom play/seek/volume controls, and Cinema transport/seek/volume/**Open [music app]** button disappear. **Up**, **OK**, **Down**, or **Back** brings the controls back. Without this setting, the earlier TV toolbar behaviour is unchanged; background transitions remain as in v2.7.5.

To exit, open **Settings**, choose the **Exit** button beside the help icon, and confirm **Exit Melisma**. This stops following media sessions, asks Android to unbind the notification listener, and closes Melisma's task without stopping the source app's music.

**TV test suggestions:** Turn on both switches, let the remote sit idle and check that the clock stays visible while the UI disappears, then press OK/Up to reveal controls. Test both Lyrics and Cinema, and verify Exit returns to the Android TV home screen. Keep v2.7.5 available as a working fallback until the Shield test is successful.

## v2.7.5 — show which music app does not allow seeking

**[Melisma Universal v2.7.5 test APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41753135702)** — download the `melisma-universal-v2.7.5-test-v2.11.0` artifact under **Artifacts** and extract `melisma-universal-v2.7.5-TEST.apk`.

- When the active player does not advertise seeking, **Lyrics/NowBar** and **Cinema/MediaPanel** now identify it: `Seeking unavailable from Amazon Music`, `Seeking unavailable from Deezer`, etc., using the live Android media session's app label. If no label is supplied, the previous generic `music app` wording is retained.
- **Cinema bottom action:** the generic `Open player` now reads **`Open Amazon Music`**, **`Open Deezer`**, etc., using the same active source label; the generic text is retained only if no app label is available.
- Preserves the confirmed **v2.7.4 Cover Art fade**, the saved **1–10 s** background transition slider, Timing remote navigation, and all previous 32-/64-bit Android TV improvements.
- Seeking itself is unchanged: the app never attempts to seek when the active player's media session does not allow it.

## v2.7.4 — track-change handoff without a blank intermediary

**[Melisma Universal v2.7.4 test APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41750199229)** — download the `melisma-universal-v2.7.4-test-v2.11.0` artifact and extract `melisma-universal-v2.7.4-TEST.apk`.

This revision goes beyond v2.7.3: it holds the *approved last-visible background artwork* until incoming music artwork is ready, rather than passing through any raw/null/near-black media-session placeholder. It defers accepting a new cover while the **three-dot lyrics-loading screen** is active and lets a metadata transition settle for 600ms first, then uses the existing **1–10 s** Cover Art crossfade. If a song never has artwork, the usual unbranded fallback eventually takes over. Other backgrounds, Timing remote navigation, and saved player history fixes are left unchanged.

**Test:** Select **Cover Art**, **0 px Cover Blur**, **10 s Background transition**. On Deezer or Amazon Music change songs: the outgoing cover should remain visible *behind* the loading dots, then blend into the incoming art. A black interval would mean a separate rendering path is still clearing the image, and should be reported rather than assumed fixed.

## v2.7.3 — preserve outgoing artwork through lyrics lookup

**[Download Melisma Universal v2.7.3 test APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41748717724)** — select **Artifacts**, download `melisma-universal-v2.7.3-test-v2.11.0`, and extract `melisma-universal-v2.7.3-TEST.apk`.

- **Seamless art during track changes:** the previous album cover now stays visible while Melisma searches for the next track's lyrics (the three centered dots). The old **2.5 s artwork hold** could expire during this lookup and make a long fade blend from a fallback background instead. When the next artwork appears, the selected **1–10 s crossfade** can run directly from the outgoing cover into the next one.
- **Still handles genuinely missing album art:** if the new song has no cover after its lyric lookup finishes, Melisma falls back to its unbranded gradient after 2.5 seconds instead of holding the wrong cover forever.
- **Players to follow history:** replaced a NUL character, which is invalid in XML preferences, with a safe delimiter. Previously detected music-app names should now remain listed after restarting Melisma, not just while they have active sessions. Previously readable entries remain compatible.
- Preserves v2.7.2 Timing remote navigation and other previous fixes.

**Diagnostic:** To check the background handoff, use Amazon Music or Deezer with **Cover Art**, **0 px blur**, **10 s transition**. Change tracks and observe whether the old cover remains behind the loading dots until the new cover begins fading in. Three dots may still appear when lyrics are being retrieved; this patch concerns the artwork *behind* them.

## v2.7.2 — Shield Timing section D-pad navigation

**[Melisma Universal v2.7.2 test APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41745929327)** — download the `melisma-universal-v2.7.2-test-v2.11.0` artifact, then extract `melisma-universal-v2.7.2-TEST.apk`.

This update specifically repairs **Settings → Timing** on Android TV. The expanded section's **Down** target is now the built-in **−50 ms** clickable button, not the custom slider container that remained unreachable on the NVIDIA Shield. Press OK to subtract 50 ms, use Right to navigate to **Reset** and **+50**, and Down to reach subsequent timing controls. All v2.7.1 Amazon Music Cover Art crossfade, Players to follow and 1–10-second background duration changes remain intact.

The patch builds against Melisma v2.11.0; its D-pad behavior still needs on-device confirmation.

## v2.7.1 — Amazon Music Cover Art crossfade and Settings D-pad focus

**[Download Melisma Universal v2.7.1 test APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41744578566)** — select **Artifacts** and download `melisma-universal-v2.7.1-test-v2.11.0`; extract `melisma-universal-v2.7.1-TEST.apk`.

- **Cover Art / Artist Header:** Replaced the stateful manual fade with Compose's interruption-aware **Crossfade**. Previously, the incoming bitmap could be drawn at full opacity before the animated fade was reset. Now the entire artwork layer fades in/out over the chosen **Settings → Background → Background transition** duration (1–10 s); repeated Amazon Music artwork updates also go through the crossfade.
- **Settings → Timing:** The first **Sync offset** row is an explicit Android TV remote focus target, navigable from the section header via **Down**. While focused, **Left/Right** adjust timing by **50 ms** and **Up/Down** navigate to surrounding controls. Other sliders are unaffected.
- **Settings → Players to follow:** The first real player in the saved player list is now the section's focus target; **Down** can enter the section and move between players.
- Preserves all previous v2.7 and v2.6.x fixes, including saved **1–10 s** transition duration and 32-/64-bit support.

This is a debug build. Compilation checks cannot prove remote navigation or animation behaviour on a physical Shield, so please test there before considering this a stable baseline.

## v2.7 — adjustable 1–10 second background transitions

**[Universal Android TV v2.7 test APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41731567111)** — under **Artifacts**, download `melisma-universal-v2.7-test-v2.11.0` and extract `melisma-universal-v2.7-TEST.apk`.

Open **Settings → Background → Background transition** to adjust track-to-track fades in **0.2-second increments from 1.0 through 10.0 seconds**. The default remains **3.4 seconds** until changed, preserving v2.6.4 behaviour. The choice is saved locally and applied to **Color, Living, Living (Classic), Cover Art and Artist Header** backgrounds. Black backgrounds remain black. The slider is compatible with Android TV D-pad focus and the value persists across restarts. Cover Blur remains a separate setting.

Includes all v2.6.4 navigation, language, artwork fallback and Shield fade improvements. This is a debug test APK, which may require replacing a previous matching debug install.

## v2.6.4 — Android TV Language menu focus fix

**[Universal Android TV v2.6.4 test APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41714977532)** — under **Artifacts**, download `melisma-universal-v2.6.4-test-v2.11.0` and extract `melisma-universal-v2.6.4-TEST.apk`.

Restores remote **Down** navigation from the expanded **Settings → Language** header into the actual first setting, **Romanization (文A)**. The first-focus mapping still targeted the pre-v2.6.2 label ("Romanization"), so the header intercepted Down but could not transfer focus. The mapping now matches the visible setting, allowing access to the remaining language controls. Includes all v2.6.3 adjustments and prior improvements.

## v2.6.3 — precise Cover Blur D-pad adjustment

**[Universal Android TV v2.6.3 test build](https://github.com/MixterVee/Melisma-32bit/actions/runs/41713460013)** — under **Artifacts**, download `melisma-universal-v2.6.3-test-v2.11.0` and extract `melisma-universal-v2.6.3-TEST.apk`.

Fixes the **Settings → Background → Cover blur** slider on Android TV. The range is 0–67; fractional D-pad adjustments were truncated by `toInt()` and could decrease on Left but not increase on Right. The blur slider now exposes 67 exact increments and rounds to the nearest integer. **Left = −1** and **Right = +1** per D-pad press. All other slider sensitivities are unchanged. Includes the v2.6.2 language preferences and v2.6.1 Shield background transition improvements.

## v2.6.2 — persistent language preferences, improved Shield/Amazon Music fades

**[Download Android TV universal v2.6.2 test APK from GitHub Actions](https://github.com/MixterVee/Melisma-32bit/actions/runs/41712641196)**

Under **Artifacts**, download `melisma-universal-v2.6.2-test-v2.11.0` and unzip `melisma-universal-v2.6.2-TEST.apk`. Compatible with ARMv7 32-bit and ARM64 64-bit Android TV hardware.

- **Global language controls:** `文A` Romanization and the Translate toolbar icon have been removed. Find persistent **Romanization (文A)** and **Lyric translation (global)** in **Settings → Language**. Turning either **Off** persists across songs, services, and restarts on that device. No source auto-enables these settings when the track changes.
- **Shield artwork transitions (v2.6.1):** Still Cover Art / Artist Header styles crossfade artwork over 3.4 seconds instead of jumping, and the renderer holds the preceding cover through brief player artwork gaps instead of flashing a synthetic fallback.
- **Existing v2.6:** Smooth base-palette and animated background crossfades, first-position **±ms** button, and clearer D-pad focus on seek-disabled music apps.

This is a debug APK: a matching debug installation can update in place, but a different debug signature may require uninstalling the previous debug app first. Do not uninstall the official Melisma release to install a test APK.

## v2.6.1 — Shield / Amazon Music album-art transition fix

**[Universal v2.6.1 test APK (GitHub Actions)](https://github.com/MixterVee/Melisma-32bit/actions/runs/41712322268)**

Under **Artifacts** download `melisma-universal-v2.6.1-test-v2.11.0`, then unzip `melisma-universal-v2.6.1-TEST.apk`. This build retains the original 32-bit/64-bit ARM universal APK support and TV navigation/timing features.

Fixes over v2.6:
- **Still Cover Art / Artist Header** modes now blend the actual reduced artwork images over 3.4 seconds. Previously only their underlying base colour was animated, so the album cover itself could jump to the next song immediately.
- **Transient no-artwork gaps** in a media session (e.g. on a Shield when changing songs in Amazon Music) keep the outgoing artwork for 2.5 seconds before switching to the synthetic fallback. This avoids a distracting intermediate colour jump if album-art metadata arrives late. This is a preventive fix; the actual Amazon Music transition depends on the media session's metadata timing.
- Animated Kawarp and Living Classic retain their existing 3.4-second crossfades. v2.6 toolbar ±ms first position and seek focus fixes remain unchanged.

**TV validation:** With Amazon Music on Shield, skip between songs with sharply different album artwork colours and inspect the transition with both Animated and Cover Art backgrounds. This is a debug build and may require uninstalling the previous debug build if signatures differ.

## v2.6 — quick timing first, accessible Deezer seek state, calmer colour changes

**[Universal Android TV v2.6 build (download the artifact)](https://github.com/MixterVee/Melisma-32bit/actions/runs/41670720750)**

Under **Artifacts**, download `melisma-universal-v2.6-test-v2.11.0` and unzip `melisma-universal-v2.6-TEST.apk`. GitHub action checks both `armeabi-v7a` and `arm64-v8a`. This is a debug package `com.melisma.app.debug`; uninstall older debug builds before installing if signatures differ. The official release app (`com.melisma.app`) is separate.

Changes from v2.5.1:

1. The **±ms** TV-only button is now **the first top-toolbar button** (far left) and gets initial focus when the toolbar is shown, instead of Cinema. It opens the side timing panel while the lyrics remain visible; offset continues to reset on a different song and persist on replay of the same track.
2. Where the music app's media session does **not** advertise `ACTION_SEEK_TO`, the disabled seek slider is **focusable on TV** with a clear *Seeking unavailable from music app* message. It preserves remote Up/Down/Back escape and never attempts an unauthorized seek. This is intended to distinguish Deezer playback limitations from Melisma D-pad navigation issues; Spotify's working seek control is unchanged.
3. Animated colour-field transitions are extended from about 1 second to **3.4 seconds** with slower easing. The underlying base palette also blends smoothly rather than changing immediately. The first frame with no outgoing background still displays promptly.
4. All previous custom TV improvements are retained, including direct remote Down to playback when the toolbar is hidden, the Settings sheet drag-handle fix and all-section D-pad focus improvements.

**Testing requested:** On a TCL/Onn/Shield, compare Deezer and Spotify during music playback; move from Pause to the seek position; check the ±ms button is first and highlighted when the top toolbar is opened; change songs to assess gradual background colour transitions. Device-level behaviour remains unverified until tested using the actual remote.

## v2.5.1 — Down reaches playback without showing the toolbar

**[GitHub Actions test build v2.5.1](https://github.com/MixterVee/Melisma-32bit/actions/runs/41575060841)**

Under **Artifacts**, download **`melisma-universal-v2.5.1-test-v2.11.0`**. Unzip it to get **`melisma-universal-v2.5.1-TEST.apk`**.

Remote behaviour to verify on the Onn:
- From the main lyric display with the top toolbar hidden, press **Down** to focus **Play/Pause** directly.
- Do not unhide the toolbar when using that shortcut.
- Once inside the player, normal **Up/Down/Left/Right** navigation (seek, skip and Open Player) must remain usable.
- **Up** while focus is on the idle root reveals the toolbar, with the previously-added hold-to-adjust timing shortcut still available.
- Settings, welcome screens, quick timing panel and selection mode must keep their own navigation.

Source changes track whether the playback panel already owns remote focus, so Down is not stolen from the player controls. The debug APK still uses temporary GitHub-run signing and may require uninstalling the old `com.melisma.app.debug` test app before installing. **This erases the test package's settings, not the official Melisma app.** The universal package includes both `armeabi-v7a` and `arm64-v8a`; device-level navigation remains to be tested.

## v2.5 UNIVERSAL test build — Onn, TCL and Nvidia Shield

**[Successful v2.5 build with downloadable APK](https://github.com/MixterVee/Melisma-32bit/actions/runs/41563268067)**

At the bottom of the workflow run, download artifact **`melisma-universal-v2.5-test-v2.11.0`**; extract **`melisma-universal-v2.5-TEST.apk`** (approximately 43 MB ZIP).

This is a debug/test package `com.melisma.app.debug`, **not** an update to the upstream official Melisma app. GitHub debug signing differs between runs: uninstall the earlier custom *debug* package first; this deletes only that package's saved settings and notification access.

```powershell
adb -s 192.168.1.206:5555 uninstall com.melisma.app.debug
adb -s 192.168.1.206:5555 install "C:\\path\\to\\melisma-universal-v2.5-TEST.apk"
```

Built and checked with both `armeabi-v7a` and `arm64-v8a`, for Android TV hardware including Onn 4K Pro, Nvidia Shield and supported TCL devices.

### What's new in v2.5

- **±ms** in the top toolbar opens a small live lyrics-sync panel instead of a modal settings sheet. It has a slider, ±50ms nudges, Reset, Done and D-pad focus styling.
- The live adjustment uses a temporary **per-track offset** (identified by non-null track cacheKey), reset to zero on a *different* track. Seeking, pausing and replaying the same song leave it unchanged.
- On the lyrics screen, the timing panel occupies a left side lane instead of covering the lyrics. It can also be opened with a **700 ms long hold of Up while the main lyrics/root has focus and the toolbar is hidden**; a short Up press continues to reveal the toolbar.
- The existing Settings → Timing offset on Android TV edits that same temporary track offset rather than saving a global one. Other platforms preserve upstream settings behaviour.
- TV settings modal's grab handle is hidden and swipe-to-drag disabled, to prevent the sheet moving off screen on first remote navigation. Phone touch interaction is preserved.
- Retains v2.4 settings D-pad improvements, v2.2 seek-focus escape and artwork-independent animated backgrounds.

**Device test needed:** The build passes Kotlin compilation, APK-signature checks and both ABI checks, but GitHub Actions cannot validate every Onn or Shield remote-navigation path. Test opening the side panel, changing lyrics timing during playback, replaying the same song, changing to a different song, and navigating settings on the physical remote.

## v2.4 — Settings-wide D-pad navigation audit

**[Successful GitHub build # v2.4](https://github.com/MixterVee/Melisma-32bit/actions/runs/41558999365)**

Download the **`melisma-32bit-v2.4-test-v2.11.0`** artifact from the run's **Artifacts** section. Unzip it to get **`melisma-32bit-v2.4-TEST.apk`**.

This release extends the v2.3 Background Style navigation fix across Melisma's Settings screen:

- Group expanded settings sections and their choice rows for remote traversal.
- Explicitly route Down from most expanded section headers into their first control.
- Focus all choice-button groups (Layout, Style, Spotify Canvas, fonts, translations, etc.), not only Background.
- Give toggles, sliders, actions, text fields, drag handles and the Settings Help button visible focus styling.
- Move a settings slider's focus Up/Down rather than trapping it; Left/Right still adjust the value.
- Scroll commonly focused controls into view.
- Preserve the v2.2 Cinema playback and seek-slider escape fixes.

**Limitations:** Settings with changing/dynamic content, such as Players to follow, still rely on Compose's focus search. Passing CI proves the source compiles and is 32-bit compatible, but cannot prove every Onn/TCL remote navigation path. Please test with your actual remote before considering the settings fixed.

Install: GitHub debug signing changes each run, so uninstall the old custom `com.melisma.app.debug` test app before installing this one. This deletes only that test app's saved settings. Do not uninstall the official Melisma app.

```powershell
adb -s 192.168.1.206:5555 uninstall com.melisma.app.debug
adb -s 192.168.1.206:5555 install "C:\\path\\to\\melisma-32bit-v2.4-TEST.apk"
```

## v2.2 — Fix seek bar remote focus trap

**[GitHub Actions v2.2 build](https://github.com/MixterVee/Melisma-32bit/actions/runs/41556450078)**

Download the `melisma-32bit-v2.2-test-v2.11.0` artifact from the run's **Artifacts** section and extract `melisma-32bit-v2.2-TEST.apk`.

This corrects a new v2.1 bug where the cyan-highlighted seek slider could trap D-pad focus on the Onn 4K Pro. On the seek slider:

- **Left / Right** continues to seek.
- **Down** focuses Play/Pause.
- **Back** focuses Play/Pause without stopping music.
- **Up** shows the top toolbar and focuses its first actionable button (when controls are at the top; otherwise returns to Play/Pause).

The parent Back handler was adjusted not to steal keys from focused child controls. The app still needs **physical remote validation** for a complete fix; GitHub compilation and APK verification cannot test remote focus behaviour.

Because GitHub's **debug** signing key changes on each runner, uninstall the previous custom test package `com.melisma.app.debug` first. This clears the test app settings and notification access. It does not remove the official Melisma app.

```powershell
adb -s 192.168.1.206:5555 uninstall com.melisma.app.debug
adb -s 192.168.1.206:5555 install "C:\\path\\to\\melisma-32bit-v2.2-TEST.apk"
```

## v2.1 TV playback-control fix — 32-bit TEST APK

**[Successful GitHub build: download here](https://github.com/MixterVee/Melisma-32bit/actions/runs/41555096341)**

Scroll to **Artifacts** and download **`melisma-32bit-v2.1-test-v2.11.0`**. Extract the ZIP to get **`melisma-32bit-v2.1-TEST.apk`**.

**What changed:** In v2 the top-menu auto-hide could steal focus from the player's transport buttons, and the global Up handler could intercept navigation. v2.1 avoids stealing playback focus, lets Down from a focused top toolbar move to the player, adds cyan focus borders to the playback/seek/Open Player controls in Cinema and Lyrics views, and lets Back reveal the hidden top toolbar.

**Onn installation:** GitHub Actions signs each debug APK using a new debug keystore. Uninstall the old `com.melisma.app.debug` first (this deletes only the custom test app's settings), then install the extracted new APK. Never uninstall the official `com.melisma.app` by mistake.

```powershell
adb -s 192.168.1.206:5555 uninstall com.melisma.app.debug
adb -s 192.168.1.206:5555 install "C:\\path\\to\\melisma-32bit-v2.1-TEST.apk"
```

**Test on real Onn remote before marking fixed:** focus after five seconds, Down from top menu to Play, Left/Right between Previous/Pause/Next, Up to seek, Down to Open Player, and Back to show top menu. Confirm that Emby casting and song-to-song lyrics stay uninterrupted. Compilation succeeds, but device navigation still needs confirmation.

## v2 TV test build (Melisma v2.11.0)

**[Successful GitHub build #3](https://github.com/MixterVee/Melisma-32bit/actions/runs/41552335012)**

Download the `melisma-32bit-v2-test-v2.11.0` artifact from the bottom of the run page, extract it, and install `melisma-32bit-v2-TEST.apk`.

Changes applied reproducibly by `scripts/patch_tv_ui.py` to the pinned upstream version:

- Artwork-free animated background and brighter colours.
- Cyan D-pad focus indicator on the top-toolbar chips.
- TV focus-outline support on common settings rows.
- Top toolbar fades after five idle seconds and can be restored by pressing **Up**.

**Test build only:** GitHub runners use a new debug signing key for each run. The v1 test APK (`com.melisma.app.debug`) may need to be **uninstalled** before installing v2. Uninstalling erases that test app's saved settings. This debug package does not replace the official Melisma app. Use v2 on an Onn first; verify Emby playback and remote focus before wider rollout.

Example for your currently configured Onn (replace the IP/path if different):

```powershell
adb -s 192.168.1.206:5555 uninstall com.melisma.app.debug
adb -s 192.168.1.206:5555 install "C:\\path\\to\\melisma-32bit-v2-TEST.apk"
```

The release workflow will also apply the v2 patch but still requires **persistent signing secrets** and remains manual-only until tested. An upstream code change can require updating this exact-source patch.


**Unofficial project** to test and automate Android 32-bit (`armeabi-v7a`) builds of [Melisma](https://github.com/MelismaApp/melisma) for Onn 4K Pro and TCL Google TV devices. Not affiliated with Melisma's developer.

## Why?

Melisma's official release (v2.11.0) is packaged for `arm64-v8a` only. The tested Onn 4K Pro and TCL Google TV report `armeabi-v7a,armeabi` through ADB, so they cannot install that APK. This project checks out an official upstream release and changes only the CPU architecture filter. **A successful build does not guarantee that the app will work on Android TV.**

## Phase 1: Test on one Onn device

1. Open this repository's **Actions** tab.
2. Choose **Test Melisma on 32-bit Android TV**.
3. Click **Run workflow**. Leave `upstream_tag` blank to use the latest stable release.
4. If the run succeeds, download its **melisma-32bit-test-vX.Y.Z** artifact (ZIP), extract `melisma-32bit-TEST.apk`, and sideload it on **one Onn first**.
5. Test whether Melisma launches, can obtain notification-listener access, and can detect music from your Android TV player.

The test is a **debug build** using package `com.melisma.app.debug` and an ephemeral signing key. It does **not** replace your existing official Melisma install and is not meant for in-place updates. It can be uninstalled after testing.

### Optional ADB installation (your Onn)

```powershell
adb -s 192.168.1.206:5555 install -r "C:\\path\\to\\melisma-32bit-TEST.apk"
```

Use the currently correct device IP if it changes. For notification access, try the Shield-like Android TV **Special app access → Notification access** menu first. If absent and you trust this build:

```powershell
adb -s 192.168.1.206:5555 shell cmd notification allow_listener com.melisma.app.debug/com.melisma.app.media.MediaNotificationListener
```

## Phase 2: Signed universal releases and updates (after testing)

The **Build and publish universal Melisma updates** workflow is deliberately **manual-only for now**: automatic daily checks should be enabled **only after** a 32-bit test build succeeds and signing secrets are configured. The production workflow, when enabled, will fetch new upstream tags and create a signed 32-bit/64-bit APK using the *same* key each time.

To configure signing:

1. Generate a private Android keystore with `scripts/create-signing-key.ps1` on your computer (Java `keytool` is required).
2. **Back up the keystore and passwords securely. Never upload or commit them.**
3. Go to **Settings → Secrets and variables → Actions → New repository secret** and create four repository secrets: `KEYSTORE_BASE64`, `KEYSTORE_PASSWORD`, `KEY_ALIAS` (`melisma_tv`), and `KEY_PASSWORD`. The script explains how to base64-encode the keystore locally.
4. Run the release workflow manually; after verifying the resulting APK we can enable its daily schedule.

**Signing warning:** The official Melisma release is signed by the developer. A custom release is signed with your key, so it **cannot update an official installation in place**. Keep the original app on your OnePlus 15 and Nvidia Shield; use the custom version on 32-bit TV devices. Every subsequent custom release must use the same key to update without uninstalling.

## Troubleshooting

- An `INSTALL_FAILED_NO_MATCHING_ABIS` error means an incompatible APK / missing 32-bit native libraries.
- A build failure due to changed upstream Gradle configuration is intentional: the ABI patch fails rather than silently producing the wrong APK.
- Building and installing are separate from **working runtime detection**: Android TV media apps must publish compatible media sessions, and Melisma needs notification-listener access.
- The upstream project and its dependencies can change; an upstream update may require the patch or build logic to be revised.
- Do not enable automatic signing of arbitrary unreviewed upstream changes if you do not trust the upstream source and build system.

[Melisma source](https://github.com/MelismaApp/melisma) · [Official releases](https://github.com/MelismaApp/melisma/releases)
