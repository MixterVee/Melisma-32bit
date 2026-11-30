#!/usr/bin/env python3
"""v2.8.46: bounded performance-based Auto raster and TV screen/standby settings."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app"
def replace(file,old,new,count=1):
    s=file.read_text(encoding="utf-8")
    if s.count(old)!=count: raise RuntimeError(f"{file}: expected {count} matches, got {s.count(old)}: {old[:120]}")
    file.write_text(s.replace(old,new),encoding="utf-8")
surface=root/"ui/lyrics/LyricSurface.kt"
replace(surface,"internal class SoftwareScrollPacing {",'''/**
 * A single downgrade per process, shared across track renderer replacements.
 * Different effects have different reasonable budgets. Ignore short spikes,
 * startup, and gaps between frames; manual choices never consult this policy.
 */
internal class AutoRasterPacing {
    var preferHd=false
        private set
    private var last=0L
    private var began=-1L
    private var samples=0
    private var average=0L
    private var heavy=false
    fun resetEvidence() {
        last=0L; began=-1L; samples=0; average=0L
    }
    fun observe(cost:Long,now:Long,particleEffect:Boolean):Boolean {
        if(preferHd)return false
        if(last==0L || now-last>1000L || now<last || heavy!=particleEffect) {
            resetEvidence()
            heavy=particleEffect
        }
        last=now
        average=if(average==0L)cost else (average*7L+cost)/8L
        val threshold=if(heavy)55_000_000L else 12_000_000L
        if(average<=threshold) { began=-1L; samples=0; return false }
        if(began<0L)began=now
        samples++
        if(now-began>=8000L && samples>=24) {
            preferHd=true
            return true
        }
        return false
    }
}
internal val autoMainRasterPacing=AutoRasterPacing()
internal class SoftwareScrollPacing {''')
r=root/"ui/lyrics/LyricsRenderer.kt"
replace(r,"com.melisma.app.settings.SoftwareRasterResolution.AUTO -> roomyLyricDevice","com.melisma.app.settings.SoftwareRasterResolution.AUTO -> roomyLyricDevice && !autoMainRasterPacing.preferHd")
replace(r,"            smoothScroll.observe(cost,android.os.SystemClock.elapsedRealtime())",'''            val now=android.os.SystemClock.elapsedRealtime()
            smoothScroll.observe(cost,now)
            if(!compactParticleDisplay && roomyLyricDevice &&
                softwareRasterResolution==com.melisma.app.settings.SoftwareRasterResolution.AUTO &&
                !autoMainRasterPacing.preferHd) {
                if(interval in 1L..250_000_000L) {
                    if(autoMainRasterPacing.observe(cost,now,isEnergy(wordEffect))) {
                        AnimationDiagnostics.write(animationLogFile,"AUTO RASTER DOWNGRADE 1080p -> 720p style=$wordEffect costMs=${softwareRenderCost/1_000_000.0}; sustained render load")
                    }
                } else autoMainRasterPacing.resetEvidence()
            }''')
replace(r,"roomyDevice=$roomyLyricDevice softwareCostMs=","roomyDevice=$roomyLyricDevice autoRasterHd=${autoMainRasterPacing.preferHd} softwareCostMs=")
sheet=root/"ui/SettingsSheet.kt"
# Earlier TV patches already remove or wrap some phone-only controls.
# Replace the TV section as a unit; retain the fully patched phone section.
source=sheet.read_text(encoding="utf-8")
anchor='                title = "Battery",'
i=source.index(anchor)
begin=source.rindex("            Section(\n",0,i)
end=source.index("\n            }",i)+len("\n            }")
original=source[begin:end]
tv_section='''            if (context.packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK)) {
                Section(
                    title = "Screen & standby",
                    subtitle = "Keep awake and idle monitoring",
                    open = openSection == "battery",
                    accent = accent,
                    onToggle = { openSection = if (openSection == "battery") null else "battery" },
                ) {
                    ToggleRow(
                        title = "Keep the screen on while playing",
                        subtitle = "Allow normal standby when playback stops",
                        checked = settings.keepScreenOn,
                        accent = accent,
                        onCheckedChange = { store.setKeepScreenOn(it) },
                    )
                    Help("Requests that Android keep the screen awake during music playback while Melisma is visible. A device-specific inactivity timer may still apply.")
                    ChipGroup(
                        label = "Stop background monitoring after",
                        options = BACKGROUND_TIMEOUTS,
                        selected = settings.backgroundTimeoutMinutes,
                        accent = accent,
                        perRow = 4,
                        onSelect = { store.setBackgroundTimeoutMinutes(it) },
                    )
                    Hint("Applies only when playback has stopped and Melisma is off screen. Reopen Melisma to resume monitoring.")
                }
            } else {
'''
sheet.write_text(source[:begin]+tv_section+original+"\n            }"+source[end:],encoding="utf-8")
replace(sheet,'        "Battery" -> "toggle" to "Keep the screen on while playing"','        "Battery", "Screen & standby" -> "toggle" to "Keep the screen on while playing"')
# Device-specific fresh-install default; saved enum names stay valid.
settings=root/"settings/SettingsStore.kt"
replace(settings,'enum class LyricRenderMode(val label:String) { HARDWARE("Hardware"), STABILIZED("Stabilized"), SOFTWARE("Software (test)") }','enum class LyricRenderMode(val label:String) { SOFTWARE("Software"), HARDWARE("Hardware (Experimental)"), STABILIZED("Stabilized (Experimental)") }')
replace(settings,"    private val prefs: SharedPreferences =","    private val defaultLyricRenderMode = if (context.packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK)) LyricRenderMode.SOFTWARE else LyricRenderMode.HARDWARE\n    private val prefs: SharedPreferences =")
replace(settings,"lyricRenderMode = prefs.enum(KEY_LYRIC_RENDER_MODE, LyricRenderMode.HARDWARE),","lyricRenderMode = prefs.enum(KEY_LYRIC_RENDER_MODE, defaultLyricRenderMode),")
replace(sheet,'Hardware and Stabilized remain available. Software (test) uses alternating bitmaps and adaptive scroll pacing.','Software is recommended for Android TV. Hardware and Stabilized are experimental. Software uses alternating bitmaps and adaptive scroll pacing.')
replace(sheet,"Auto uses 1080p on devices with at least 2.25 GiB RAM and 720p otherwise. Choose 720p for lower rendering cost.","Auto starts at 1080p on devices with at least 2.25 GiB RAM and steps down to 720p if rendering is persistently slow. Manual choices stay fixed. Auto does not switch back up until restart.")


a=root/"MainActivity.kt"
replace(a,'''    private fun applyKeepScreenOn() {
        val wanted = container.settings.current.keepScreenOn &&
            container.media.snapshot.value.playback.isPlaying &&''','''    private var lastTvScreenAwake: Boolean? = null
    private fun applyKeepScreenOn() {
        val tv = packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK)
        val wanted = container.settings.current.keepScreenOn &&
            container.media.snapshot.value.playback.isPlaying &&
            (!tv || container.uiVisible) &&''')
replace(a,"            !container.saving.value.releaseScreen\n        if (wanted) {","            (tv || !container.saving.value.releaseScreen)\n        if (wanted) {")
replace(a,'''            window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        }
    }''','''            window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        }
        if (tv && lastTvScreenAwake != wanted) {
            lastTvScreenAwake = wanted
            com.melisma.app.ui.lyrics.AnimationDiagnostics.write(
                java.io.File(filesDir,"animation-startup.log"),
                "TV KEEP SCREEN ON active=$wanted playing=${container.media.snapshot.value.playback.isPlaying} visible=${container.uiVisible}"
            )
        }
    }''')
replace(a,"        container.uiVisible = true\n","        container.uiVisible = true\n        applyKeepScreenOn()\n")
replace(a,"        if (isFinishing) container.inPopup = false\n","        if (isFinishing) container.inPopup = false\n        if (packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK)) applyKeepScreenOn()\n")
t=Path(sys.argv[1])/"app/src/test/java/com/melisma/app/ui/lyrics/WordEffectsTest.kt"
replace(t,"    @Test fun transientAbsoluteOvershootAllowsOneRecoveryOnRoomyDevice() {",'''    @Test fun autoRasterOnlyDowngradesAfterSustainedRenderLoad() {
        val p=AutoRasterPacing()
        for(i in 0..100)assertFalse(p.observe(8_000_000L,1000L+i*100L,false))
        assertFalse(p.preferHd)
        for(i in 0..30)assertFalse(p.observe(20_000_000L,20000L+i*100L,false))
        assertFalse(p.preferHd)
        p.resetEvidence()
        for(i in 0..79)assertFalse(p.observe(20_000_000L,30000L+i*100L,false))
        assertTrue(p.observe(20_000_000L,38000L,false))
        assertTrue(p.preferHd)
        p.resetEvidence()
        assertTrue(p.preferHd)
        assertFalse(p.observe(4_000_000L,40000L,false))
    }
    @Test fun autoRasterKeepsShieldClassParticleBudgetAndStepsDownOnSlowParticles() {
        val p=AutoRasterPacing()
        for(i in 0..100)assertFalse(p.observe(43_000_000L,1000L+i*100L,true))
        assertFalse(p.preferHd)
        p.resetEvidence()
        for(i in 0..79)assertFalse(p.observe(70_000_000L,20000L+i*100L,true))
        assertTrue(p.observe(70_000_000L,28000L,true))
    }
    @Test fun transientAbsoluteOvershootAllowsOneRecoveryOnRoomyDevice() {''')
print("v2.8.46: performance-based Auto raster, TV screen and standby settings installed.")
