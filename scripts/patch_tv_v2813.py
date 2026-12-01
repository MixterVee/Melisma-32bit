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
    COLORFUL_GAS_CLOUD("Colorful gas cloud"),
    SPARKLES("Sparkles"),
    FIREWORKS("Fireworks"),
    WARPED("Warped"),
    SMOKE("Smoke"),
    OUTLINED("Outlined"),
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
                    options = (listOf(WordEffect.RANDOM) + WordEffect.entries.filter { it != WordEffect.RANDOM }).map { it to it.label },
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
        WordEffect.FIREBALL, WordEffect.ELECTRICITY, WordEffect.ATOMIC_FIELD, WordEffect.COLORFUL_GAS_CLOUD, WordEffect.SPARKLES, WordEffect.FIREWORKS, WordEffect.WARPED, WordEffect.SMOKE, WordEffect.OUTLINED)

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
    s == WordEffect.FIREBALL || s == WordEffect.ELECTRICITY || s == WordEffect.ATOMIC_FIELD || s == WordEffect.COLORFUL_GAS_CLOUD || s == WordEffect.SPARKLES || s == WordEffect.FIREWORKS || s == WordEffect.SMOKE

internal fun warpScale(distanceInFonts:Float,time:Float):Float {
    val envelope=kotlin.math.exp(-distanceInFonts*distanceInFonts*2.2f)
    return 1f+envelope*(0.34f+0.10f*kotlin.math.sin(time*7f))
}
internal fun particleBirth(pos:Long,interval:Long,index:Int):Long =
    pos-((pos%interval+interval)%interval)-index*interval
internal fun particleAge(pos:Long,birth:Long,life:Long):Float =
    ((pos-birth).toFloat()/life.toFloat()).coerceIn(0f,1f)
internal fun particleFade(age:Float):Float {
    val t=1f-age.coerceIn(0f,1f)
    return t*t
}
internal fun energyHeadX(x:Float,left:Float,right:Float,inset:Float):Float {
    val margin=minOf(inset.coerceAtLeast(0f),((right-left)*0.5f).coerceAtLeast(0f))
    return x.coerceIn(left+margin,right-margin)
}

internal fun energyWordEligible(line:Int,owner:Int,start:Long,position:Long):Boolean = line==owner && start<=position
internal fun vocalActiveAt(position:Long,start:Long,end:Long):Boolean =
    end>start && position>=start && position<=end

// Prefer the first unfinished highlighted unit, not the most recent onset.
internal fun <T> highlightedUnitIndex(units:List<T>,position:Int,start:(T)->Int,end:(T)->Int):Int {
    val active=units.indexOfFirst { LyricsAnim.stateOf(position,start(it),end(it)) == LyricsAnim.State.ACTIVE }
    return if(active>=0) active else units.indexOfLast { start(it)<=position }
}

