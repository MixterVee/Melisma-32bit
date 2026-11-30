#!/usr/bin/env python3
"""Bound Warped shader churn, startup grace, economy recovery and raster choice."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app"
def replace(file,old,new,count=1):
    s=file.read_text(encoding="utf-8")
    if s.count(old)!=count: raise RuntimeError(f"{file}: expected {count} matches, got {s.count(old)}: {old[:120]}")
    file.write_text(s.replace(old,new),encoding="utf-8")
p=root/"ui/lyrics/ParticleRaster.kt"
replace(p,"    private var pressureWindows=0","    private var pressureWindows=0\n    private var economyStableWindows=0")
replace(p,'            if(rapidWindows>=2)return trip("sustained-rapid-growth")','''            // A healthy roomy device can allocate its initial raster and glyph caches
            // in two rapid windows. Permit ONLY the second early window below 128 MiB.
            // A third rapid window, low RAM, or either emergency condition still trips.
            val startupGrace=baseline<0L && now-started<=20_000L &&
                healthy && roomy && bytes<128L*MIB && rapidWindows==2
            if(rapidWindows>=2 && !startupGrace)return trip("sustained-rapid-growth")''')
replace(p,"            elevatedWindows=0\n            return true","            elevatedWindows=0\n            pressureWindows=0\n            economyStableWindows=0\n            return true")
replace(p,"                if(pressureWindows>=2)reducedQuality=true",'''                if(pressureWindows>=2) {
                    reducedQuality=true
                    economyStableWindows=0
                }
                if(reducedQuality) {
                    val stable=healthy && roomy && elapsed in CHECKPOINT_MS..10_000L &&
                        bytes<=128L*MIB && bytes-baseline<=16L*MIB && !rapid
                    economyStableWindows=if(stable)economyStableWindows+1 else 0
                    if(economyStableWindows>=12) {
                        reducedQuality=false
                        pressureWindows=0
                        economyStableWindows=0
                    }
                }''')
replace(p,'''            if(budget.reducedQuality && !_qualityReduced.value && !budget.tripped) {
                _qualityReduced.value=true
                AnimationDiagnostics.write(file,"MEMORY QUALITY REDUCED style=$effect nativeMiB=\${bytes/1048576} growthMiB=\${budget.growth(bytes)/1048576}; economy until restart")
            }'''.replace("\\\${","\${"),'''            val economy=budget.reducedQuality && !budget.tripped
            if(economy!=_qualityReduced.value) {
                if(economy)AnimationDiagnostics.write(file,"MEMORY QUALITY REDUCED style=$effect nativeMiB=\${bytes/1048576} growthMiB=\${budget.growth(bytes)/1048576}; economy")
                else if(!budget.tripped)AnimationDiagnostics.write(file,"MEMORY QUALITY RESTORED style=$effect nativeMiB=\${bytes/1048576}")
                _qualityReduced.value=economy
            }'''.replace("\\\${","\${"))
replace(root/"ui/SettingsSheet.kt","Memory protection: reduced animation quality active until Melisma is restarted.","Memory protection: reduced animation quality active; normal quality may resume after sustained stability.")
s=root/"settings/SettingsStore.kt"
replace(s,"enum class AnimationQuality(val label: String)","enum class SoftwareRasterResolution(val label:String) { AUTO(\"Auto\"), HD(\"720p\"), FULL_HD(\"1080p\") }\n\nenum class AnimationQuality(val label: String)")
replace(s,"    val lyricRenderMode: LyricRenderMode = LyricRenderMode.HARDWARE,","    val lyricRenderMode: LyricRenderMode = LyricRenderMode.HARDWARE,\n    val softwareRasterResolution: SoftwareRasterResolution = SoftwareRasterResolution.AUTO,")
replace(s,"        lyricRenderMode = prefs.enum(KEY_LYRIC_RENDER_MODE, LyricRenderMode.HARDWARE),","        lyricRenderMode = prefs.enum(KEY_LYRIC_RENDER_MODE, LyricRenderMode.HARDWARE),\n        softwareRasterResolution = prefs.enum(KEY_SOFTWARE_RASTER_RESOLUTION, SoftwareRasterResolution.AUTO),")
replace(s,"    fun setLyricRenderMode(mode: LyricRenderMode) = edit { putString(KEY_LYRIC_RENDER_MODE, mode.name) }","    fun setLyricRenderMode(mode: LyricRenderMode) = edit { putString(KEY_LYRIC_RENDER_MODE, mode.name) }\n    fun setSoftwareRasterResolution(value: SoftwareRasterResolution) = edit { putString(KEY_SOFTWARE_RASTER_RESOLUTION, value.name) }")
replace(s,'        const val KEY_LYRIC_RENDER_MODE = "lyric_render_mode"','        const val KEY_LYRIC_RENDER_MODE = "lyric_render_mode"\n        const val KEY_SOFTWARE_RASTER_RESOLUTION = "software_raster_resolution"')
replace(root/"ui/SettingsSheet.kt",'''                Hint("Hardware is unchanged. Stabilized limits glyph scale and blur variations. Software (test) uses bounded alternating bitmaps, up to 720p on all devices. Scroll boost adapts to rendering cost and memory.")''','''                if(settings.lyricRenderMode==com.melisma.app.settings.LyricRenderMode.SOFTWARE) {
                    ChipGroup(
                        label = "Software resolution",
                        options = com.melisma.app.settings.SoftwareRasterResolution.entries.map { it to it.label },
                        selected = settings.softwareRasterResolution,
                        accent = accent,
                        onSelect = { store.setSoftwareRasterResolution(it) },
                    )
                    Hint("Auto uses 1080p on devices with at least 2.25 GiB RAM and 720p otherwise. Choose 720p for lower rendering cost.")
                }
                Hint("Hardware and Stabilized remain available. Software (test) uses alternating bitmaps and adaptive scroll pacing.")''')
replace(root/"ui/lyrics/LyricsView.kt","                renderer.lyricRenderMode = settings.lyricRenderMode","                renderer.lyricRenderMode = settings.lyricRenderMode\n                renderer.softwareRasterResolution = settings.softwareRasterResolution")
r=root/"ui/lyrics/LyricsRenderer.kt"
replace(r,"    var roomyLyricDevice=false","    var roomyLyricDevice=false\n    var softwareRasterResolution=com.melisma.app.settings.SoftwareRasterResolution.AUTO")
replace(r,"        val surface=SharedLyricSurface.slot(compactParticleDisplay)","        val fullHd=when(softwareRasterResolution) {\n            com.melisma.app.settings.SoftwareRasterResolution.AUTO -> roomyLyricDevice\n            com.melisma.app.settings.SoftwareRasterResolution.HD -> false\n            com.melisma.app.settings.SoftwareRasterResolution.FULL_HD -> true\n        }\n        val surface=SharedLyricSurface.slot(compactParticleDisplay,fullHd)")
replace(r,"        val end=start+(y1-y0)\n        val key=FillKey(start,end,whiteWithAlpha(brightAlpha),whiteWithAlpha(dimAlpha))",'''        val warpedSoftware=actualBackend=="software" && wordEffect==WordEffect.WARPED
        val band=y1-y0
        val end=start+if(warpedSoftware && kotlin.math.abs(band)>=1f)kotlin.math.round(band) else band
        val bright=whiteWithAlpha(brightAlpha)
        val dim=whiteWithAlpha(dimAlpha)
        val key=FillKey(start,end,if(warpedSoftware)quantizeWarpedAlpha(bright) else bright,
            if(warpedSoftware)quantizeWarpedAlpha(dim) else dim)''')
surface=root/"ui/lyrics/LyricSurface.kt"
replace(surface,"internal class SoftwareScrollPacing {",'''// Reduce near-identical native gradient keys only for software Warped.
internal fun quantizeWarpedAlpha(color:Int):Int {
    val a=color ushr 24
    val q=if(a==255)255 else ((a+4)/8*8).coerceAtMost(255)
    return (color and 0x00ffffff) or (q shl 24)
}
internal class SoftwareScrollPacing {''')
replace(surface,'''    // A single main slot uses a fixed 720p cap on all devices.
    // Keep double-buffer memory bounded.
    private var main:LyricSurface?=null
    private val compact by lazy { LyricSurface(640,360) }
    fun slot(isCompact:Boolean):LyricSurface {
        if(isCompact)return compact
        return main ?: LyricSurface(1280,720).also { main=it }
    }''','''    // At most one main pair and one compact pair retained. Do not recycle a
    // published bitmap while the hardware compositor may still reference it.
    private var main:LyricSurface?=null
    private var mainFullHd=false
    private val compact by lazy { LyricSurface(640,360) }
    fun slot(isCompact:Boolean,fullHd:Boolean):LyricSurface {
        if(isCompact)return compact
        if(main==null || mainFullHd!=fullHd) {
            main=if(fullHd)LyricSurface(1920,1080) else LyricSurface(1280,720)
            mainFullHd=fullHd
        }
        return checkNotNull(main)
    }''')
t=Path(sys.argv[1])/"app/src/test/java/com/melisma/app/ui/lyrics/WordEffectsTest.kt"
replace(t,"    @Test fun softwareScrollBoostIsTransientAndCostLimited() {",'''    @Test fun warpedStartupGraceRetainsEmergencyAndRapidGrowthProtection() {
        val mib=1048576L
        val b=NativeHeapBudget()
        assertTrue(b.sample(18*mib,0L,true,false,true))
        assertTrue(b.sample(70*mib,5100L,true,false,true))
        assertTrue(b.sample(108*mib,10300L,true,false,true))
        assertTrue(b.sample(112*mib,15400L,true,false,true))
        assertFalse(b.tripped)
        val rapid=NativeHeapBudget()
        assertTrue(rapid.sample(18*mib,0L,true,false,true))
        assertTrue(rapid.sample(50*mib,5000L,true,false,true))
        assertTrue(rapid.sample(82*mib,10000L,true,false,true))
        assertFalse(rapid.sample(114*mib,15000L,true,false,true))
        val emergency=NativeHeapBudget()
        assertTrue(emergency.sample(18*mib,0L,true,false,true))
        assertFalse(emergency.sample(192*mib,1000L,true,false,true))
        val low=NativeHeapBudget()
        assertFalse(low.sample(50*mib,0L,true,true,true))
    }
    @Test fun economyRecoversAfterStableHealthyCheckpoints() {
        val mib=1048576L
        val b=NativeHeapBudget()
        for(i in 0..18)assertTrue(b.sample(96*mib,i*5000L,true,false,true))
        assertTrue(b.sample(112*mib,95000L,true,false,true))
        assertTrue(b.sample(128*mib,100000L,true,false,true))
        assertTrue(b.sample(128*mib,105000L,true,false,true))
        assertTrue(b.reducedQuality)
        for(i in 1..11)assertTrue(b.sample(108*mib,105000L+i*5000L,true,false,true))
        assertTrue(b.reducedQuality)
        assertTrue(b.sample(108*mib,165000L,true,false,true))
        assertFalse(b.reducedQuality)
    }
    @Test fun warpedAlphaQuantizationPreservesRgbAndEndpoints() {
        assertEquals(0x00123456,quantizeWarpedAlpha(0x00123456))
        assertEquals(0xff123456.toInt(),quantizeWarpedAlpha(0xff123456.toInt()))
        assertEquals(0x80123456.toInt(),quantizeWarpedAlpha(0x81123456.toInt()))
    }
    @Test fun softwareScrollBoostIsTransientAndCostLimited() {''')
print("v2.8.44 startup guard, economy recovery, software resolution and Warped gradient stabilization installed.")
