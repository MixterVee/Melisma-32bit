#!/usr/bin/env python3
"""Add optional visual word effects without modifying the existing timing mode."""
from pathlib import Path
import sys
root = Path(sys.argv[1]) / "app/src/main/java/com/melisma/app"

def edit(path, pairs):
    f = root / path
    s = f.read_text(encoding="utf-8")
    for old, new, count in pairs:
        n = s.count(old)
        if n != count:
            raise RuntimeError(f"{path}: expected {count}, got {n}: {old[:100]}")
        s = s.replace(old, new)
    f.write_text(s, encoding="utf-8")

edit("settings/SettingsStore.kt", [
    ("enum class TextAnimationStyle(", '''enum class WordEffect(val label: String) {
    ENLARGEMENT("Enlargement"),
    BOUNCING_BALL("Bouncing ball"),
    UNDERLINE("Underline"),
    GLOW("Glow"),
    HIGHLIGHT_ONLY("Highlight only"),
    RANDOM("Random"),
    SOAP_BUBBLES("Soap bubbles"),
    FIREBALL("Fireball"),
    ELECTRICITY("Electricity"),
    ATOMIC_FIELD("Atomic field"),
}

enum class TextAnimationStyle(''', 1),
    ("    val textAnimationStyle: TextAnimationStyle = TextAnimationStyle.CALCULATE,", """    val textAnimationStyle: TextAnimationStyle = TextAnimationStyle.CALCULATE,
    val wordEffect: WordEffect = WordEffect.ENLARGEMENT,""", 1),
    ("        textAnimationStyle = prefs.enum(KEY_TEXT_ANIMATION, TextAnimationStyle.CALCULATE),", """        textAnimationStyle = prefs.enum(KEY_TEXT_ANIMATION, TextAnimationStyle.CALCULATE),
        wordEffect = prefs.enum(KEY_WORD_EFFECT, WordEffect.ENLARGEMENT),""", 1),
    ("    fun setTextAnimationStyle(style: TextAnimationStyle) =", """    fun setWordEffect(effect: WordEffect) = edit { putString(KEY_WORD_EFFECT, effect.name) }

    fun setTextAnimationStyle(style: TextAnimationStyle) =""", 1),
    ('        const val KEY_TEXT_ANIMATION = "text_animation_style"', '''        const val KEY_TEXT_ANIMATION = "text_animation_style"
        const val KEY_WORD_EFFECT = "word_effect"''', 1),
])
edit("ui/SettingsSheet.kt", [
    ("import com.melisma.app.settings.TextAnimationStyle", "import com.melisma.app.settings.TextAnimationStyle\nimport com.melisma.app.settings.WordEffect", 1),
    ('''                ChipGroup(
                    label = "Text animation",''', '''                ChipGroup(
                    label = "Animation style",
                    options = (WordEffect.entries.filter { it != WordEffect.RANDOM } + WordEffect.RANDOM).map { it to it.label },
                    selected = settings.wordEffect,
                    accent = accent,
                    onSelect = { store.setWordEffect(it) },
                )
                Hint("Random chooses one moving effect per song. Word effects use real syllable timings.")
                ChipGroup(
                    label = "Text animation",''', 1),
])
# Shared resolver for main display and popup. Track identity is the recording
# key already used for per-song/provider timing; source or layout changes don't reroll.
f = root / "ui/lyrics/WordEffects.kt"
f.write_text('''package com.melisma.app.ui.lyrics

import com.melisma.app.settings.WordEffect
import kotlin.random.Random
import kotlin.math.sin

internal class WordEffectPicker(private val next: (Int) -> Int = { Random.nextInt(it) }) {
    private var key: String? = null
    private var selected = WordEffect.ENLARGEMENT
    private val pool = listOf(WordEffect.ENLARGEMENT, WordEffect.BOUNCING_BALL,
        WordEffect.UNDERLINE, WordEffect.GLOW, WordEffect.SOAP_BUBBLES,
        WordEffect.FIREBALL, WordEffect.ELECTRICITY, WordEffect.ATOMIC_FIELD)

    fun resolve(setting: WordEffect, track: String): WordEffect {
        if (setting != WordEffect.RANDOM) return setting
        if (key != track) {
            val candidates = if (key == null) pool else pool.filter { it != selected }
            selected = candidates[next(candidates.size)]
            key = track
        }
        return selected
    }
}

internal val sharedWordEffectPicker = WordEffectPicker()

internal fun flameTravel(progress: Float, durationMs: Float, distanceInFonts: Float): Pair<Float, Float> {
    val travelMs = (durationMs * 0.65f).coerceIn(1f, 300f)
    val t = (progress * durationMs / travelMs).coerceIn(0f, 1f)
    val speed = distanceInFonts * 1000f / travelMs * 6f * t * (1f - t)
    val angle = -kotlin.math.atan(speed / 4f) * 180f / Math.PI.toFloat()
    return effectEase(t) to angle.coerceIn(-85f, 85f)
}

internal fun isEnergy(s: WordEffect): Boolean =
    s == WordEffect.FIREBALL || s == WordEffect.ELECTRICITY || s == WordEffect.ATOMIC_FIELD

internal fun energyHeadProgress(elapsed: Float,duration: Float): Float =
    (elapsed/duration.coerceAtLeast(1f)).coerceIn(0f,1f)

internal fun energyTransition(elapsed: Float, duration: Float): Float =
    (elapsed / (duration*0.78f).coerceIn(1f,180f)).coerceIn(0f,1f)

internal fun energyStretch(t: Float): Float =
    kotlin.math.sin(Math.PI.toFloat()*t.coerceIn(0f,1f))*0.85f

internal fun energyAngle(t: Float,duration: Float,distanceInFonts: Float): Float {
    val speed=distanceInFonts*1000f/(duration*0.78f).coerceIn(1f,180f)*6f*t*(1f-t)
    return (-kotlin.math.atan(speed/4f)*180f/Math.PI.toFloat()).coerceIn(-85f,85f)
}
internal fun energyTail(pos: Long,end: Long,next: Long): Float =
    if(pos<=end || (next>=end && next-end<=180)) 1f
    else 1f-effectEase((pos-end)/140f)

internal const val BUBBLE_LIFETIME_MS = 1800
internal const val MAX_VISIBLE_BUBBLES = 18

internal fun bubbleAge(positionMs: Int, birthMs: Int): Float {
    val elapsed = positionMs.toLong() - birthMs.toLong()
    return if (elapsed < 0 || elapsed >= BUBBLE_LIFETIME_MS) -1f
        else elapsed.toFloat() / BUBBLE_LIFETIME_MS
}

internal fun effectEase(p: Float): Float {
    val t = p.coerceIn(0f, 1f)
    return t * t * (3f - 2f * t)
}

internal fun effectLift(p: Float): Float {
    val s = sin(Math.PI * p.coerceIn(0f, 1f)).toFloat()
    return s * s
}
''', encoding="utf-8")

