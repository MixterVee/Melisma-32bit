#!/usr/bin/env python3
"""Reserve an actual separate animation lane above each timed lyric row."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app/ui/lyrics"

def edit(name,pairs):
    f=root/name
    s=f.read_text(encoding="utf-8")
    for old,new,count in pairs:
        n=s.count(old)
        if n!=count:
            raise RuntimeError(f"{name}: expected {count}, got {n}: {old[:120]}")
        s=s.replace(old,new)
    f.write_text(s,encoding="utf-8")

edit("LyricsView.kt",[
    ("        val metrics = remember(fontSizePx, settings.simpleMode, showTranslation, settings.font, tight) {", """        val resolvedEffect = sharedWordEffectPicker.resolve(settings.wordEffect,
            animationTrackKey ?: "unidentified")
        val reserveEnergyLane = resolvedEffect == com.melisma.app.settings.WordEffect.FIREBALL ||
            resolvedEffect == com.melisma.app.settings.WordEffect.ELECTRICITY ||
            resolvedEffect == com.melisma.app.settings.WordEffect.ATOMIC_FIELD
        val metrics = remember(fontSizePx, settings.simpleMode, showTranslation, settings.font, tight, reserveEnergyLane) {""",1),
    ("                compact = tight,\n            )","                compact = tight,\n                reserveEnergyLane = reserveEnergyLane,\n            )",1),
    ("""            renderer.wordEffect = sharedWordEffectPicker.resolve(settings.wordEffect,
                animationTrackKey ?: "unidentified")""","            renderer.wordEffect = resolvedEffect",1),
])
edit("LyricsLayout.kt",[
    ("    val compact: Boolean = false,\n) {","    val compact: Boolean = false,\n    val reserveEnergyLane: Boolean = false,\n) {",1),
    ('    fun key(): String = "$fontSizePx|$simpleMode|$showSecondaryLine|$fontFamily|$compact"', '''    fun energyLaneFor(role: LineRole): Float =
        if (reserveEnergyLane) fontSizeFor(role) * 1.0636364f else 0f

    fun key(): String = "$fontSizePx|$simpleMode|$showSecondaryLine|$fontFamily|$compact|$reserveEnergyLane"''',1),
    ("        val lineHeight = fontSize * 1.1818182f + rubyRoom + underRoom","        val energyLane = metrics.energyLaneFor(line.role)\n        val lineHeight = fontSize * 1.1818182f + rubyRoom + underRoom + energyLane",1),
    ("""            val baseline = rowIndex * lineHeight + rubyRoom +
                (lineHeight - rubyRoom - underRoom) * 0.78f""","""            val baseline = rowIndex * lineHeight + energyLane + rubyRoom +
                (lineHeight - energyLane - rubyRoom - underRoom) * 0.78f""",1),
    ("                        rowTop = rowIndex * lineHeight,\n                        rowHeight = lineHeight,","                        rowTop = rowIndex * lineHeight + energyLane,\n                        rowHeight = lineHeight - energyLane,",1),
    ("rubyBaseline = rowIndex * lineHeight + metrics.rubyFontSizePx * 1.05f,","rubyBaseline = rowIndex * lineHeight + energyLane + metrics.rubyFontSizePx * 1.05f,",1),
])
edit("LyricsRenderer.kt",[
    ("""        // Use the real font ascent, not a guessed baseline offset. Leave room
        // for the luminous field above the ink; only its faint halo may overlap.
        val inkTop = u.baseline + layout.metrics.paintFor(line.role).ascent()
        val clearance = when(wordEffect) {
            WordEffect.ATOMIC_FIELD -> 0.62f
            WordEffect.ELECTRICITY -> 0.27f
            else -> 0.32f
        }
        val y = inkTop-font*clearance
        val time = positionMs / 1000f
        canvas.save()
        canvas.translate(x,y)
        canvas.scale(font,font)""","""        // Same stable lane as Windows, above the actual timed row, including
        // its ruby/translation geometry. Clip all glow and particles to it.
        val lane = layout.metrics.energyLaneFor(line.role)
        if (lane <= 2f) return
        val top = u.gradientTop - lane
        val scale = lane / when(wordEffect) {
            WordEffect.ATOMIC_FIELD -> 1.95f
            WordEffect.ELECTRICITY -> 1.10f
            else -> 1.70f
        }
        val y = top + lane * (if (wordEffect == WordEffect.ATOMIC_FIELD) 0.50f else 0.78f)
        val time = positionMs / 1000f
        canvas.save()
        canvas.clipRect(0f, top + 1f, layout.widthPx, top + lane - 1f)
        canvas.translate(x,y)
        canvas.scale(scale,scale)""",1),
    ("val half=(u.width/font*0.65f).coerceIn(0.48f,2.0f)","val half=(u.width/scale*0.65f).coerceIn(0.48f,2.0f)",1),
])
print("Dedicated above-row energy lane applied to Android timed lyrics.")
