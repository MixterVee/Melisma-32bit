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
                        AnimationDiagnostics.write(animationLogFile,"AUTO RASTER DOWNGRADE 1080p -> 720p style=$wordEffect costMs=\${softwareRenderCost/1_000_000.0}; sustained render load")
                    }
                } else autoMainRasterPacing.resetEvidence()
            }'''.replace("\\$","$"))
replace(r,"roomyDevice=$roomyLyricDevice softwareCostMs=","roomyDevice=$roomyLyricDevice autoRasterHd=\${autoMainRasterPacing.preferHd} softwareCostMs=".replace("\\$","$"))
sheet=root/"ui/SettingsSheet.kt"
replace(sheet,"                title = \"Battery\",\n                subtitle = \"The screen, standing down, battery saver\",",'''                title = if (context.packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK)) "Screen & standby" else "Battery",
                subtitle = if (context.packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK)) "Keep awake and idle monitoring" else "The screen, standing down, battery saver",''')
replace(sheet,'        "Battery" -> "toggle" to "Keep the screen on while playing"','        "Battery", "Screen & standby" -> "toggle" to "Keep the screen on while playing"')
replace(sheet,'                Hint("Every setting that trades something for battery, in one place.")','''                val tvScreenSettings = context.packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK)
                Hint(if (tvScreenSettings) "Keep lyrics visible during playback, then allow normal standby." else "Every setting that trades something for battery, in one place.")''')
replace(sheet,'''                ToggleRow(
                    title = "Hold the background still in the floating window",''','''                if (!tvScreenSettings) {
                ToggleRow(
                    title = "Hold the background still in the floating window",''')
replace(sheet,'''                Spacer(Modifier.height(6.dp))
                HorizontalDivider(color = Color.White.copy(alpha = 0.07f))
                Spacer(Modifier.height(10.dp))

                ChipGroup(
                    label = "Stop watching after",''','''                }
                Spacer(Modifier.height(6.dp))
                HorizontalDivider(color = Color.White.copy(alpha = 0.07f))
                Spacer(Modifier.height(10.dp))

                ChipGroup(
                    label = if (tvScreenSettings) "Stop background monitoring after" else "Stop watching after",''')
replace(sheet,'''                val saving by container.saving.collectAsStateWithLifecycle()
                ToggleRow(
                    title = "Follow the system battery saver",''','''                if (!tvScreenSettings) {
                val saving by container.saving.collectAsStateWithLifecycle()
                ToggleRow(
                    title = "Follow the system battery saver",''')
replace(sheet,'''            Section(
                title = "Storage and backup",''','''            }

            Section(
                title = "Storage and backup",''')
# The inserted brace above closes the original Section after the battery-only block.
replace(sheet,"Auto uses 1080p on devices with at least 2.25 GiB RAM and 720p otherwise. Choose 720p for lower rendering cost.","Auto starts at 1080p on devices with at least 2.25 GiB RAM and steps down to 720p if rendering is persistently slow. Manual choices stay fixed. Auto does not switch back up until restart.")
replace(sheet,"app itself is. The switch for that is under Battery, with everything ","app itself is. The switch for that is under Battery (on phones), with everything ")
replace(sheet,"as set under Battery, and nothing is downloaded","as set under Battery on phones, and nothing is downloaded")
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
                "TV KEEP SCREEN ON active=$wanted playing=\${container.media.snapshot.value.playback.isPlaying} visible=\${container.uiVisible}"
            )
        }
    }'''.replace("\\$","$"))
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
