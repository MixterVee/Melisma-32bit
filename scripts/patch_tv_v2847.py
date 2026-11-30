#!/usr/bin/env python3
"""v2.8.47: a flowing rainbow word fill on existing enlargement geometry."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app"
def replace(file,old,new,count=1):
    s=file.read_text(encoding="utf-8")
    if s.count(old)!=count: raise RuntimeError(f"{file}: expected {count} matches, got {s.count(old)}: {old[:120]}")
    file.write_text(s.replace(old,new),encoding="utf-8")
s=root/"settings/SettingsStore.kt"
replace(s,'    OUTLINED("Outlined"),','    OUTLINED("Outlined"),\n    RAINBOW("Rainbow"),')
w=root/"ui/lyrics/WordEffects.kt"
# Keep the original pool order, except insert Rainbow immediately before Outlined.
# Existing Random selection and no-repeat tests retain their expected endpoints.
replace(w,"WordEffect.SMOKE, WordEffect.OUTLINED)","WordEffect.SMOKE, WordEffect.RAINBOW, WordEffect.OUTLINED)")
replace(w,"internal val sharedWordEffectPicker = WordEffectPicker()",'''internal val sharedWordEffectPicker = WordEffectPicker()

// Song time, rather than a wall clock, keeps the gradient still on pause and
// immediately aligned after seeking. One full sweep takes 2.4 seconds.
internal const val RAINBOW_CYCLE_MS = 2400
internal fun rainbowPhase(positionMs:Int):Float =
    ((positionMs % RAINBOW_CYCLE_MS + RAINBOW_CYCLE_MS) % RAINBOW_CYCLE_MS) /
        RAINBOW_CYCLE_MS.toFloat()
''')
(root/"ui/lyrics/RainbowFill.kt").write_text('''package com.melisma.app.ui.lyrics

import android.graphics.LinearGradient
import android.graphics.Matrix
import android.graphics.Shader

/**
 * Software is an immediate bitmap canvas, so one mutable shader and matrix
 * can be reused for every glyph. Hardware can record a shader for later GPU
 * rendering; use a fixed, immutable shared phase bank there instead.
 */
internal class RainbowFill {
    private val softwareGradient by lazy {
        LinearGradient(0f,0f,1f,0f,palette,null,Shader.TileMode.REPEAT)
    }
    private val matrix by lazy { Matrix() }

    fun shader(software:Boolean,x:Float,width:Float,positionMs:Int):Shader {
        val phase=rainbowPhase(positionMs)
        if(!software) {
            return hardwarePhases[(phase*HARDWARE_STEPS).toInt().coerceIn(0,HARDWARE_STEPS-1)]
        }
        val span=width.coerceAtLeast(1f)
        matrix.setScale(span,1f)
        matrix.postTranslate(x-phase*span,0f)
        softwareGradient.setLocalMatrix(matrix)
        return softwareGradient
    }
    private companion object {
        const val HARDWARE_STEPS=48
        const val HARDWARE_SPAN=220f
        val palette=intArrayOf(
            0xffff496f.toInt(),0xffffb547.toInt(),0xfff9f35a.toInt(),
            0xff50ef9e.toInt(),0xff49cbff.toInt(),0xff8b8cff.toInt(),
            0xffdf77ff.toInt(),0xffff496f.toInt()
        )
        val hardwarePhases by lazy {
            Array(HARDWARE_STEPS) { index ->
                val start=-HARDWARE_SPAN*index/HARDWARE_STEPS
                LinearGradient(start,0f,start+HARDWARE_SPAN,0f,palette,null,Shader.TileMode.REPEAT)
            }
        }
    }
}
''',encoding="utf-8")
r=root/"ui/lyrics/LyricsRenderer.kt"
replace(r,"if (!lineIsWordless && wordEffect != WordEffect.ENLARGEMENT) {",
    "if (!lineIsWordless && wordEffect != WordEffect.ENLARGEMENT && wordEffect != WordEffect.RAINBOW) {")
replace(r,"    private fun drawActiveUnit(",'''    private val rainbowFill=RainbowFill()

    private fun drawActiveUnit(''')
# Target only the active unit path; other effects, line-timed text and
# diagnostic Highlight Only remain unmodified. Use existing word springs.
source=r.read_text(encoding="utf-8")
start=source.index("    private fun drawActiveUnit(")
end=source.index("    private fun drawEmphasisLetters(",start)
chunk=source[start:end]
old="        if (unit.letters != null) {"
if chunk.count(old)!=1: raise RuntimeError("Rainbow emphasis branch changed")
chunk=chunk.replace(old,'''        val rainbow = wordEffect == WordEffect.RAINBOW &&
            layout.document.kind == LyricsKind.SYLLABLE
        if (unit.letters != null && !rainbow) {''')
old="            paint.shader = fillShader(unit, gradient, opacity)"
if chunk.count(old)!=1: raise RuntimeError("Rainbow normal word fill changed")
chunk=chunk.replace(old,'''            if (rainbow && state == LyricsAnim.State.ACTIVE && unit.width > 0f) {
                paint.color = Color.WHITE
                paint.alpha = (opacity * 255f).toInt().coerceIn(0,255)
                paint.shader = rainbowFill.shader(
                    actualBackend == "software", unit.x, unit.width, positionMs
                )
            } else {
                paint.shader = fillShader(unit, gradient, opacity)
            }''')
# No additional glow or particle pass for Rainbow. Preserve normal highlight
# and standard inactive colours for the other timed units.
lines=chunk.splitlines(keepends=True)
matches=[i for i,l in enumerate(lines) if l.lstrip().startswith("applyGlow(glow,")]
if len(matches)!=1: raise RuntimeError("Rainbow glow anchor changed")
i=matches[0]
lines[i]=lines[i].replace("applyGlow(","if (!rainbow) applyGlow(",1)
chunk="".join(lines)
r.write_text(source[:start]+chunk+source[end:],encoding="utf-8")
t=Path(sys.argv[1])/"app/src/test/java/com/melisma/app/ui/lyrics/WordEffectsTest.kt"
replace(t,"    @Test fun randomStableAndDoesNotRepeat() {",'''    @Test fun rainbowPhaseFollowsPlaybackAndWrapsSeamlessly() {
        assertEquals(0f,rainbowPhase(0),0.0001f)
        assertEquals(0.25f,rainbowPhase(600),0.0001f)
        assertEquals(0.5f,rainbowPhase(1200),0.0001f)
        assertEquals(0f,rainbowPhase(2400),0.0001f)
        assertEquals(0.25f,rainbowPhase(3000),0.0001f)
        assertEquals(0.75f,rainbowPhase(-600),0.0001f)
        assertFalse(isEnergy(WordEffect.RAINBOW))
        assertEquals(WordEffect.RAINBOW,WordEffectPicker { it-2 }.resolve(WordEffect.RANDOM,"rainbow"))
        assertEquals(WordEffect.HIGHLIGHT_ONLY,protectedWordEffect(WordEffect.RAINBOW,true))
    }

    @Test fun randomStableAndDoesNotRepeat() {''')
replace(t,"        assertEquals(16,WordEffect.entries.size)","        assertEquals(17,WordEffect.entries.size)\n        assertEquals(16,WordEffect.RAINBOW.ordinal)")
print("v2.8.47: Rainbow word fill, playback phase, existing enlargement, bounded shaders installed.")