internal fun highlightUnitProgress(position:Int,start:Int,end:Int):Float =
    LyricsAnim.progressOf(position,start,end)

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
    ("        val renderer = remember { LyricsRenderer(layout) }", """        val animationContext = androidx.compose.ui.platform.LocalContext.current
        val renderer = remember { LyricsRenderer(layout) }
        SideEffect { renderer.animationLogFile = java.io.File(animationContext.filesDir,"animation-startup.log") }""", 1),
    ("    freeRead: Boolean = false,\n) {", "    freeRead: Boolean = false,\n    animationTrackKey: String? = null,\n) {", 1),
    ("            renderer.animationStyle = settings.textAnimationStyle", """            renderer.animationStyle = settings.textAnimationStyle
            renderer.wordEffect = sharedWordEffectPicker.resolve(settings.wordEffect,
                animationTrackKey ?: "unidentified")""", 1),
    ("                renderer.draw(canvas.nativeCanvas, position, nanos)", """                renderer.requestedWordEffect = settings.wordEffect
                renderer.wordEffect = sharedWordEffectPicker.resolve(settings.wordEffect,
                    animationTrackKey ?: "unidentified")
                renderer.prepareEnergy()
                renderer.draw(canvas.nativeCanvas, position, nanos)""", 1),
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
        else if(isEnergy(wordEffect)) energyDiagnostic(if(userScrolling)"user scrolling" else "word timing unavailable")
        else energyDiagnostic("non-energy style")
    }''', 1),
    ("    private fun drawActiveUnit(", '''    // Same timed gradient and original glyph geometry, no layout/transport changes.
    private fun drawEffectUnit(
        canvas: Canvas, unit: PlacedUnit, source: Paint, fontSize: Float,
        positionMs: Int, opacity: Float,
    ) {
        val state = LyricsAnim.stateOf(positionMs, unit.startMs, unit.endMs)
        if (state != LyricsAnim.State.ACTIVE) unit.sweepStartedAt = 0L
        // Alternative word fill and markers share the authoritative playhead.
        val progress = highlightUnitProgress(positionMs, unit.startMs, unit.endMs)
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
        if(wordEffect==WordEffect.WARPED && state==LyricsAnim.State.ACTIVE && unit.width>0f) {
            // Slice the existing shaped text, bending it vertically around the
            // advancing highlight. No horizontal movement or layout changes.
            val edge=unit.x+unit.width*progress
            val f=fontSize.coerceAtLeast(1f)
            val taper=(minOf(progress,1f-progress)*unit.width/(f*0.32f)).coerceIn(0f,1f)
            val pivot=unit.baseline+(source.ascent()+source.descent())*0.5f
            val left=unit.x-f*0.10f
            val right=unit.x+unit.width+f*0.10f
            val slices=((right-left)/(f*0.065f)).toInt().coerceIn(8,40)
            for(i in 0 until slices) {
                val x0=left+(right-left)*i/slices
                val x1=left+(right-left)*(i+1)/slices
                val scale=1f+(warpScale(((x0+x1)*0.5f-edge)/f,positionMs/1000f)-1f)*taper
                val save=canvas.save()
                canvas.clipRect(x0,pivot-f*1.5f,x1,pivot+f*1.5f)
                canvas.scale(1f,scale,edge,pivot)
                canvas.drawText(unit.text,unit.x,unit.baseline,paint)
                canvas.restoreToCount(save)
            }
        } else {
            canvas.drawText(unit.text, unit.x, unit.baseline, paint)
        }
        paint.shader = null
        if(wordEffect==WordEffect.OUTLINED && state==LyricsAnim.State.ACTIVE && progress>0f) {
            val edge=unit.x+unit.width*progress
            val f=fontSize.coerceAtLeast(1f)
            val save=canvas.save()
            canvas.clipRect(maxOf(unit.x-f*0.04f,edge-f*1.8f),
                unit.baseline+source.ascent()-f*0.15f,edge+f*0.02f,
                unit.baseline+source.descent()+f*0.15f)
            paint.style=Paint.Style.STROKE
            paint.strokeJoin=Paint.Join.ROUND
            paint.strokeWidth=(f*0.052f).coerceAtLeast(1f)
            paint.color=Color.argb((127f*opacity).toInt().coerceIn(0,127),224,255,250)
            canvas.drawText(unit.text,unit.x,unit.baseline,paint)
            canvas.restoreToCount(save)
            paint.style=Paint.Style.FILL
        }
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
    var requestedWordEffect:WordEffect = WordEffect.ENLARGEMENT
    var animationLogFile:java.io.File?=null
    private var lastEnergyDiagnostic = ""
    private var energyLogEvents=0
    private var energyPrepared=false
    fun prepareEnergy() {
        if(energyPrepared || (!isEnergy(wordEffect) && requestedWordEffect!=WordEffect.RANDOM))return
        energyTextures.size
        energyGlows.size
        energyPrepared=true
        energyDiagnostic("energy textures initialized")
    }
    private fun energyDiagnostic(reason:String,word:Int=-1) {
        val key="$requestedWordEffect/$wordEffect/$reason/$energyPrepared"
        if(key==lastEnergyDiagnostic)return
        lastEnergyDiagnostic=key
        val message="selected=$requestedWordEffect resolved=$wordEffect line=$activeIndex word=$word texturesReady=$energyPrepared status=$reason"
        android.util.Log.i("MelismaAnimation",message)
        if(energyLogEvents>=120)return
        energyLogEvents++
        try {
            val file=animationLogFile ?: return
            if(file.exists() && file.length()>128*1024) {
                val old=java.io.File(file.parentFile,"animation-startup.log.previous")
                old.delete()
                if(!file.renameTo(old))file.delete()
            }
            file.appendText("${System.currentTimeMillis()} $message"+System.lineSeparator())
        } catch(_:java.io.IOException) { } catch(_:SecurityException) { }
    }

    private fun drawContinuousEnergy(canvas:Canvas,positionMs:Int) {
        if(activeIndex<0 || activeIndex>=layout.lines.size){energyDiagnostic("awaiting active lyric");return}
        val pos=positionMs.toLong()
        val smoke=wordEffect==WordEffect.SMOKE
        val gas=wordEffect==WordEffect.COLORFUL_GAS_CLOUD
        val sparkle=wordEffect==WordEffect.SPARKLES
        val fireworks=wordEffect==WordEffect.FIREWORKS
        val emitted=sparkle||fireworks||smoke
        val count=if(fireworks)3 else if(sparkle)11 else if(smoke)19 else if(gas)18 else 11
        val step=if(fireworks)480L else if(sparkle)40L else if(smoke)85L else if(gas)65L else 40L
        val lifetime=if(fireworks)1450L else if(sparkle)440L else if(smoke)1650L else (count+1)*step
        val candidates=layout.lines.filter { line ->
            !line.isInterlude && line.units.isNotEmpty() &&
                line.startMs.toLong()<=pos &&
                line.endMs.toLong()>=pos-lifetime &&
                line.top-scrollY+line.height>=-layout.metrics.lineHeightPx &&
                line.top-scrollY<=viewportHeight+layout.metrics.lineHeightPx
        }
        // Scroll focus is not vocal ownership. The original lyric renderer
        // lights each independent time interval, including backing vocals.
        fun ownersAt(whenMs:Long):List<LineLayout> =
            candidates.filter { vocalActiveAt(whenMs,it.startMs.toLong(),it.endMs.toLong()) }
                .sortedWith(compareBy<LineLayout> { it.role==LineRole.BACKGROUND }
                    .thenByDescending { it.startMs }).take(2)
        val currentOwners=ownersAt(pos)
        val targets=ArrayList<EnergyTarget>()
        for(line in candidates) {
            val font=layout.metrics.fontSizeFor(line.role)
            val source=layout.metrics.paintFor(line.role)
            for(u in line.units) {
                if(u.text.isBlank() || u.endMs<=u.startMs)continue
                targets.add(EnergyTarget(line,u,font,line.top-scrollY+u.baseline+
                    (source.ascent()+source.descent())*0.5f))
            }
        }
        targets.sortWith(compareBy<EnergyTarget> { it.line.index }.thenBy { it.unit.startMs })
        if(targets.isEmpty()){energyDiagnostic("no word timing");return}
        fun sample(whenMs:Long,owner:Int):EnergySample? {
            val owned=targets.filter { it.line.index==owner }
            val local=highlightedUnitIndex(owned,whenMs.toInt(),{it.unit.startMs},{it.unit.endMs})
            val selected=owned.getOrNull(local) ?: return null
            val k=targets.indexOf(selected)
            if(k<0)return null
            val to=targets[k]
            val next=targets.getOrNull(k+1)?.takeIf { it.line.index==owner }?.unit?.startMs?.toLong() ?: Long.MAX_VALUE
            val end=minOf(to.unit.endMs.toLong(),next).coerceAtLeast(to.unit.startMs.toLong()+1)
            val duration=(end-to.unit.startMs).coerceAtLeast(1).toFloat()
            val p=highlightUnitProgress(whenMs.toInt(),to.unit.startMs,to.unit.endMs)
            var fade=if(vocalActiveAt(whenMs,to.line.startMs.toLong(),to.line.endMs.toLong()))1f else energyTail(whenMs,end,next)
            if(fade<=0f)return null
            var x=to.unit.x+to.unit.width*p
            val speed=if(p<1f)to.unit.width/to.font.coerceAtLeast(1f)*1000f/(to.unit.endMs-to.unit.startMs).coerceAtLeast(1) else 0f
            val prior=targets.getOrNull(k-1)
            if(prior!=null && prior.line.index==to.line.index &&
                abs(prior.unit.baseline-to.unit.baseline)<to.font*0.4f &&
                to.unit.startMs.toLong()-prior.unit.endMs.toLong()<=180) {
                val t=effectEase((whenMs-to.unit.startMs)/(duration*0.35f).coerceIn(1f,70f))
                val last=prior.unit.x+prior.unit.width
                x=last+(x-last)*t
            } else if(to.line.role==LineRole.BACKGROUND)fade*=0.65f+0.35f*effectEase((whenMs-to.unit.startMs)/55f)
            return EnergySample(to,x,fade,speed,p)
        }
        val heads=currentOwners.mapNotNull { sample(pos,it.index) }
        energyDiagnostic(if(heads.isNotEmpty())"heads ready ${heads.size}/${currentOwners.size}" else if(currentOwners.isEmpty())"interlude or no active vocal" else "no active word geometry",
            heads.firstOrNull()?.target?.let { it.line.units.indexOf(it.unit) } ?: -1)
        data class Particle(val sample:EnergySample,val age:Float,val seed:Int)
        val particles=ArrayList<Particle>((count+1)*2)
        for(n in count downTo (if(emitted)0 else 1)) {
            val whenMs=if(emitted)particleBirth(pos,step,n) else pos-n*step
            val age=pos-whenMs
            if(whenMs<0 || age>=lifetime)continue
            for(owner in ownersAt(whenMs)) {
                sample(whenMs,owner.index)?.let {
                    val current=currentOwners.any { line -> line.index==owner.index }
                    particles.add(Particle(it.copy(alpha=it.alpha*(if(emitted||current)1f else 0.48f)),
                        if(emitted)particleAge(pos,whenMs,lifetime) else age.toFloat()/((count+1)*step).toFloat(),
                        (whenMs/step).toInt()*7919+owner.index*104729))
                }
            }
        }
        if(heads.isEmpty() && particles.isEmpty())return
        fun secondary(v:EnergySample):Boolean =
            v.target.line.role==LineRole.BACKGROUND ||
                (currentOwners.size>1 && v.target.line.index==currentOwners[1].index)
        val bounds=android.graphics.RectF()
        fun include(v:EnergySample,extent:Float) {
            val f=v.target.font.coerceAtLeast(1f)
            val x=contentLeftPx+v.x
            val y=v.target.y
            bounds.union(x-f*extent,y-f*3.0f,x+f*extent,y+f*2.6f)
        }
        for(head in heads)include(head,if(gas)4.5f else 3.6f)
        for(particle in particles)include(particle.sample,if(fireworks||smoke)3.6f else if(gas)3.3f else 2.1f)
        if(!bounds.intersect(contentLeftPx,0f,contentLeftPx+layout.widthPx,viewportHeight)){energyDiagnostic("outside viewport");return}
        if(bounds.width()<2f || bounds.height()<2f)return
        // All particles and the head share one layer; no accumulation above 50%.
        val layer=canvas.saveLayerAlpha(bounds.left,bounds.top,bounds.right,bounds.bottom,127)
        try {
            canvas.clipRect(bounds)
            for(particle in particles) {
                val v=particle.sample
                drawEnergyAt(canvas,contentLeftPx+v.x,v.target.y,
                    v.target.font*(if(secondary(v))0.78f else 1f),
                    0f,0f,positionMs,v.alpha*(if(secondary(v))0.80f else 1f),
                    trailAge=particle.age,particleSeed=particle.seed,particleSpeed=v.speed)
            }
            for(head in heads) {
                if(head.alpha<=0f)continue
                val font=(head.target.font*(if(secondary(head))0.78f else 1f)).coerceAtLeast(1f)
                val angle=-kotlin.math.atan(head.speed/4f)*180f/Math.PI.toFloat()
                var x=head.x
                var width=font*2f
                val left=head.target.unit.x
                val right=left+head.target.unit.width
                if(wordEffect==WordEffect.ELECTRICITY) {
                    width=minOf(width,head.target.unit.width)
                    x=energyHeadX(x-width*0.25f,left,right,width*0.5f)
                } else if(wordEffect==WordEffect.FIREBALL || emitted) {
                    x=energyHeadX(x,left,right,font*0.25f)
                }
                drawEnergyAt(canvas,contentLeftPx+x,head.target.y,font,width,
                    angle,positionMs,head.alpha*(if(secondary(head))0.80f else 1f),
                    intensity=0.60f+0.40f*head.progress)
            }
        } finally {canvas.restoreToCount(layer)}
        // Only Sparkles receives an extra local halo layer. 50% over the
        // original 50% is at most 75%, even with two simultaneous vocals.
        // The feathered ignition center is the sole high-opacity exception.
        if(sparkle && heads.isNotEmpty()) {
            data class Core(val x:Float,val y:Float,val radius:Float,val halo:Float,val alpha:Float)
            val cores=heads.mapNotNull { head ->
                if(head.alpha<=0f) null else {
                    val font=(head.target.font*(if(secondary(head))0.78f else 1f)).coerceAtLeast(1f)
                    val left=head.target.unit.x
                    val width=head.target.unit.width
                    val x=contentLeftPx+energyHeadX(head.x,left,left+width,font*0.25f)
                    val radius=minOf(font*0.145f,width*0.22f)
                    val halo=minOf(font*0.24f,width*0.45f)
                    if(radius<=0f || halo<=0f) null else Core(x,head.target.y,radius,halo,
                        (head.alpha*(if(secondary(head))0.80f else 1f)).coerceIn(0f,1f))
                }
            }
            if(cores.isNotEmpty()) {
                val extra=canvas.saveLayerAlpha(bounds.left,bounds.top,bounds.right,bounds.bottom,127)
                try {
                    canvas.clipRect(bounds)
                    for(v in cores) {
                        val state=canvas.save()
                        canvas.translate(v.x,v.y)
                        canvas.scale(v.halo,v.halo)
                        paint.reset()
                        paint.isAntiAlias=true
                        paint.shader=sparkIgnitionGlow
                        paint.alpha=(255*v.alpha).toInt()
                        canvas.drawCircle(0f,0f,1f,paint)
                        paint.shader=null
                        canvas.restoreToCount(state)
                    }
                } finally {canvas.restoreToCount(extra)}
                val coreClip=canvas.save()
                try {
                    canvas.clipRect(bounds)
                    paint.reset()
                    paint.isAntiAlias=true
                    for(v in cores) {
                        val phase=positionMs/1000f
                        val rx=v.radius*(0.93f+0.07f*kotlin.math.sin(phase*8.1f))
                        val ry=v.radius*(0.89f+0.11f*kotlin.math.sin(phase*5.3f+1.7f))
                        val state=canvas.save()
                        try {
                            canvas.translate(v.x,v.y)
                            canvas.scale(rx,ry)
                            paint.shader=sparkHotCore
                            paint.alpha=(255*v.alpha).toInt().coerceIn(0,255)
                            canvas.drawCircle(0f,0f,1f,paint)
                        } finally {
                            paint.shader=null
                            paint.alpha=255
                            canvas.restoreToCount(state)
                        }
                    }
                } finally {canvas.restoreToCount(coreClip)}
            }
        }
    }

    // Same center-to-edge opacity profile as the Windows hot core.
    private val sparkHotCore by lazy {
        android.graphics.RadialGradient(0f,0f,1f,
            intArrayOf(Color.WHITE,0xf7ffffff.toInt(),0xb8ffffff.toInt(),
                0x47ffffff,0x0fffffff,0x00ffffff),
            floatArrayOf(0f,0.10f,0.32f,0.57f,0.80f,1f),
            android.graphics.Shader.TileMode.CLAMP)
    }

    private val sparkIgnitionGlow by lazy {
        android.graphics.RadialGradient(0f,0f,1f,Color.WHITE,0x00ffffff,
            android.graphics.Shader.TileMode.CLAMP)
    }

    // Precomputed fractal-density sprites, shared within this renderer.
    // Each 64px image has a transparent radial envelope and textured interior.
    private val energyTextures by lazy {
        val size=64
        val palette=intArrayOf(Color.rgb(255,82,12),Color.rgb(255,216,75),
            Color.rgb(52,146,255),Color.rgb(191,69,255),Color.rgb(255,68,153),
            Color.rgb(25,223,218),Color.rgb(255,178,43),Color.rgb(110,245,94),
            Color.rgb(145,158,177),Color.rgb(214,222,231))
        fun hash(x:Int,y:Int,seed:Int):Float {
            var v=x*374761393+y*668265263+seed*1274126177
            v=(v xor (v ushr 13))*1274126177
            return (v and 65535)/65535f
        }
        fun noise(x:Float,y:Float,seed:Int):Float {
            val ix=kotlin.math.floor(x).toInt()
            val iy=kotlin.math.floor(y).toInt()
            var fx=x-ix;var fy=y-iy
            fx=fx*fx*(3f-2f*fx);fy=fy*fy*(3f-2f*fy)
            val a=hash(ix,iy,seed);val b=hash(ix+1,iy,seed)
            val c=hash(ix,iy+1,seed);val d=hash(ix+1,iy+1,seed)
            return (a+(b-a)*fx)*(1f-fy)+(c+(d-c)*fx)*fy
        }
        Array(palette.size*3) { k ->
            val col=palette[k/3];val seed=k%3+11
            val pixels=IntArray(size*size)
            for(y in 0 until size)for(x in 0 until size) {
                val u=(x+0.5f)/size*2f-1f;val v=(y+0.5f)/size*2f-1f
                val env=(1f-u*u-v*v).coerceIn(0f,1f)
                val n=0.52f*noise(u*3f+8f,v*3f+8f,seed)+
                    0.29f*noise(u*7f+19f,v*7f+19f,seed+7)+
                    0.19f*noise(u*15f+37f,v*15f+37f,seed+13)
                val density=((n-0.18f)*1.65f).coerceIn(0f,1f)
                val alpha=(255f*env*env*density).toInt()
                val hot=((n-0.60f)*1.9f).coerceIn(0f,0.65f)
                val red=Color.red(col);val green=Color.green(col);val blue=Color.blue(col)
                pixels[y*size+x]=Color.argb(alpha,(red+(255-red)*hot).toInt(),
                    (green+(255-green)*hot).toInt(),(blue+(255-blue)*hot).toInt())
            }
            android.graphics.Bitmap.createBitmap(pixels,size,size,android.graphics.Bitmap.Config.ARGB_8888)
        }
    }
    private val energyTextureRect=android.graphics.RectF()
    private val energyTexturePaint=Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)

    private fun drawEnergyAt(canvas:Canvas,x:Float,y:Float,font:Float,width:Float,
                             angle:Float,positionMs:Int,opacity:Float,
                             trailAge:Float=-1f,intensity:Float=1f,particleSeed:Int=0,particleSpeed:Float=0f) {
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
        fun puff(dx:Float,dy:Float,rx:Float,ry:Float,kind:Int,variant:Int,a:Float,rotation:Float) {
            if(a<=0f)return
            val bmp=energyTextures[kind*3+variant%3]
            energyTexturePaint.alpha=(255f*a*opacity).toInt().coerceIn(0,255)
            val state=canvas.save()
            canvas.translate(dx,dy)
            canvas.rotate(rotation)
            energyTextureRect.set(-rx,-ry,rx,ry)
            canvas.drawBitmap(bmp,null,energyTextureRect,energyTexturePaint)
            canvas.restoreToCount(state)
        }
        fun cloud(age:Float,fade:Float,phase:Float) {
            val spread=0.85f+age*1.20f
            for(k in 0..4) {
                val a=phase*1.6f+k*2.39996f+0.34f*kotlin.math.sin(phase*2.2f+k)
                val color=3+((phase*0.35f+10000f).toInt()+k)%5
                puff(kotlin.math.cos(a)*spread*0.95f,kotlin.math.sin(a)*spread*0.45f-age*0.35f,
                    spread*(0.88f+k%2*0.25f),spread*(0.42f+0.12f*kotlin.math.sin(a*1.7f)),color,k,
                    fade*0.88f,a*58f)
            }
        }
        fun stroke(c:Int,w:Float) {
            paint.style=Paint.Style.STROKE
            paint.strokeWidth=w
            paint.strokeCap=Paint.Cap.ROUND
            paint.strokeJoin=Paint.Join.ROUND
            paint.color=c
            canvas.drawPath(energyPath,paint)
        }
        fun sparkStroke(x0:Float,y0:Float,x1:Float,y1:Float,col:Int,strength:Float,thickness:Float) {
            energyPath.reset()
            energyPath.moveTo(x0,y0)
            energyPath.lineTo(x1,y1)
            val r=Color.red(col);val g=Color.green(col);val b=Color.blue(col)
            stroke(tint(r,g,b,(85*strength).toInt()),thickness*3.2f)
            stroke(tint(r,g,b,(245*strength).toInt()),thickness)
            stroke(tint(255,255,255,(255*strength).toInt()),thickness*(if(wordEffect==WordEffect.SPARKLES)0.74f else 0.52f))
        }
        fun unit(seed:Int):Float {
            var v=seed*1664525+1013904223
            v=v xor (v ushr 16)
            v*=224682251.toInt()
            v=v xor (v ushr 13)
            return (v and 65535)/65535f
        }
        if(wordEffect==WordEffect.SMOKE) {
            val age=if(trailAge<0f)0.04f else trailAge
            val fade=particleFade(age)
            val phase=if(trailAge<0f)time else particleSeed*0.001f
            for(k in 0..2) {
                val curl=phase*3f+k*2.4f+age*5f
                val drift=(kotlin.math.sin(curl)+0.42f*kotlin.math.sin(curl*2.7f))*age*0.72f
                val radius=0.28f+age*0.85f
                puff(drift-k*0.10f,-age*1.6f+kotlin.math.cos(curl)*age*0.45f,
                    radius*(1.35f+k*0.12f),radius*0.43f,8+k%2,k,
                    fade*(0.63f-k*0.08f),kotlin.math.sin(curl)*75f)
            }
            canvas.restoreToCount(layer)
            return
        }
        if(wordEffect==WordEffect.SPARKLES || wordEffect==WordEffect.FIREWORKS) {
            val firework=wordEffect==WordEffect.FIREWORKS
            if(trailAge<0f) {
                if(firework) {
                    glow(0f,0f,0.24f,2,180)
                    glow(0f,0f,0.075f,2,255)
                    paint.style=Paint.Style.FILL
                    paint.color=tint(255,255,255,255)
                    canvas.drawCircle(0f,0f,0.075f,paint)
                } else {
                    // Concentrated white nucleus and sharp glints.
                    // The shared layer still caps total opacity at 50%.
                    glow(0f,0f,0.50f,2,155)
                    glow(0f,0f,0.30f,2,255)
                    sparkStroke(-0.29f,0f,0.29f,0f,Color.WHITE,0.98f,0.034f)
                    sparkStroke(0f,-0.25f,0f,0.25f,Color.WHITE,0.98f,0.030f)
                    sparkStroke(-0.16f,-0.16f,0.16f,0.16f,Color.WHITE,0.90f,0.025f)
                    sparkStroke(-0.16f,0.16f,0.16f,-0.16f,Color.WHITE,0.90f,0.025f)
                    // Remove the solid disc from the capped base layer too.
                    glow(0f,0f,0.17f,2,255)
                }
            } else {
                val age=trailAge.coerceIn(0f,1f)
                val fade=Math.pow((1f-age).toDouble(),if(firework)1.15 else 1.05).toFloat()
                if(fade>0f) {
                    val seed=particleSeed
                    val shape=(unit(seed+17)*3.999f).toInt()
                    val rays=if(firework)if(shape==1)44 else 40 else 11
                    if(firework && age<0.20f){glow(0f,0f,0.42f*(1f-age),2,(255*(1f-age/0.20f)).toInt());glow(0f,0f,0.14f,2,(255*(1f-age/0.20f)).toInt())}
                    val palette=intArrayOf(Color.rgb(255,188,64),Color.rgb(255,85,100),
                        Color.rgb(72,176,255),Color.rgb(196,100,255),Color.rgb(85,255,175))
                    val hue=palette[(unit(seed+23)*4.999f).toInt()]
                    val extent=if(firework)1.85f/(1f+minOf(particleSpeed,12f)*0.035f) else 1.35f
                    val tau=(Math.PI*2).toFloat()
                    val rotation=unit(seed+41)*tau
                    for(k in 0 until rays) {
                        val key=seed+k*97
                        val a=if(firework)rotation+tau*k/rays+(unit(key+1)-0.5f)*(if(shape==1)0.35f else 0.95f) else unit(key+1)*tau
                        val speed=if(firework)if(shape==1)0.78f+unit(key+3)*0.22f else 0.25f+unit(key+3)*0.75f else 0.35f+unit(key+3)*0.65f
                        val cx=kotlin.math.cos(a);val cy=kotlin.math.sin(a)
                        val t0=(age-(0.10f+unit(key+15)*(if(firework)0.26f else 0.32f))).coerceAtLeast(0f)
                        val gravity=if(firework)if(shape==3)1.02f else 0.42f else 0.55f
                        fun rad(t:Float)=extent*speed*(1f-kotlin.math.exp(-2.5f*t))
                        val end=rad(age);val start=rad(t0)
                        val x1=cx*end;var y1=cy*end+gravity*age*age
                        val x0=cx*start;var y0=cy*start+gravity*t0*t0
                        if(firework && shape==2){y0*=0.55f;y1*=0.55f}
                        var strength=(0.45f+0.55f*unit(key+7))*fade*(0.8f+0.2f*kotlin.math.sin(age*25f+key%17))
                        val cooling=((age-0.55f)/0.45f).coerceIn(0f,1f)
                        val col=if(firework)hue else Color.rgb(255,255-(cooling*74).toInt(),255-(cooling*185).toInt())
                        strength=(strength*(if(firework)1.55f else 1.38f)).coerceAtMost(1f)
                        val thickness=(0.018f+0.026f*unit(key+12))*(if(firework)1.20f else 1f)
                        if(firework) {
                            val mid=(t0+age)*0.5f
                            val rm=rad(mid)
                            val mx=cx*rm
                            var my=cy*rm+gravity*mid*mid
                            if(shape==2)my*=0.55f
                            sparkStroke(x0,y0,mx,my,col,strength*0.65f,thickness*0.78f)
                            sparkStroke(mx,my,x1,y1,col,strength,thickness)
                        } else sparkStroke(x0,y0,x1,y1,col,strength,thickness)
                        if(firework && k%7==0 && age>0.28f){val q=(age-0.28f)*0.35f;sparkStroke(x1,y1,x1+q*kotlin.math.cos(a+1.2f),y1+q*kotlin.math.sin(a+1.2f),col,strength*0.70f,0.018f)}
                        if(k%3==0 || !firework) {
                            glow(x1,y1,if(firework)0.15f else 0.105f,2,(255*strength).toInt())
                            if(firework){paint.style=Paint.Style.FILL;paint.color=tint(255,255,255,(255*strength).toInt());canvas.drawCircle(x1,y1,0.032f,paint)}
                            if(k%3==0 && age>0.28f && age<0.66f) {
                                val size=0.09f*strength
                                sparkStroke(x1-size,y1,x1+size,y1,col,strength,0.014f)
                                sparkStroke(x1,y1-size,x1,y1+size,col,strength,0.014f)
                            }
                        }
                    }
                }
            }
            canvas.restoreToCount(layer)
            return
        }
        if(trailAge>=0f) {
            val age=trailAge.coerceIn(0f,1f)
            val fade=(1f-age)*(1f-age)
            val phase=time-age*0.48f
            val drift=kotlin.math.sin(phase*13f+age*17f)*age*0.45f
            when(wordEffect) {
                WordEffect.COLORFUL_GAS_CLOUD -> cloud(age,fade,phase)
                WordEffect.FIREBALL -> {
                    puff(drift,-age*0.8f,0.32f+age*0.40f,0.50f+age*0.20f,0,1,fade*0.85f,phase*40f)
                    puff(drift*0.6f,-age*0.62f,0.19f+age*0.15f,0.32f,1,2,fade*0.90f,phase*25f)
                    for(k in 0..2) {
                        val a=k*2.4f+phase*9f
                        glow(drift+kotlin.math.sin(a)*age*0.65f,-age*(0.5f+k*0.36f),
                            0.037f+0.025f*(1f-age),if(k==0)2 else 1,(220*fade).toInt())
                    }
                }
                WordEffect.ATOMIC_FIELD -> {
                    puff(drift,0f,0.35f+age*0.45f,0.30f+age*0.30f,2,1,fade*0.85f,phase*32f)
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
                val length=0.82f+lean*1.35f
                // A turbulent, transparent plume. Overlapping soft puffs and
                // narrow filaments give volume without an outlined flame icon.
                for(k in 13 downTo 0) {
                    val t=k/13f
                    val wave=(kotlin.math.sin(t*8f-time*8f)+0.45f*kotlin.math.sin(t*19f+time*5f))*t*0.20f
                    val r=(0.37f+0.18f*kotlin.math.sin(t*Math.PI.toFloat()))*(1f-t*0.72f)
                    puff(wave,-length*t,r*1.45f,r*1.8f,0,k,0.90f*(1f-t*0.75f),wave*80f)
                    if(k%2==0)puff(wave*0.6f,-length*t,r*0.85f,r*1.25f,1,k,0.95f*(1f-t),wave*40f)
                }
                puff(0f,-0.23f,0.23f,0.62f,1,2,1f,0f)
                glow(0f,0f,0.48f,1,255)
                glow(0f,0f,0.27f,2,255)
                glow(0f,0f,0.12f,2,255)
                for(tongue in 0..2){
                    val phase=time*9f+tongue*2.1f
                    val dx=kotlin.math.sin(phase)*0.21f
                    puff(dx,-0.38f-tongue*0.18f,0.16f,0.42f,1,tongue,0.95f,kotlin.math.sin(phase)*25f)
                }
                for(j in 0..10) {
                    val t=(time*0.85f+j*0.091f)%1f
                    val dx=kotlin.math.sin(j*2.4f+time*3f)*t*0.34f
                    glow(dx,-length*t,0.070f+0.050f*(1f-t),if(j%3==0)2 else 1,((1f-t)*255).toInt())
                }
            }
            WordEffect.ELECTRICITY -> {
                val half=(width/font*0.46f).coerceIn(0.06f,7f)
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
                    stroke(tint(18,72,255,(55*strength).toInt()),0.18f)
                    stroke(tint(31,133,255,(135*strength).toInt()),0.065f)
                    stroke(tint(122,212,255,(255*strength).toInt()),0.036f)
                    stroke(tint(255,255,255,(255*strength).toInt()),0.015f+0.012f*strength)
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
                    channel(branch,(0.25f+0.32f*intensity)*(0.8f+0.2f*kotlin.math.sin(time*15f+b*2.3f)))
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
            WordEffect.COLORFUL_GAS_CLOUD -> cloud(0.12f,1f,time)
            WordEffect.ATOMIC_FIELD -> {
                // A stylized atom with volumetric light, delicate orbital arcs
                // and diffuse particles, not solid colored balls.
                puff(0f,0f,1.45f,0.96f,2,2,0.95f,time*18f)
                glow(0f,0f,0.58f,3,230)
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
                        val depth=0.5f+0.5f*kotlin.math.sin(a)
                        stroke(tint(255,126,63,((100-k*5)*(0.45f+0.55f*depth)).toInt()),0.075f)
                        stroke(tint(255,225,185,((185-k*9)*(0.35f+0.65f*depth)).toInt()),0.019f)
                    }
                    val ex=kotlin.math.cos(phase)*rx
                    val ey=kotlin.math.sin(phase)*ry
                    val depthScale=0.75f+0.35f*(0.5f+0.5f*kotlin.math.sin(phase))
                    glow(ex,ey,0.30f*depthScale,3,235)
                    glow(ex,ey,0.165f*depthScale,2,255)
                    canvas.restore()
                }
                for(j in 0..31) {
                    val phase=time*(0.45f+j*0.025f)+j*2.39996f
                    glow(kotlin.math.cos(phase)*(0.65f+j*0.035f),
                        kotlin.math.sin(phase)*(0.20f+j*0.022f),
                        0.045f+j%3*0.017f,4,95+j%4*25)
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
        assertEquals(WordEffect.OUTLINED, atomic.resolve(WordEffect.RANDOM, "one"))
        assertTrue(isEnergy(WordEffect.COLORFUL_GAS_CLOUD))
    }
    @Test fun fireballTiltTracksSpeedAndRestsUpright() {
        assertEquals(0f, flameTravel(0.2f, 500f, 0f).second, 0.001f)
        assertEquals(0f, flameTravel(1f, 500f, 3f).second, 0.001f)
        assertTrue(kotlin.math.abs(flameTravel(0.3f,120f,3f).second) >
            kotlin.math.abs(flameTravel(0.3f,500f,3f).second))
    }
    @Test fun energyHeadRejectsOverlappingOlderLine() {
        assertFalse(energyWordEligible(2,3,1950,2000))
        assertTrue(energyWordEligible(3,3,1900,2000))
        assertFalse(energyWordEligible(3,3,2100,2000))
    }
    @Test fun sparklerAndFireworkTiming() {
        assertTrue(isEnergy(WordEffect.SPARKLES))
        assertTrue(isEnergy(WordEffect.FIREWORKS))
        assertEquals(1000L,particleBirth(1010L,40L,0))
        assertEquals(1000L,particleBirth(1039L,40L,0))
        assertEquals(1000L,particleBirth(1040L,40L,1))
        assertEquals(0.5f,particleAge(1250L,1000L,500L),0.001f)
        assertEquals(0f,particleFade(1f),0.001f)
    }
    @Test fun newTextAndSmokeStyles() {
        assertEquals(16,WordEffect.entries.size)
        assertEquals(12,WordEffect.FIREWORKS.ordinal)
        assertTrue(isEnergy(WordEffect.SMOKE))
        assertTrue(warpScale(0f,0f)>1.3f)
        assertEquals(1f,warpScale(4f,0f),0.001f)
    }
    @Test fun energyHeadStaysOnWord() {
        assertEquals(18f,energyHeadX(0f,10f,50f,8f),0.001f)
        assertEquals(42f,energyHeadX(60f,10f,50f,8f),0.001f)
        assertEquals(12f,energyHeadX(10f,10f,14f,8f),0.001f)
    }
    @Test fun overlappingVocalIntervalsRemainIndependent() {
        assertTrue(vocalActiveAt(1200,100,1800))
        assertTrue(vocalActiveAt(1200,900,2100))
        assertFalse(vocalActiveAt(1801,100,1800))
        assertFalse(vocalActiveAt(1200,900,900))
    }
    @Test fun highlightCursorPrefersFirstUnfinishedUnit() {
        val units=listOf(0 to 1000,500 to 1200)
        assertEquals(0,highlightedUnitIndex(units,750,{it.first},{it.second}))
        assertEquals(1,highlightedUnitIndex(units,1500,{it.first},{it.second}))
        assertEquals(0.75f,highlightUnitProgress(750,0,1000),0.001f)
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
