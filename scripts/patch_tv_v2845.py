#!/usr/bin/env python3
"""v2.8.45: stable backing surfaces, bounded recovery, NetEase spacing alignment."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app"
def replace(file,old,new,count=1):
    s=file.read_text(encoding="utf-8")
    if s.count(old)!=count: raise RuntimeError(f"{file}: expected {count} matches, got {s.count(old)}: {old[:120]}")
    file.write_text(s.replace(old,new),encoding="utf-8")
surface=root/"ui/lyrics/LyricSurface.kt"
replace(surface,'''        if(b==null || b.width!=w || b.height!=h) {
            b=Bitmap.createBitmap(w,h,Bitmap.Config.ARGB_8888).apply { density=Bitmap.DENSITY_NONE }''','''        // A full-capacity pair avoids replacing two native allocations every
        // time TV controls change the height. Only the active rect is presented.
        if(b==null) {
            b=Bitmap.createBitmap(maxWidth,maxHeight,Bitmap.Config.ARGB_8888).apply { density=Bitmap.DENSITY_NONE }''')
replace(surface,"        target.save()\n        // Use exact pixel coordinates","        target.save()\n        target.clipRect(0f,0f,w.toFloat(),h.toFloat())\n        // Use exact pixel coordinates")
renderer=root/"ui/lyrics/LyricsRenderer.kt"
replace(renderer,"                field = value\n                activeIndex = -1","                releaseObsoleteRenderCaches()\n                field = value\n                activeIndex = -1")
replace(renderer,"    private var shaderMisses=0L",'''    private var shaderMisses=0L
    // Drop references only. A hardware display list may still own native shaders.
    internal fun releaseObsoleteRenderCaches() {
        paint.shader=null
        paint.clearShadowLayer()
        fillCache.evictAll()
    }''')
replace(renderer,"    var wordEffect: WordEffect = WordEffect.ENLARGEMENT","    var wordEffect: WordEffect = WordEffect.ENLARGEMENT\n        set(value) {\n            if(field!=value)releaseObsoleteRenderCaches()\n            field=value\n        }")
replace(root/"ui/lyrics/LyricsView.kt","                ResourceDiagnostics.rendererDetached()","                renderer.releaseObsoleteRenderCaches()\n                ResourceDiagnostics.rendererDetached()")
p=root/"ui/lyrics/ParticleRaster.kt"
replace(p,'''        if(bytes>=ABSOLUTE_LIMIT)return trip("absolute-native-192MiB")
        if(systemLow)return trip("android-low-memory")''','''        // Never render above the original emergency ceiling. On a healthy
        // roomy device with a baseline, allow ONE recovery from a moderate
        // transient overshoot. Severe, repeated, startup or low-RAM trips latch.
        if(systemLow)return trip("android-low-memory")
        if(bytes>=224L*MIB)return trip("absolute-native-224MiB")
        if(bytes>=ABSOLUTE_LIMIT) {
            val mayRecover=healthy && roomy && baseline>=0L && !recoveredOnce
            if(!tripped || !mayRecover)return trip("absolute-native-192MiB",!mayRecover)
            recoverySince=-1L; recoveryLast=-1L
            return false
        }''')
# Keep the old strict recovery conditions, including continuous 60s and one retry.
replace(p,"val recovered=healthy && roomy && baseline>=0L && bytes<=144L*MIB && bytes-baseline<=24L*MIB","val recovered=healthy && roomy && baseline>=0L && bytes<=144L*MIB && bytes-baseline<=24L*MIB")
# Restore word boundaries from matching line-timed text, never from guessing token type.
y=root/"lyrics/parse/YrcParser.kt"
replace(y,"    /** True when [raw] looks like yrc rather than plain LRC. */",'''    /**
     * Some Latin-script YRC tracks omit separators. Use the accompanying LRC
     * only if its non-whitespace text exactly matches the timed tokens and
     * line onset is close. Never split a timed token or invent punctuation.
     */
    internal fun restoreSpacing(timed: List<LyricLine>, reference: List<LyricLine>): List<LyricLine> {
        val byText=reference.filter { it.role != LineRole.INTERLUDE }
            .groupBy { it.text.filterNot(Char::isWhitespace) }
        return timed.map { line ->
            val tokens=line.syllables
            if(tokens.size<2 || tokens.none { it.partOfWord })return@map line
            val joined=tokens.joinToString("") { it.text.filterNot(Char::isWhitespace) }
            val candidates=byText[joined].orEmpty().filter {
                kotlin.math.abs(it.startMs.toLong()-line.startMs.toLong())<=1500L
            }
            val plain=candidates.map { it.text.trim().replace(Regex("\\\\s+")," ") }.distinct().singleOrNull()
                ?: return@map line
            if(plain==line.text || !plain.contains(' '))return@map line
            val boundaries=mutableSetOf<Int>()
            var offset=0
            for(c in plain) {
                if(c.isWhitespace()) { if(offset>0)boundaries.add(offset) }
                else offset++
            }
            val tokenStarts=mutableSetOf<Int>()
            offset=0
            for(token in tokens) {
                if(token.text.any(Char::isWhitespace))return@map line
                tokenStarts.add(offset)
                offset+=token.text.length
            }
            if(!tokenStarts.containsAll(boundaries))return@map line
            offset=0
            val fixed=tokens.mapIndexed { index,token ->
                val part=index>0 && offset !in boundaries
                offset+=token.text.length
                token.copy(partOfWord=part)
            }
            line.copy(text=plain,syllables=fixed,rtl=plain.isRtlText())
        }
    }

    /** True when [raw] looks like yrc rather than plain LRC. */''')
replace(root/"lyrics/provider/NeteaseProvider.kt","            lines = wordTimed","            lines = lrc?.let { YrcParser.restoreSpacing(wordTimed, LrcParser.parse(it, request.durationMs).lines) } ?: wordTimed")
t=Path(sys.argv[1])/"app/src/test/java/com/melisma/app/ui/lyrics/WordEffectsTest.kt"
replace(t,"    @Test fun warpedStartupGraceRetainsEmergencyAndRapidGrowthProtection() {",'''    @Test fun transientAbsoluteOvershootAllowsOneRecoveryOnRoomyDevice() {
        val mib=1048576L
        val b=NativeHeapBudget()
        for(i in 0..18)assertTrue(b.sample(152*mib,i*5000L,true,false,true))
        assertFalse(b.sample(196*mib,95000L,true,false,true))
        assertFalse(b.permanent)
        assertFalse(b.sample(207*mib,96000L,true,false,true))
        assertFalse(b.permanent)
        for(i in 0..119)assertFalse(b.sample(140*mib,97000L+i*500L,true,false,true))
        assertTrue(b.sample(140*mib,157000L,true,false,true))
        assertTrue(b.reducedQuality)
        assertFalse(b.sample(196*mib,157500L,true,false,true))
        assertTrue(b.permanent)
        val severe=NativeHeapBudget()
        for(i in 0..18)assertTrue(severe.sample(152*mib,i*5000L,true,false,true))
        assertFalse(severe.sample(224*mib,95000L,true,false,true))
        assertTrue(severe.permanent)
    }
    @Test fun warpedStartupGraceRetainsEmergencyAndRapidGrowthProtection() {''')
yt=Path(sys.argv[1])/"app/src/test/java/com/melisma/app/lyrics/parse/YrcParserTest.kt"
replace(yt,"    @Test\n    fun \u0060credit blocks are skipped\u0060() {",'''    @Test
    fun restoresMissingSeparatorsWithoutChangingTiming() {
        val timed=YrcParser.parse("[1000,900](1000,200,0)hel(1200,200,0)lo(1400,500,0)there")
        val ref=LrcParser.parse("[00:01.00]hello there").lines
        val fixed=YrcParser.restoreSpacing(timed,ref).single()
        assertEquals("hello there",fixed.text)
        assertEquals(listOf(false,true,false),fixed.syllables.map { it.partOfWord })
        assertEquals(timed.single().syllables.map { it.startMs to it.endMs },fixed.syllables.map { it.startMs to it.endMs })
        assertEquals(timed,YrcParser.restoreSpacing(timed,LrcParser.parse("[00:01.00]hello world").lines))
        assertEquals(timed,YrcParser.restoreSpacing(timed,LrcParser.parse("[00:20.00]hello there").lines))
    }
    @Test
    fun doesNotInventBoundariesInsideTimedTokens() {
        val timed=YrcParser.parse("[1000,900](1000,200,0)hell(1200,700,0)othere")
        assertEquals(timed,YrcParser.restoreSpacing(timed,LrcParser.parse("[00:01.00]hello there").lines))
        val cjk=YrcParser.parse("[1000,900](1000,200,0)言(1200,700,0)う")
        assertEquals(cjk,YrcParser.restoreSpacing(cjk,LrcParser.parse("[00:01.00]言う").lines))
    }
    @Test
    fun \u0060credit blocks are skipped\u0060() {''')
print("v2.8.45: reusable backing raster, renderer cache cleanup, NetEase reference alignment, bounded recovery installed.")