edit("ui/lyrics/LyricsView.kt", [
    ("    freeRead: Boolean = false,\n) {", "    freeRead: Boolean = false,\n    animationTrackKey: String? = null,\n) {", 1),
    ("            renderer.animationStyle = settings.textAnimationStyle", """            renderer.animationStyle = settings.textAnimationStyle
            renderer.wordEffect = sharedWordEffectPicker.resolve(settings.wordEffect,
                animationTrackKey ?: "unidentified")""", 1),
])
edit("ui/PlayerScreen.kt", [
    ("                        document = document,\n                        settings = settings,\n                        positionMsProvider = positionProvider,", """                        document = document,
                        settings = settings,
                        animationTrackKey = snapshot.track?.correctionKey,
                        positionMsProvider = positionProvider,""", 1),
    ("                    document = document,\n                    settings = settings,\n                    positionMsProvider = positionProvider,", """                    document = document,
                    settings = settings,
                    animationTrackKey = snapshot.track?.correctionKey,
                    positionMsProvider = positionProvider,""", 1),
])
edit("ui/lyrics/LyricsRenderer.kt", [
    ("import com.melisma.app.settings.TextAnimationStyle", "import com.melisma.app.settings.TextAnimationStyle\nimport com.melisma.app.settings.WordEffect", 1),
    ("    var layout: LyricsLayout = layout", "    var wordEffect: WordEffect = WordEffect.ENLARGEMENT\n\n    var layout: LyricsLayout = layout", 1),
    ('''            for (unit in line.units) {
                drawActiveUnit(
                    canvas, unit, paintForLine, fontSize, positionMs, delta, opacity * roleAlpha,
                )
            }''', '''            if (!lineIsWordless && wordEffect != WordEffect.ENLARGEMENT) {
                for (unit in line.units) {
                    drawEffectUnit(canvas, unit, paintForLine, fontSize, positionMs, opacity * roleAlpha)
                }
                drawWordMarker(canvas, line, fontSize, positionMs, opacity * roleAlpha)
            } else {
                for (unit in line.units) {
                    drawActiveUnit(
                        canvas, unit, paintForLine, fontSize, positionMs, delta, opacity * roleAlpha,
                    )
                }
            }''', 1),
    ('''        drawFooter(canvas)
    }''', '''        drawFooter(canvas)
        if (wordEffect == WordEffect.SOAP_BUBBLES &&
            layout.document.kind == LyricsKind.SYLLABLE && !userScrolling) {
            drawSoapBubbles(canvas, positionMs)
        }
        if (isEnergy(wordEffect) && layout.document.kind == LyricsKind.SYLLABLE &&
            !userScrolling) drawContinuousEnergy(canvas,positionMs)
    }''', 1),
    ("    private fun drawActiveUnit(", '''    // Same timed gradient and original glyph geometry, no layout/transport changes.
    private fun drawEffectUnit(
        canvas: Canvas, unit: PlacedUnit, source: Paint, fontSize: Float,
        positionMs: Int, opacity: Float,
    ) {
        val state = LyricsAnim.stateOf(positionMs, unit.startMs, unit.endMs)
        if (state != LyricsAnim.State.ACTIVE) unit.sweepStartedAt = 0L
        // Alternative word fill and markers share the authoritative playhead.
        val progress = LyricsAnim.progressOf(positionMs, unit.startMs, unit.endMs)
        val gradient = when (state) {
            LyricsAnim.State.ACTIVE -> GRADIENT_START + 120f * progress
            LyricsAnim.State.NOT_SUNG -> GRADIENT_START
            LyricsAnim.State.SUNG -> 100f
        }
        paint.reset()
        paint.isAntiAlias = true
        paint.isSubpixelText = true
        paint.textSize = source.textSize
        paint.typeface = source.typeface
        if (wordEffect == WordEffect.GLOW && state == LyricsAnim.State.ACTIVE) {
            // Hardware-independent translucent glyph outlines beneath the fill.
            val strength = 0.55f + 0.45f * effectLift(progress)
            paint.style = Paint.Style.STROKE
            paint.strokeJoin = Paint.Join.ROUND
            paint.strokeWidth = (fontSize * 0.19f).coerceAtLeast(2f)
            paint.color = Color.argb((opacity * strength * 70f).toInt().coerceIn(0, 255), 100, 215, 255)
            canvas.drawText(unit.text, unit.x, unit.baseline, paint)
            paint.strokeWidth = (fontSize * 0.10f).coerceAtLeast(1.5f)
            paint.color = Color.argb((opacity * strength * 160f).toInt().coerceIn(0, 255), 185, 240, 255)
            canvas.drawText(unit.text, unit.x, unit.baseline, paint)
            paint.style = Paint.Style.FILL
        }
        paint.color = Color.WHITE
        paint.shader = fillShader(unit, gradient, opacity)
        canvas.drawText(unit.text, unit.x, unit.baseline, paint)
        paint.shader = null
        paint.clearShadowLayer()
    }

    // Stateless, bounded overlay. No independent animation clock or particle queue.
    private fun drawSoapBubbles(canvas: Canvas, positionMs: Int) {
        if (activeIndex < 0) return
        var budget = MAX_VISIBLE_BUBBLES
        val first = (activeIndex - 6).coerceAtLeast(0)
        val last = (activeIndex + 2).coerceAtMost(layout.lines.lastIndex)
        for (lineIndex in last downTo first) {
            val line = layout.lines[lineIndex]
            if (line.isInterlude || line.startMs > positionMs ||
                positionMs.toLong() - line.endMs.toLong() >= BUBBLE_LIFETIME_MS) continue
            val font = layout.metrics.fontSizeFor(line.role)
            val top = line.top - scrollY
            for (unitIndex in line.units.indices.reversed()) {
                val unit = line.units[unitIndex]
                if (unit.text.isBlank() || unit.endMs <= unit.startMs) continue
                val duration = unit.endMs - unit.startMs
                val count = if (duration >= 450) 2 else 1
                for (part in count - 1 downTo 0) {
                    val born = unit.startMs + if (part == 0) 0 else duration / 2
                    val age = bubbleAge(positionMs, born)
                    if (age < 0f) continue
                    val seed = (lineIndex * 31 + unitIndex * 17 + part * 13) and 255
                    val direction = if (seed % 2 == 0) -1f else 1f
                    val wobble = kotlin.math.sin((age * 5f + seed * 0.1f).toDouble()).toFloat()
                    val radius = (font * (0.11f + (seed % 5) * 0.014f) *
                        (0.7f + 0.3f * effectEase(age * 5f))).coerceAtLeast(2f)
                    val x = contentLeftPx + unit.centerX +
                        direction * font * age * 0.45f + wobble * font * age * 0.15f
                    val y = top + unit.baseline - font * (0.93f + age * 1.65f)
                    if (y + radius < 0f || y - radius > viewportHeight) continue
                    val alpha = (1f - age) * (1f - age) *
                        (if (line.role == LineRole.BACKGROUND) 0.65f else 1f)
                    paint.reset()
                    paint.isAntiAlias = true
                    paint.color = Color.argb((alpha * 24f).toInt(), 165, 220, 255)
                    canvas.drawCircle(x, y, radius, paint)
                    paint.style = Paint.Style.STROKE
                    paint.strokeWidth = (radius * 0.12f).coerceAtLeast(0.9f)
                    paint.color = Color.argb((alpha * 190f).toInt(), 195, 238, 255)
                    canvas.drawCircle(x, y, radius, paint)
                    paint.color = Color.argb((alpha * 160f).toInt(), 255, 174, 232)
                    canvas.drawArc(x - radius, y - radius, x + radius, y + radius,
                        15f, 110f, false, paint)
                    paint.style = Paint.Style.FILL
                    paint.color = Color.argb((alpha * 230f).toInt(), 255, 255, 255)
                    canvas.drawCircle(x - radius * 0.35f, y - radius * 0.35f, radius * 0.18f, paint)
                    budget--
                    if (budget == 0) return
                }
            }
        }
    }

    private val energyPath = android.graphics.Path()
    // Cached unit-radius light textures: actual smooth alpha falloff, no solid discs.
    private val energyGlows by lazy {
        intArrayOf(0xffff5918.toInt(),0xffffbc57.toInt(),0xffefffff.toInt(),
            0xff259dff.toInt(),0xff84dfff.toInt()).map { c ->
            android.graphics.RadialGradient(0f,0f,1f,
                intArrayOf(c, (c and 0x00ffffff) or 0x72000000,
                    (c and 0x00ffffff) or 0x16000000, c and 0x00ffffff),
                floatArrayOf(0f,0.22f,0.57f,1f),android.graphics.Shader.TileMode.CLAMP)
        }
    }

    private data class EnergyTarget(val line:LineLayout,val unit:PlacedUnit,
                                    val font:Float,val y:Float)
    private data class EnergySample(val target:EnergyTarget,val x:Float,
                                    val alpha:Float,val speed:Float,val progress:Float)

    // Reconstruct the head and its residual trail from playback time.
    // No mutable particle simulation to reset at word/line changes or seeks.
    private fun drawContinuousEnergy(canvas:Canvas,positionMs:Int) {
        if(activeIndex<0 || activeIndex>=layout.lines.size)return
        val pos=positionMs.toLong()
        val targets=ArrayList<EnergyTarget>()
        for(l in (activeIndex-3).coerceAtLeast(0)..(activeIndex+1).coerceAtMost(layout.lines.lastIndex)) {
            val line=layout.lines[l]
            if(line.isInterlude || line.role==LineRole.BACKGROUND)continue
            val font=layout.metrics.fontSizeFor(line.role)
            val source=layout.metrics.paintFor(line.role)
            for(u in line.units) {
                if(u.text.isBlank() || u.endMs<=u.startMs || u.startMs>pos+180)continue
                targets.add(EnergyTarget(line,u,font,line.top-scrollY+u.baseline+
                    (source.ascent()+source.descent())*0.5f))
            }
        }
        targets.sortBy { it.unit.startMs }
        if(targets.isEmpty())return
        fun sample(whenMs:Long):EnergySample? {
            val k=targets.indexOfLast { it.unit.startMs<=whenMs }
            if(k<0)return null
            val to=targets[k]
            val next=targets.getOrNull(k+1)?.unit?.startMs?.toLong() ?: Long.MAX_VALUE
            val end=minOf(to.unit.endMs.toLong(),next).coerceAtLeast(to.unit.startMs.toLong()+1)
            val duration=(end-to.unit.startMs).coerceAtLeast(1).toFloat()
            val p=energyHeadProgress((whenMs-to.unit.startMs).toFloat(),duration)
            var fade=energyTail(whenMs,end,next)
            if(fade<=0f)return null
            var x=to.unit.x+to.unit.width*p
            val speed=if(whenMs<end)to.unit.width/to.font.coerceAtLeast(1f)*1000f/duration else 0f
            val prior=targets.getOrNull(k-1)
            if(prior!=null && prior.line.index==to.line.index &&
                abs(prior.unit.baseline-to.unit.baseline)<to.font*0.4f &&
                to.unit.startMs.toLong()-prior.unit.endMs.toLong()<=180) {
                val t=effectEase((whenMs-to.unit.startMs)/(duration*0.35f).coerceIn(1f,70f))
                val last=prior.unit.x+prior.unit.width
                x=last+(x-last)*t
            } else fade*=effectEase((whenMs-to.unit.startMs)/55f)
            return EnergySample(to,x,fade,speed,p)
        }
        val head=sample(pos)
        val particles=ArrayList<Pair<EnergySample,Float>>(11)
        for(n in 11 downTo 1) {
            val age=n*40L
            sample(pos-age)?.let { particles.add(it to age/480f) }
        }
        if(head==null && particles.isEmpty())return
        val bounds=android.graphics.RectF()
        fun include(v:EnergySample,extent:Float) {
            val f=v.target.font.coerceAtLeast(1f)
            val x=contentLeftPx+v.x
            val y=v.target.y
            bounds.union(x-f*extent,y-f*2.0f,x+f*extent,y+f*1.7f)
        }
        head?.let { include(it,3.6f) }
        for((v,_) in particles)include(v,1.7f)
        if(!bounds.intersect(contentLeftPx,0f,contentLeftPx+layout.widthPx,viewportHeight))return
        if(bounds.width()<2f || bounds.height()<2f)return
        // All particles and the head share one layer; no accumulation above 50%.
        val layer=canvas.saveLayerAlpha(bounds.left,bounds.top,bounds.right,bounds.bottom,127)
        try {
            canvas.clipRect(bounds)
            for((v,age) in particles) {
                drawEnergyAt(canvas,contentLeftPx+v.x,v.target.y,v.target.font,
                    0f,0f,positionMs,v.alpha,trailAge=age)
            }
            if(head!=null && head.alpha>0f) {
                val font=head.target.font.coerceAtLeast(1f)
                val angle=-kotlin.math.atan(head.speed/4f)*180f/Math.PI.toFloat()
                drawEnergyAt(canvas,contentLeftPx+head.x,head.target.y,font,font*2f,
                    angle,positionMs,head.alpha,intensity=0.60f+0.40f*head.progress)
            }
        } finally {canvas.restoreToCount(layer)}
    }

    private fun drawEnergyAt(canvas:Canvas,x:Float,y:Float,font:Float,width:Float,
                             angle:Float,positionMs:Int,opacity:Float,
                             trailAge:Float=-1f,intensity:Float=1f) {
        val time=positionMs/1000f
        val layer=canvas.save()
        canvas.translate(x,y)
        canvas.scale(font,font)
        paint.reset()
        paint.isAntiAlias = true
        fun tint(r:Int,g:Int,b:Int,a:Int):Int =
            Color.argb((a*opacity).toInt().coerceIn(0,255),r,g,b)
        fun glow(x:Float,y:Float,r:Float,kind:Int,a:Int) {
            if(r<=0f) return
            canvas.save()
            canvas.translate(x,y)
            canvas.scale(r,r)
            paint.style=Paint.Style.FILL
            paint.shader=energyGlows[kind]
            paint.alpha=(a*opacity).toInt().coerceIn(0,255)
            canvas.drawCircle(0f,0f,1f,paint)
            paint.shader=null
            paint.alpha=255
            canvas.restore()
        }
        fun stroke(c:Int,w:Float) {
            paint.style=Paint.Style.STROKE
            paint.strokeWidth=w
            paint.strokeCap=Paint.Cap.ROUND
            paint.strokeJoin=Paint.Join.ROUND
            paint.color=c
            canvas.drawPath(energyPath,paint)
        }
        if(trailAge>=0f) {
            val age=trailAge.coerceIn(0f,1f)
            val fade=(1f-age)*(1f-age)
            val phase=time-age*0.48f
            val drift=kotlin.math.sin(phase*13f+age*17f)*age*0.45f
            when(wordEffect) {
                WordEffect.FIREBALL -> {
                    glow(drift,-age*0.8f,0.25f+age*0.42f,0,(170*fade).toInt())
                    glow(drift*0.6f,-age*0.62f,0.12f+age*0.15f,1,(210*fade).toInt())
                    for(k in 0..2) {
                        val a=k*2.4f+phase*9f
                        glow(drift+kotlin.math.sin(a)*age*0.65f,-age*(0.5f+k*0.36f),
                            0.037f+0.025f*(1f-age),if(k==0)2 else 1,(220*fade).toInt())
                    }
                }
                WordEffect.ATOMIC_FIELD -> {
                    glow(drift,0f,0.30f+age*0.38f,3,(115*fade).toInt())
                    for(k in 0..3) {
                        val a=phase*(3f+k*0.35f)+k*1.6f
                        val px=kotlin.math.cos(a)*(0.20f+age*0.80f)
                        val py=kotlin.math.sin(a)*(0.13f+age*0.44f)
                        glow(px,py,0.10f,3,(150*fade).toInt())
                        glow(px,py,0.038f,if(k%2==0)2 else 1,(245*fade).toInt())
                    }
                }
                WordEffect.ELECTRICITY -> {
                    val a=phase*7.3f
                    energyPath.reset()
                    energyPath.moveTo(-0.22f,0f)
                    energyPath.lineTo(-0.09f,kotlin.math.sin(a)*0.20f)
                    energyPath.lineTo(0.02f,-0.04f)
                    energyPath.lineTo(0.12f,kotlin.math.cos(a)*0.23f)
                    energyPath.lineTo(0.25f,0f)
                    stroke(tint(25,120,255,(155*fade).toInt()),0.075f)
                    stroke(tint(205,245,255,(215*fade).toInt()),0.014f)
                    glow(0.12f,kotlin.math.cos(a)*0.23f,0.12f,3,(180*fade).toInt())
                }
                else -> {}
            }
            canvas.restoreToCount(layer)
            return
        }
        when(wordEffect) {
            WordEffect.FIREBALL -> {
                canvas.rotate(angle)
                val lean=abs(angle)/85f
                val length=0.85f+lean*0.85f
                // A turbulent, transparent plume. Overlapping soft puffs and
                // narrow filaments give volume without an outlined flame icon.
                for(j in 21 downTo 0) {
                    val t=j/21f
                    val wave=(kotlin.math.sin(t*8f-time*8f)+0.45f*kotlin.math.sin(t*19f+time*5f)+0.22f*kotlin.math.sin(t*37f-time*11f))*t*0.22f
                    val radius=(0.30f+0.18f*kotlin.math.sin(t*Math.PI.toFloat()))*(1f-t*0.65f)
                    glow(wave,-length*t,radius*1.55f,0,(210f*(1f-t)).toInt())
                    if(j%2==0) glow(wave*0.7f,-length*t,radius*0.76f,1,(220f*(1f-t)).toInt())
                    if(j%3==0)glow(wave+kotlin.math.sin(t*23f-time*9f)*radius*0.65f,-length*t,radius*0.95f,0,(145f*(1f-t)).toInt())
                }
                for(k in 0..1) {
                    energyPath.reset()
                    for(j in 0..12) {
                        val t=j/12f
                        val xx=(k-1)*0.08f*t+
                            kotlin.math.sin(t*13f-time*7f+k*2.1f)*t*0.15f
                        val yy=-length*t*(0.72f+k*0.12f)
                        if(j==0) energyPath.moveTo(xx,yy) else energyPath.lineTo(xx,yy)
                    }
                    stroke(tint(255,126,30,36),0.065f)
                    stroke(tint(255,215,135,90),0.018f)
                }
                glow(0f,0f,0.60f,0,205)
                glow(0f,0f,0.32f,1,255)
                glow(0f,0f,0.13f,2,255)
                for(j in 0..6) {
                    val t=(time*0.85f+j*0.157f)%1f
                    val dx=kotlin.math.sin(j*2.4f+time*3f)*t*0.34f
                    glow(dx,-length*t,0.034f+0.025f*(1f-t),1,((1f-t)*150).toInt())
                }
            }
            WordEffect.ELECTRICITY -> {
                val half=(width/font*0.54f).coerceIn(0.30f,7f)
                val tick=time*9f
                val epoch=kotlin.math.floor(tick).toInt()
                val blend=effectEase(tick-epoch)
                fun noise(seed:Int):Float {
                    var v=seed*1664525+1013904223
                    v=v xor (v ushr 16)
                    v*=224682251.toInt()
                    v=v xor (v ushr 13)
                    return (v and 65535)/32767.5f-1f
                }
                fun jitter(k:Int):Float {
                    val a=noise(epoch*131+k*37)
                    return a+(noise((epoch+1)*131+k*37)-a)*blend
                }
                // Packed arrays avoid allocating a Point object for every vertex.
                fun bolt(ax:Float,ay:Float,bx:Float,by:Float,depth:Int,seed:Int,roughness:Float):FloatArray {
                    val count=1 shl depth
                    val pts=FloatArray((count+1)*2)
                    pts[0]=ax;pts[1]=ay;pts[count*2]=bx;pts[count*2+1]=by
                    var step=count
                    var rough=roughness
                    while(step>1) {
                        var k=0
                        while(k<count) {
                            val a=k*2;val b=(k+step)*2;val m=(k+step/2)*2
                            val dx=pts[b]-pts[a];val dy=pts[b+1]-pts[a+1]
                            val z=jitter(seed+k*19+step*71)*rough
                            pts[m]=(pts[a]+pts[b])*0.5f-dy*z
                            pts[m+1]=(pts[a+1]+pts[b+1])*0.5f+dx*z
                            k+=step
                        }
                        rough*=0.84f
                        step/=2
                    }
                    return pts
                }
                fun channel(pts:FloatArray,strength:Float) {
                    energyPath.reset()
                    energyPath.moveTo(pts[0],pts[1])
                    var k=2
                    while(k<pts.size) {
                        energyPath.lineTo(pts[k],pts[k+1])
                        k+=2
                    }
                    stroke(tint(18,72,255,(92*strength).toInt()),0.22f)
                    stroke(tint(31,133,255,(190*strength).toInt()),0.092f)
                    stroke(tint(122,212,255,(255*strength).toInt()),0.036f)
                    stroke(tint(245,255,255,(255*strength).toInt()),0.012f)
                }
                val main=bolt(-half,0.05f,half,-0.10f,6,17,0.34f)
                channel(main,0.78f+intensity*0.22f)
                for(b in 0..5) {
                    val k=(6+b*10)*2
                    val ax=main[k];val ay=main[k+1]
                    val sign=if(b%2==0)-1f else 1f
                    val ex=(ax+half*jitter(500+b)*0.55f).coerceIn(-half,half)
                    val ey=sign*(0.30f+0.20f*abs(jitter(610+b)))
                    val branch=bolt(ax,ay,ex,ey,4,133+b*71,0.48f)
                    channel(branch,(0.38f+0.34f*intensity)*(0.8f+0.2f*kotlin.math.sin(time*15f+b*2.3f)))
                    val tx=branch[16];val ty=branch[17]
                    channel(bolt(tx,ty,(tx+half*0.20f*jitter(710+b)).coerceIn(-half,half),
                        ty-sign*0.24f,3,881+b*19,0.46f),0.43f)
                    glow(ex,ey,0.16f,3,155)
                    glow(ex,ey,0.045f,2,235)
                }
                for(k in 1 until 64 step 7) {
                    glow(main[k*2],main[k*2+1],0.18f,3,125)
                    glow(main[k*2],main[k*2+1],0.039f,2,210)
                }
            }
            WordEffect.ATOMIC_FIELD -> {
                // A stylized atom with volumetric light, delicate orbital arcs
                // and diffuse particles, not solid colored balls.
                glow(0f,0f,0.64f,3,220)
                for(j in 0..6) {
                    val a=j*2.39996f+time*0.7f
                    val r=0.045f+0.012f*j
                    glow(kotlin.math.cos(a)*r,kotlin.math.sin(a)*r,
                        0.105f,if(j%2==0)1 else 4,135)
                }
                glow(0f,0f,0.20f,2,255)
                for(orbit in 0..3) {
                    canvas.save()
                    canvas.rotate(orbit*47f+time*12f)
                    val rx=0.77f+orbit*0.07f
                    val ry=0.26f+orbit*0.055f
                    val phase=time*(2.4f+orbit*0.6f)+orbit*2.1f
                    // Fading orbital streaks instead of hard full ellipses.
                    for(k in 0..17) {
                        val a=phase-k*0.22f
                        val b=a-0.24f
                        energyPath.reset()
                        energyPath.moveTo(kotlin.math.cos(a)*rx,kotlin.math.sin(a)*ry)
                        energyPath.lineTo(kotlin.math.cos(b)*rx,kotlin.math.sin(b)*ry)
                        stroke(tint(255,126,63,100-k*5),0.075f)
                        stroke(tint(255,205,155,245-k*12),0.022f)
                    }
                    val ex=kotlin.math.cos(phase)*rx
                    val ey=kotlin.math.sin(phase)*ry
                    glow(ex,ey,0.26f,3,220)
                    glow(ex,ey,0.095f,2,255)
                    canvas.restore()
                }
                for(j in 0..19) {
                    val phase=time*(0.45f+j*0.025f)+j*2.39996f
                    glow(kotlin.math.cos(phase)*(0.65f+j*0.035f),
                        kotlin.math.sin(phase)*(0.20f+j*0.022f),
                        0.035f+j%3*0.014f,4,65+j%4*20)
                }
            }
            else -> {}
        }
        canvas.restoreToCount(layer)
    }

    private fun drawWordMarker(
        canvas: Canvas, line: LineLayout, fontSize: Float, positionMs: Int, opacity: Float,
    ) {
        if (isEnergy(wordEffect)) return // drawn once, after all text
        if (wordEffect != WordEffect.BOUNCING_BALL && wordEffect != WordEffect.UNDERLINE) return
        val i = line.units.indexOfFirst {
            LyricsAnim.stateOf(positionMs, it.startMs, it.endMs) == LyricsAnim.State.ACTIVE
        }
        if (i < 0) return
        val unit = line.units[i]
        val progress = LyricsAnim.progressOf(positionMs, unit.startMs, unit.endMs)
        paint.reset()
        paint.isAntiAlias = true
        paint.color = whiteWithAlpha(opacity)
        if (wordEffect == WordEffect.BOUNCING_BALL) {
            val previous = line.units.getOrNull(i - 1)
            val from = if (previous != null && abs(previous.baseline - unit.baseline) < fontSize * 0.5f)
                previous.centerX else unit.centerX
            val x = from + (unit.centerX - from) * effectEase(progress / 0.34f)
            val radius = (fontSize * 0.085f).coerceAtLeast(2f)
            val y = unit.baseline - fontSize * (0.91f + 0.23f * effectLift(progress))
            canvas.drawCircle(x, y, radius, paint)
        } else {
            val end = effectEase(progress)
            val start = (end - 0.32f).coerceAtLeast(0f)
            if (end > start) {
                paint.strokeWidth = (fontSize * 0.055f).coerceAtLeast(1.5f)
                paint.strokeCap = Paint.Cap.ROUND
                val y = unit.baseline + fontSize * 0.10f
                canvas.drawLine(unit.x + unit.width * start, y, unit.x + unit.width * end, y, paint)
            }
        }
    }

    private fun drawActiveUnit(''', 1),
])
test = Path(sys.argv[1]) / "app/src/test/java/com/melisma/app/ui/lyrics/WordEffectsTest.kt"
test.parent.mkdir(parents=True, exist_ok=True)
test.write_text('''package com.melisma.app.ui.lyrics

import com.melisma.app.settings.WordEffect
import org.junit.Assert.*
import org.junit.Test

class WordEffectsTest {
    @Test fun randomStableAndDoesNotRepeat() {
        val picker = WordEffectPicker { 0 }
        val a = picker.resolve(WordEffect.RANDOM, "one")
        assertEquals(a, picker.resolve(WordEffect.RANDOM, "one"))
        val b = picker.resolve(WordEffect.RANDOM, "two")
        assertNotEquals(a, b)
        assertEquals(WordEffect.GLOW, picker.resolve(WordEffect.GLOW, "two"))
        assertEquals(b, picker.resolve(WordEffect.RANDOM, "two"))
        assertNotEquals(WordEffect.HIGHLIGHT_ONLY, b)
    }
    @Test fun bubbleTrailUsesAbsolutePositionAndExpires() {
        assertEquals(-1f, bubbleAge(999, 1000), 0.001f)
        assertEquals(0f, bubbleAge(1000, 1000), 0.001f)
        assertEquals(0.5f, bubbleAge(1900, 1000), 0.001f)
        assertEquals(-1f, bubbleAge(2800, 1000), 0.001f)
        assertEquals(0.5f, bubbleAge(1900, 1000), 0.001f)
        assertEquals(18, MAX_VISIBLE_BUBBLES)
    }
    @Test fun randomIncludesBubbles() {
        val picker = WordEffectPicker { 4 }
        assertEquals(WordEffect.SOAP_BUBBLES, picker.resolve(WordEffect.RANDOM, "one"))
        assertNotEquals(WordEffect.SOAP_BUBBLES, picker.resolve(WordEffect.RANDOM, "two"))
        val atomic = WordEffectPicker { it - 1 }
        assertEquals(WordEffect.ATOMIC_FIELD, atomic.resolve(WordEffect.RANDOM, "one"))
    }
    @Test fun fireballTiltTracksSpeedAndRestsUpright() {
        assertEquals(0f, flameTravel(0.2f, 500f, 0f).second, 0.001f)
        assertEquals(0f, flameTravel(1f, 500f, 3f).second, 0.001f)
        assertTrue(kotlin.math.abs(flameTravel(0.3f,120f,3f).second) >
            kotlin.math.abs(flameTravel(0.3f,500f,3f).second))
    }
    @Test fun energyHeadMovesAcrossSustainedWords() {
        assertEquals(0f,energyHeadProgress(0f,1000f),0.001f)
        assertEquals(0.75f,energyHeadProgress(750f,1000f),0.001f)
        assertEquals(1f,energyHeadProgress(1500f,1000f),0.001f)
    }
    @Test fun continuousEnergyHandoffs() {
        assertEquals(0f,energyTransition(0f,200f),0.001f)
        assertEquals(1f,energyTransition(200f,200f),0.001f)
        assertTrue(energyStretch(0.5f)>0.8f)
        assertEquals(0f,energyStretch(1f),0.001f)
        assertEquals(1f,energyTail(1050,1000,1100),0.001f)
        assertEquals(0f,energyTail(1200,1000,2000),0.001f)
    }
    @Test fun motionClamped() {
        assertEquals(0f, effectEase(-1f), 0.001f)
        assertEquals(1f, effectEase(2f), 0.001f)
        assertEquals(1f, effectLift(0.5f), 0.001f)
        assertEquals(0f, effectLift(1f), 0.001f)
    }
}
''', encoding="utf-8")
print("Native Android visual word animations and saved setting patched.")
