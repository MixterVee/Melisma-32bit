#!/usr/bin/env python3
"""v2.8.52: adaptive dual-rate software text/particle rendering."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app"
def replace(file,old,new,count=1):
    s=file.read_text(encoding="utf-8")
    if s.count(old)!=count: raise RuntimeError(f"{file}: expected {count} matches, got {s.count(old)}: {old[:120]}")
    file.write_text(s.replace(old,new),encoding="utf-8")
s=root/"settings/SettingsStore.kt"
replace(s,"    val lyricRenderMode: LyricRenderMode = LyricRenderMode.HARDWARE,","    val lyricRenderMode: LyricRenderMode = LyricRenderMode.HARDWARE,\n    val smoothScrollPriority: Boolean = true,")
replace(s,"        lyricRenderMode = prefs.enum(KEY_LYRIC_RENDER_MODE, defaultLyricRenderMode),","        lyricRenderMode = prefs.enum(KEY_LYRIC_RENDER_MODE, defaultLyricRenderMode),\n        smoothScrollPriority = prefs.getBoolean(KEY_SMOOTH_SCROLL_PRIORITY,true),")
replace(s,"    fun setLyricRenderMode(mode: LyricRenderMode) = edit { putString(KEY_LYRIC_RENDER_MODE, mode.name) }","    fun setLyricRenderMode(mode: LyricRenderMode) = edit { putString(KEY_LYRIC_RENDER_MODE, mode.name) }\n    fun setSmoothScrollPriority(value:Boolean) = edit { putBoolean(KEY_SMOOTH_SCROLL_PRIORITY,value) }")
replace(s,'        const val KEY_LYRIC_RENDER_MODE = "lyric_render_mode"','        const val KEY_LYRIC_RENDER_MODE = "lyric_render_mode"\n        const val KEY_SMOOTH_SCROLL_PRIORITY = "smooth_scroll_priority"')
sheet=root/"ui/SettingsSheet.kt"
# Anchor on the resolution selector's callback rather than mutable help copy.
# Preserve indentation and insert the toggle inside the existing Software section.
import re
source=sheet.read_text(encoding="utf-8")
pattern=r'(?m)^([ \t]*)onSelect\s*=\s*\{\s*store\.setSoftwareRasterResolution\(it\)\s*\},\s*\n([ \t]*)\)'
matches=list(re.finditer(pattern,source))
if len(matches)!=1:raise RuntimeError(f"Expected one software resolution selector, found {len(matches)}")
m=matches[0]
indent=m.group(2)
toggle=[
    'if (context.packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK)) {',
    '    ToggleRow(',
    '        title = "Smooth scrolling priority (experimental)",',
    '        subtitle = "Aim for display refresh during lyric movement; reuse particle frames between effect updates",',
    '        checked = settings.smoothScrollPriority,',
    '        accent = accent,',
    '        onCheckedChange = { store.setSmoothScrollPriority(it) },',
    '    )',
    '}',
]
sheet.write_text(source[:m.end()]+"\n"+"\n".join(indent+line for line in toggle)+source[m.end():],encoding="utf-8")

view=root/"ui/lyrics/LyricsView.kt"
replace(view,"                renderer.softwareRasterResolution = settings.softwareRasterResolution","                renderer.softwareRasterResolution = settings.softwareRasterResolution\n                renderer.smoothScrollPriority = settings.smoothScrollPriority &&\n                    animationContext.packageManager.hasSystemFeature(android.content.pm.PackageManager.FEATURE_LEANBACK)")
# One generation number per existing shared raster prevents an old renderer
# from accidentally reusing an output overwritten by a different renderer.
p=root/"ui/lyrics/ParticleRaster.kt"
replace(p,"    fun begin(w:Float,h:Float):Canvas {","    var generation=0L\n        private set\n\n    fun begin(w:Float,h:Float):Canvas {\n        generation++")
# Independent, bounded update policy; no new bitmap or worker thread.
(root/"ui/lyrics/DualRateScroll.kt").write_text('''package com.melisma.app.ui.lyrics

internal fun dualRateParticleInterval(base:Long,scrolling:Boolean):Long =
    if(scrolling)maxOf(base,100_000_000L) else base

internal fun refreshParticleLayer(now:Long,previous:Long,position:Int,previousPosition:Int,
    interval:Long,invalid:Boolean):Boolean =
    invalid || previous==Long.MIN_VALUE || now<previous ||
        position<previousPosition || position.toLong()-previousPosition.toLong()>250L ||
        now-previous>=interval

internal class ScrollFrameBudget {
    var averageBaseCost=0L
        private set
    private var slow=0
    private var blockedUntil=0L
    fun observe(cost:Long,now:Long) {
        averageBaseCost=if(averageBaseCost==0L)cost else (averageBaseCost*7L+cost)/8L
        if(cost>13_000_000L) {
            slow++
            if(slow>=3) {blockedUntil=now+2500L;slow=0}
        } else slow=0
    }
    fun canBoost(now:Long):Boolean =
        now>=blockedUntil && averageBaseCost in 1L..10_500_000L
}
''',encoding="utf-8")
r=root/"ui/lyrics/LyricsRenderer.kt"
replace(r,"    private val smoothScroll=SoftwareScrollPacing()","""    private val smoothScroll=SoftwareScrollPacing()
    var smoothScrollPriority=false
    private val scrollFrameBudget=ScrollFrameBudget()
    private var particleStamp=Long.MIN_VALUE
    private var particlePosition=0
    private var particleGeneration=-1L
    private var particleHasOutput=false
    private var particleScrollY=0f
    private var particleWidth=0f
    private var particleHeight=0f
    private var particleLeft=0f
    private var particlePassCost=0L
    private var particleFresh=false
    private var particleFrames=0
    private var particleReuses=0
    private var scrollBoostFrames=0
    private var measuredIntervals=0
    private var measuredIntervalTotal=0L
    private var baseCostTotal=0L

    private fun particleStyle()=isEnergy(wordEffect) || wordEffect==WordEffect.SOAP_BUBBLES
    private fun dualRateAllowed()=smoothScrollPriority && !compactParticleDisplay &&
        lyricRenderMode==com.melisma.app.settings.LyricRenderMode.SOFTWARE &&
        !AnimationMemoryGuard.protectionActive.value && !AnimationMemoryGuard.forceEconomy
    private fun scrollPriorityActive(now:Long)=dualRateAllowed() &&
        now<softwareScrollUntil && scrollFrameBudget.canBoost(now) &&
        AnimationSystemMemory.snapshot?.healthy(now)==true
    private fun invalidateParticleLayer() {
        particleStamp=Long.MIN_VALUE
        particleHasOutput=false
        particleGeneration=-1L
    }
    // The existing raster is composited synchronously into the lyric bitmap.
    // Reposition cached pixels in lyric coordinates, not viewport coordinates.
    private fun drawTimedParticleLayer(canvas:Canvas,positionMs:Int,frameNanos:Long,bubbles:Boolean) {
        val raster=particleRaster
        val width=maxOf(if(logicalRasterWidth>0f)logicalRasterWidth else canvas.width.toFloat(),contentLeftPx+layout.widthPx,1f)
        val height=viewportHeight.coerceAtLeast(1f)
        val split=dualRateAllowed() && actualBackend=="software"
        val scrolling=scrollPriorityActive(android.os.SystemClock.elapsedRealtime())
        val interval=dualRateParticleInterval(effectFrameIntervalNanos,scrolling)
        val invalid=particleGeneration!=raster.generation || particleWidth!=width ||
            particleHeight!=height || particleLeft!=contentLeftPx ||
            kotlin.math.abs(particleScrollY-scrollY)>height*0.22f
        if(split && !refreshParticleLayer(frameNanos,particleStamp,positionMs,particlePosition,interval,invalid)) {
            if(particleHasOutput) {
                val saved=canvas.save()
                try {
                    canvas.translate(0f,particleScrollY-scrollY)
                    raster.present(canvas)
                } finally { canvas.restoreToCount(saved) }
            }
            particleReuses++
            return
        }
        particleFresh=true
        particleFrames++
        val started=System.nanoTime()
        particleHasOutput=false
        try {
            if(bubbles) {
                val surface=raster.begin(width,height)
                drawSoapBubbles(surface,positionMs)
                raster.merge(255)
                raster.present(canvas)
                particleHasOutput=true
            } else {
                drawContinuousEnergy(canvas,positionMs)
            }
        } finally {
            particlePassCost=System.nanoTime()-started
            particleStamp=frameNanos
            particlePosition=positionMs
            particleGeneration=raster.generation
            particleScrollY=scrollY
            particleWidth=width
            particleHeight=height
            particleLeft=contentLeftPx
        }
    }
