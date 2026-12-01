#!/usr/bin/env python3
"""v2.8.48: soft playback-timed Rainbow handoffs."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app"
def replace(file,old,new,count=1):
    s=file.read_text(encoding="utf-8")
    if s.count(old)!=count: raise RuntimeError(f"{file}: expected {count} matches, got {s.count(old)}: {old[:120]}")
    file.write_text(s.replace(old,new),encoding="utf-8")
w=root/"ui/lyrics/WordEffects.kt"
replace(w,"internal const val RAINBOW_CYCLE_MS = 2400",'''internal const val RAINBOW_CYCLE_MS = 2400

// No anticipation of unsung words. Fade into the moving colour, then
// briefly let the outgoing word dissolve into its ordinary sung fill.
// Short syllables use shorter fades so their colour is still visible.
internal fun rainbowMix(positionMs:Int,startMs:Int,endMs:Int):Float {
    val duration=(endMs.toLong()-startMs.toLong()).coerceAtLeast(0L)
    if(duration==0L)return 0f
    val elapsed=positionMs.toLong()-startMs.toLong()
    if(elapsed<0L)return 0f
    val attack=(duration*0.35f).coerceIn(1f,100f)
    val release=(duration*0.60f).coerceIn(1f,140f)
    val t=if(elapsed<duration) {
        (elapsed/attack).coerceIn(0f,1f)
    } else {
        (1f-(elapsed-duration)/release).coerceIn(0f,1f)
    }
    return t*t*(3f-2f*t)
}
''')
r=root/"ui/lyrics/LyricsRenderer.kt"
source=r.read_text(encoding="utf-8")
start=source.index("    private fun drawActiveUnit(")
end=source.index("    private fun drawEmphasisLetters(",start)
chunk=source[start:end]
old='''            if (rainbow && state == LyricsAnim.State.ACTIVE && unit.width > 0f) {
                paint.color = Color.WHITE
                paint.alpha = (opacity * 255f).toInt().coerceIn(0,255)
                paint.shader = rainbowFill.shader(
                    actualBackend == "software", unit.x, unit.width, positionMs
                )
            } else {
                paint.shader = fillShader(unit, gradient, opacity)
            }'''
new='''            val mix = if (rainbow && unit.width > 0f) {
                rainbowMix(positionMs,unit.startMs,unit.endMs)
            } else 0f
            // For the brief crossfade, use normal timed lyrics underneath
            // the moving rainbow. The existing enlargement and playhead
            // remain unchanged. Fully saturated words still draw only once.
            if (mix < 0.995f) {
                paint.shader = fillShader(unit, gradient, opacity)
                if (!rainbow) applyGlow(glow, GLOW_BASE_PX, GLOW_RANGE_PX, WORD_GLOW_OPACITY, opacity, fontSize)
                canvas.drawText(unit.text, unit.x, unit.baseline, paint)
            }
            if (mix > 0.005f) {
                paint.color = Color.WHITE
                paint.alpha = (opacity * mix * 255f).toInt().coerceIn(0,255)
                paint.shader = rainbowFill.shader(
                    actualBackend == "software", unit.x, unit.width, positionMs
                )
                canvas.drawText(unit.text, unit.x, unit.baseline, paint)
            }'''
if chunk.count(old)!=1: raise RuntimeError("Rainbow fill anchor changed")
chunk=chunk.replace(old,new)
# v2.8.47's glow and single draw are now inside the new branches.
old='''            if (!rainbow) applyGlow(glow, GLOW_BASE_PX, GLOW_RANGE_PX, WORD_GLOW_OPACITY, opacity, fontSize)
            canvas.drawText(unit.text, unit.x, unit.baseline, paint)'''
# The prior stabilization patches can change the exact glow call, so
# locate the original adjacent pair rather than modifying any other path.
lines=chunk.splitlines(keepends=True)
matches=[i for i,l in enumerate(lines) if l.startswith("            if (!rainbow) applyGlow(")]
if len(matches)!=1: raise RuntimeError("Rainbow original draw anchor changed")
i=matches[0]
if not lines[i+1].strip().startswith("canvas.drawText(unit.text,"): raise RuntimeError("Rainbow draw pair changed")
# Preserve the exact existing non-Rainbow glow invocation in the new branch.
glow=lines[i].strip()
del lines[i:i+2]
chunk="".join(lines).replace("if (!rainbow) applyGlow(glow, GLOW_BASE_PX, GLOW_RANGE_PX, WORD_GLOW_OPACITY, opacity, fontSize)",glow,1)
r.write_text(source[:start]+chunk+source[end:],encoding="utf-8")
t=Path(sys.argv[1])/"app/src/test/java/com/melisma/app/ui/lyrics/WordEffectsTest.kt"
replace(t,"    @Test fun rainbowPhaseFollowsPlaybackAndWrapsSeamlessly() {",'''    @Test fun rainbowHandoffFadesWithoutAnticipatingWords() {
        assertEquals(0f,rainbowMix(999,1000,1600),0.0001f)
        assertEquals(0f,rainbowMix(1000,1000,1600),0.0001f)
        assertEquals(0.5f,rainbowMix(1050,1000,1600),0.0001f)
        assertEquals(1f,rainbowMix(1100,1000,1600),0.0001f)
        assertEquals(1f,rainbowMix(1600,1000,1600),0.0001f)
        assertEquals(0.5f,rainbowMix(1670,1000,1600),0.0001f)
        assertEquals(0f,rainbowMix(1740,1000,1600),0.0001f)
        assertEquals(1f,rainbowMix(1020,1000,1040),0.0001f)
        assertEquals(0f,rainbowMix(1064,1000,1040),0.0001f)
        assertEquals(0f,rainbowMix(1000,1000,1000),0.0001f)
    }

    @Test fun rainbowPhaseFollowsPlaybackAndWrapsSeamlessly() {''')
print("v2.8.48: softened Rainbow handoffs with adaptive attack and release.")