""")
replace(r,"    val animationFrameIntervalNanos: Long get() =","""    // Keep the existing adaptive effect quality budget. Only the text
    // presentation cadence is allowed to run faster during scroll.
    val animationFrameIntervalNanos: Long get() =
        if(scrollPriorityActive(android.os.SystemClock.elapsedRealtime()))0L else effectFrameIntervalNanos
    private val effectFrameIntervalNanos: Long get() =""")
# Retain the original legacy 60Hz boost when the new toggle is off;
# the independent base-cost budget handles the new boost.
replace(r,"    internal fun releaseObsoleteRenderCaches() {","    internal fun releaseObsoleteRenderCaches() {\n        invalidateParticleLayer()")
replace(r,"    fun draw(canvas: Canvas, positionMs: Int, frameNanos: Long) {","""    fun draw(canvas: Canvas, positionMs: Int, frameNanos: Long) {
        particleFresh=false
        particlePassCost=0L
        if(!particleStyle() || userScrolling || layout.document.kind!=LyricsKind.SYLLABLE)invalidateParticleLayer()""")
# The existing energy routine can exit without painting; only mark valid
# output after a real composite. Bubbles are handled by the wrapper.
replace(r,"        raster.present(destination)\n    }\n\n    // Same center-to-edge opacity profile","        raster.present(destination)\n        particleHasOutput=true\n    }\n\n    // Same center-to-edge opacity profile")
source=r.read_text(encoding="utf-8")
start=source.index("        if (wordEffect == WordEffect.SOAP_BUBBLES &&",source.index("    fun draw(canvas: Canvas, positionMs: Int, frameNanos: Long)"))
end=source.index("\n    }",start)
chunk=source[start:end]
assert "drawSoapBubbles(surface, positionMs)" in chunk and "drawContinuousEnergy(canvas,positionMs)" in chunk
source=source[:start]+'''        if (wordEffect == WordEffect.SOAP_BUBBLES &&
            layout.document.kind == LyricsKind.SYLLABLE && !userScrolling) {
            drawTimedParticleLayer(canvas,positionMs,frameNanos,true)
        }
        if (isEnergy(wordEffect) && layout.document.kind == LyricsKind.SYLLABLE &&
            !userScrolling) drawTimedParticleLayer(canvas,positionMs,frameNanos,false)
        else if(isEnergy(wordEffect)) energyDiagnostic(if(userScrolling)"user scrolling" else "word timing unavailable")
        else energyDiagnostic("non-energy style")'''+source[end:]
r.write_text(source,encoding="utf-8")
replace(r,"        if(expensiveStyle())animationLoad.observe(cost,interval)","""        val baseCost=(cost-particlePassCost).coerceAtLeast(1L)
        baseCostTotal+=baseCost
        if(interval in 1L..250_000_000L) {
            measuredIntervals++
            measuredIntervalTotal+=interval
        }
        if(scrollPriorityActive(android.os.SystemClock.elapsedRealtime()))scrollBoostFrames++
        if(expensiveStyle() && (!dualRateAllowed() || !particleStyle() || particleFresh)) {
            // Intentional particle frame reuse is not evidence of a slow
            // effect frame. Use the actual full cost of fresh particle passes.
            animationLoad.observe(cost,if(dualRateAllowed() && particleStyle())0L else interval)
        }""")
replace(r,"            smoothScroll.observe(cost,now)","            smoothScroll.observe(cost,now)\n            scrollFrameBudget.observe(baseCost,now)")
# Auto raster continues to use full actual cost on each expensive refresh
# instead of treating reused particle frames as proof of a fast raster.
replace(r,"                if(interval in 1L..250_000_000L) {","                if(dualRateAllowed() && particleStyle() && !particleFresh) { /* keep prior refresh evidence */ }\n                else if(interval in 1L..250_000_000L) {")
replace(r,"scrollBoost=${animationFrameIntervalNanos==0L} rendererId=","scrollBoost=${animationFrameIntervalNanos==0L} splitScroll=$smoothScrollPriority baseAvgMs=${baseCostTotal/1_000_000.0/renderCount.coerceAtLeast(1)} measuredFps=${if(measuredIntervalTotal>0L)measuredIntervals*1_000_000_000.0/measuredIntervalTotal else 0.0} particleRefresh=$particleFrames particleReuse=$particleReuses boostFrames=$scrollBoostFrames rendererId=")
replace(r,"            renderTotal=0;renderCount=0;renderPeak=0;shaderHits=0;shaderMisses=0","            renderTotal=0;renderCount=0;renderPeak=0;shaderHits=0;shaderMisses=0\n            baseCostTotal=0L;measuredIntervals=0;measuredIntervalTotal=0L;particleFrames=0;particleReuses=0;scrollBoostFrames=0")
t=Path(sys.argv[1])/"app/src/test/java/com/melisma/app/ui/lyrics/WordEffectsTest.kt"
replace(t,"    @Test fun softwareScrollBoostIsTransientAndCostLimited() {","""    @Test fun dualRateParticleCadenceAndSeekInvalidation() {
        assertEquals(60_000_000L,dualRateParticleInterval(60_000_000L,false))
        assertEquals(100_000_000L,dualRateParticleInterval(60_000_000L,true))
        assertFalse(refreshParticleLayer(1016_000_000L,1000_000_000L,1016,1000,100_000_000L,false))
        assertTrue(refreshParticleLayer(1100_000_000L,1000_000_000L,1100,1000,100_000_000L,false))
        assertTrue(refreshParticleLayer(1016_000_000L,1000_000_000L,800,1000,100_000_000L,false))
        assertTrue(refreshParticleLayer(1016_000_000L,1000_000_000L,1500,1000,100_000_000L,false))
        assertTrue(refreshParticleLayer(1016_000_000L,1000_000_000L,1016,1000,100_000_000L,true))
        val budget=ScrollFrameBudget()
        budget.observe(8_000_000L,1000L)
        assertTrue(budget.canBoost(1000L))
        repeat(3){budget.observe(15_000_000L,1016L+it*16L)}
        assertFalse(budget.canBoost(1100L))
        repeat(30){budget.observe(7_000_000L,1200L+it*100L)}
        assertTrue(budget.canBoost(4200L))
    }

    @Test fun softwareScrollBoostIsTransientAndCostLimited() {""")
print("v2.8.52: independent scroll/effect cadence, bounded particle reuse and measured frame diagnostics.")
