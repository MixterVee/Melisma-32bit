#!/usr/bin/env python3
"""v2.8.51: five word transforms, persistent favourites and quick toolbar cycling."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app"
def replace(file,old,new,count=1):
    s=file.read_text(encoding="utf-8")
    if s.count(old)!=count: raise RuntimeError(f"{file}: expected {count} matches, got {s.count(old)}: {old[:120]}")
    file.write_text(s.replace(old,new),encoding="utf-8")
s=root/"settings/SettingsStore.kt"
replace(s,'    RAINBOW("Rainbow"),','''    RAINBOW("Rainbow"),
    SPIN("Spin"),
    SWIVEL("Swivel"),
    SQUEEZE("Squeeze"),
    ROCK("Rock"),
    FLIP("Flip"),
    RANDOM_FAVOURITES("Random favourites"),
'''.rstrip())
replace(s,"enum class TextAnimationStyle(",'''internal fun WordEffect.canFavourite():Boolean =
    this != WordEffect.RANDOM && this != WordEffect.RANDOM_FAVOURITES

enum class TextAnimationStyle(''')
replace(s,"    val wordEffect: WordEffect = WordEffect.ENLARGEMENT,","    val wordEffect: WordEffect = WordEffect.ENLARGEMENT,\n    val favouriteWordEffects: Set<WordEffect> = emptySet(),")
replace(s,"        wordEffect = prefs.enum(KEY_WORD_EFFECT, WordEffect.ENLARGEMENT),",'''        wordEffect = prefs.enum(KEY_WORD_EFFECT, WordEffect.ENLARGEMENT),
        favouriteWordEffects = prefs.getStringSet(KEY_FAVOURITE_WORD_EFFECTS,null).orEmpty().let { saved ->
            WordEffect.entries.filter { it.canFavourite() && it.name in saved }.toSet()
        },''')
replace(s,"    fun setWordEffect(effect: WordEffect) = edit { putString(KEY_WORD_EFFECT, effect.name) }",'''    fun setWordEffect(effect: WordEffect) = edit { putString(KEY_WORD_EFFECT, effect.name) }

    fun setFavouriteWordEffect(effect:WordEffect,enabled:Boolean) {
        if(!effect.canFavourite())return
        edit {
            val updated=if(enabled)current.favouriteWordEffects+effect else current.favouriteWordEffects-effect
            putStringSet(KEY_FAVOURITE_WORD_EFFECTS,updated.map { it.name }.toSet())
        }
    }''')
replace(s,'        const val KEY_WORD_EFFECT = "word_effect"','        const val KEY_WORD_EFFECT = "word_effect"\n        const val KEY_FAVOURITE_WORD_EFFECTS = "favourite_word_effects"')
w=root/"ui/lyrics/WordEffects.kt"
replace(w,"import com.melisma.app.settings.WordEffect","import com.melisma.app.settings.WordEffect\nimport com.melisma.app.settings.canFavourite")
replace(w,"WordEffect.SMOKE, WordEffect.RAINBOW, WordEffect.OUTLINED)","WordEffect.SMOKE, WordEffect.SPIN, WordEffect.SWIVEL, WordEffect.SQUEEZE, WordEffect.ROCK, WordEffect.FLIP, WordEffect.RAINBOW, WordEffect.OUTLINED)")
replace(w,'''    fun resolve(setting: WordEffect, track: String): WordEffect {
        if (setting != WordEffect.RANDOM) return setting
        if (key != track) {
            val candidates = if (key == null) pool else pool.filter { it != selected }
            selected = candidates[next(candidates.size)]
            key = track
        }
        return selected
    }''','''    private var previousMode=WordEffect.RANDOM
    private var previousFavourites:Set<WordEffect> = emptySet()

    fun resolve(setting:WordEffect,track:String,favourites:Set<WordEffect> = emptySet()):WordEffect {
        if(setting!=WordEffect.RANDOM && setting!=WordEffect.RANDOM_FAVOURITES)return setting
        val favouriteMode=setting==WordEffect.RANDOM_FAVOURITES
        if(key!=track || previousMode!=setting || (favouriteMode && previousFavourites!=favourites)) {
            val available=if(favouriteMode)WordEffect.entries.filter { it.canFavourite() && it in favourites } else pool
            val candidates=if(available.size>1 && key!=null)available.filter { it!=selected } else available
            selected=if(candidates.isEmpty())WordEffect.ENLARGEMENT else candidates[next(candidates.size)]
            key=track
            previousMode=setting
            previousFavourites=if(favouriteMode)favourites else emptySet()
        }
        return selected
    }''')
replace(w,"internal val sharedWordEffectPicker = WordEffectPicker()",'''internal val sharedWordEffectPicker = WordEffectPicker()

internal fun nextFavouriteEffect(current:WordEffect,favourites:Set<WordEffect>):WordEffect? {
    val ordered=WordEffect.entries.filter { it.canFavourite() && it in favourites }
    if(ordered.isEmpty())return null
    return ordered[(ordered.indexOf(current)+1)%ordered.size]
}

internal fun isRotationEffect(effect:WordEffect):Boolean =
    effect==WordEffect.SPIN || effect==WordEffect.SWIVEL || effect==WordEffect.SQUEEZE ||
        effect==WordEffect.ROCK || effect==WordEffect.FLIP

internal fun rotationProgress(position:Int,start:Int,end:Int):Float {
    val duration=end.toLong()-start.toLong()
    if(duration<140L)return 0f
    val elapsed=position.toLong()-start.toLong()
    return (elapsed.toFloat()/minOf(duration,650L)).coerceIn(0f,1f)
}
internal fun rotationAngle(effect:WordEffect,t:Float,duration:Long):Float {
    if(t<=0f || t>=1f || duration<140L)return 0f
    val ease=t*t*(3f-2f*t)
    val pulse=kotlin.math.sin(Math.PI.toFloat()*t)
    val wave=kotlin.math.sin(2f*Math.PI.toFloat()*t)
    return when(effect) {
        WordEffect.SPIN -> if(duration>=480L)360f*ease else 20f*wave
        WordEffect.SWIVEL -> 55f*wave
        WordEffect.ROCK -> 13f*wave
        WordEffect.FLIP -> if(duration>=480L)360f*ease else 45f*pulse
        else -> 0f
    }
}
internal fun squeezeScale(t:Float):Float {
    val pulse=kotlin.math.sin(Math.PI.toFloat()*t.coerceIn(0f,1f))
    return 1f-0.38f*pulse*pulse
}''')
view=root/"ui/lyrics/LyricsView.kt"
replace(view,'animationTrackKey ?: "unidentified")','animationTrackKey ?: "unidentified", settings.favouriteWordEffects)',2)
r=root/"ui/lyrics/LyricsRenderer.kt"
replace(r,"wordEffect != WordEffect.ENLARGEMENT && wordEffect != WordEffect.RAINBOW) {","wordEffect != WordEffect.ENLARGEMENT && wordEffect != WordEffect.RAINBOW && !isRotationEffect(wordEffect)) {")
replace(r,"    private val rainbowFill=RainbowFill()",'''    private val rainbowFill=RainbowFill()
    private val wordCamera by lazy { android.graphics.Camera().apply { setLocation(0f,0f,-20f) } }
    private val wordMatrix by lazy { android.graphics.Matrix() }

    private fun applyWordRotation(canvas:Canvas,unit:PlacedUnit,fontSize:Float,positionMs:Int) {
        val t=rotationProgress(positionMs,unit.startMs,unit.endMs)
        if(t<=0f || t>=1f)return
        val duration=unit.endMs.toLong()-unit.startMs.toLong()
        val x=unit.centerX
        val y=unit.baseline-fontSize*0.32f
        val angle=rotationAngle(wordEffect,t,duration)
        when(wordEffect) {
            WordEffect.SQUEEZE -> canvas.scale(squeezeScale(t),1f,x,y)
            WordEffect.ROCK -> canvas.rotate(angle,x,y)
            WordEffect.SPIN -> {
                // Keep long rotating words within a modest vertical envelope.
                val rad=angle*Math.PI.toFloat()/180f
                val h=kotlin.math.abs(kotlin.math.sin(rad))*unit.width+
                    kotlin.math.abs(kotlin.math.cos(rad))*fontSize
                val fit=(fontSize*1.45f/h.coerceAtLeast(1f)).coerceAtMost(1f)
                canvas.scale(fit,fit,x,y)
                canvas.rotate(angle,x,y)
            }
            WordEffect.SWIVEL,WordEffect.FLIP -> {
                wordCamera.save()
                if(wordEffect==WordEffect.SWIVEL)wordCamera.rotateY(angle)
                else wordCamera.rotateX(angle)
                wordCamera.getMatrix(wordMatrix)
                wordCamera.restore()
                wordMatrix.preTranslate(-x,-y)
                wordMatrix.postTranslate(x,y)
                canvas.concat(wordMatrix)
            }
            else -> Unit
        }
    }''')
replace(r,'''        if (unit.letters != null && !rainbow) {''','''        val rotating=isRotationEffect(wordEffect) && layout.document.kind==LyricsKind.SYLLABLE
        if(rotating && state==LyricsAnim.State.ACTIVE)applyWordRotation(canvas,unit,fontSize,positionMs)
        if (unit.letters != null && !rainbow && !rotating) {''')
# Only the new transform effects skip their own extra glow pass.
# The previously stabilized enlargement and Rainbow retain their behavior.
source=r.read_text(encoding="utf-8")
start=source.index("    private fun drawActiveUnit(")
end=source.index("    private fun drawEmphasisLetters(",start)
chunk=source[start:end]
assert chunk.count("if (!rainbow) applyGlow(")==1
chunk=chunk.replace("if (!rainbow) applyGlow(","if (!rainbow && !rotating) applyGlow(")
r.write_text(source[:start]+chunk+source[end:],encoding="utf-8")
sheet=root/"ui/SettingsSheet.kt"
replace(sheet,"import com.melisma.app.settings.WordEffect","import com.melisma.app.settings.WordEffect\nimport com.melisma.app.settings.canFavourite")
source=sheet.read_text(encoding="utf-8")
start=source.index('                ChipGroup(\n                    label = "Animation style",')
# Replace ONLY the animation selection chip group. All later-added renderer,
# resolution, quality and diagnostic controls must remain in the menu.
import re
match=re.search(r'(?m)^                \)\s*$',source[start:])
if match is None:raise RuntimeError("Animation style chip group end not found")
end=start+match.end()
assert "store.setWordEffect(it)" in source[start:end]
assert "setLyricRenderMode" not in source[start:end]
source=source[:start]+"                FavouriteAnimationPicker(settings,store,accent)\n"+source[end:]
# Ensure later additions were not lost before writing the settings sheet.
for callback in ("setAnimationQuality","setDiagnosticFlatLyrics","setLyricRenderMode","setSoftwareRasterResolution"):
    if "store."+callback+"(" not in source:raise RuntimeError("Missing animation settings control: "+callback)
source+='''
/** Compact list with distinct, D-pad focusable effect and star controls. */
@Composable
private fun FavouriteAnimationPicker(settings:Settings,store:SettingsStore,accent:Color) {
    var favouritesOnly by remember { mutableStateOf(false) }
    val favourites=settings.favouriteWordEffects
    Text("Animation style",color=Color.White,fontSize=14.sp,fontWeight=FontWeight.Medium)
    Hint("Selected: "+settings.wordEffect.label+"  •  "+favourites.size+" favourites")
    ChipGroup(
        label="Show",
        options=listOf(false to "All effects",true to "Favourites"),
        selected=favouritesOnly,
        accent=accent,
        onSelect={ favouritesOnly=it },
    )
    ChipGroup(
        label="Automatic selection",
        options=listOf(WordEffect.RANDOM,WordEffect.RANDOM_FAVOURITES).map { it to it.label },
        selected=settings.wordEffect,
        accent=accent,
        onSelect={ store.setWordEffect(it) },
    )
    if(favourites.isEmpty())Hint("Star effects to enable Random favourites and the toolbar shortcut. With no favourites, Random favourites uses Enlargement.")
    for(effect in WordEffect.entries) {
        if(!effect.canFavourite() || (favouritesOnly && effect !in favourites))continue
        val selected=settings.wordEffect==effect
        val starred=effect in favourites
        Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.CenterVertically) {
            Row(
                Modifier.weight(1f).tvFocusOutline()
                    .clickable { store.setWordEffect(effect) }
                    .padding(horizontal=8.dp,vertical=9.dp),
                verticalAlignment=Alignment.CenterVertically,
            ) {
                Text(if(selected)"●" else "○",color=if(selected)accent else Color.White.copy(alpha=0.55f),fontSize=15.sp)
                Spacer(Modifier.width(10.dp))
                Text(effect.label,color=if(selected)accent else Color.White,fontSize=15.sp)
            }
            Box(
                Modifier.size(44.dp).tvFocusOutline()
                    .clickable { store.setFavouriteWordEffect(effect,!starred) },
                contentAlignment=Alignment.Center,
            ) {
                Text(if(starred)"★" else "☆",color=if(starred)Color(0xffffcc55) else Color.White.copy(alpha=0.65f),fontSize=25.sp)
            }
        }
    }
    Hint("Random favourites chooses a saved effect per song, avoiding consecutive repeats when possible.")
}
'''
sheet.write_text(source,encoding="utf-8")
p=root/"ui/PlayerScreen.kt"
replace(p,"                        onSettings = { showSettings = true },",'''                        onSettings = { showSettings = true },
                        onNextFavourite = if(tvMode) {{
                            val current=container.settings.current
                            val resolved=com.melisma.app.ui.lyrics.sharedWordEffectPicker.resolve(
                                current.wordEffect,snapshot.track?.correctionKey ?: "unidentified",
                                current.favouriteWordEffects
                            )
                            val next=com.melisma.app.ui.lyrics.nextFavouriteEffect(resolved,current.favouriteWordEffects)
                            if(next==null) {
                                Toast.makeText(context,"Star some animations in Settings first",Toast.LENGTH_SHORT).show()
                            } else {
                                container.settings.setWordEffect(next)
                                toolbarActivity++
                                Toast.makeText(context,next.label,Toast.LENGTH_SHORT).show()
                            }
                        }} else null,''')
replace(p,"    onSettings: () -> Unit,\n    onExit: () -> Unit,","    onSettings: () -> Unit,\n    onNextFavourite: (() -> Unit)? = null,\n    onExit: () -> Unit,")
replace(p,'                ActionChip(AppIcons.Tune, "Settings", false, accent, onSettings)','''                if(onNextFavourite!=null) {
                    LabelChip("★","Next favourite",false,accent,onNextFavourite)
                }
                ActionChip(AppIcons.Tune, "Settings", false, accent, onSettings)''')
t=Path(sys.argv[1])/"app/src/test/java/com/melisma/app/ui/lyrics/WordEffectsTest.kt"
replace(t,"assertEquals(17,WordEffect.entries.size)","assertEquals(23,WordEffect.entries.size)")
replace(t,"    @Test fun rainbowHandoffFadesWithoutAnticipatingWords() {",'''    @Test fun favouritePickerStableAndCycles() {
        val fav=setOf(WordEffect.RAINBOW,WordEffect.SPIN)
        val p=WordEffectPicker { 0 }
        assertEquals(WordEffect.RAINBOW,p.resolve(WordEffect.RANDOM_FAVOURITES,"a",fav))
        assertEquals(WordEffect.RAINBOW,p.resolve(WordEffect.RANDOM_FAVOURITES,"a",fav))
        assertEquals(WordEffect.SPIN,p.resolve(WordEffect.RANDOM_FAVOURITES,"b",fav))
        assertEquals(WordEffect.RAINBOW,p.resolve(WordEffect.RANDOM_FAVOURITES,"c",fav))
        assertEquals(WordEffect.SPIN,nextFavouriteEffect(WordEffect.RAINBOW,fav))
        assertEquals(WordEffect.RAINBOW,nextFavouriteEffect(WordEffect.SPIN,fav))
        assertNull(nextFavouriteEffect(WordEffect.SPIN,emptySet()))
        assertEquals(WordEffect.ENLARGEMENT,p.resolve(WordEffect.RANDOM_FAVOURITES,"d",emptySet()))
        assertEquals(WordEffect.SPIN,p.resolve(WordEffect.RANDOM_FAVOURITES,"e",setOf(WordEffect.SPIN)))
        assertEquals(WordEffect.SPIN,p.resolve(WordEffect.RANDOM_FAVOURITES,"f",setOf(WordEffect.SPIN)))
    }
    @Test fun wordTransformsUseBoundedPlaybackTiming() {
        assertEquals(0f,rotationProgress(999,1000,1800),0.001f)
        assertEquals(0.5f,rotationProgress(1325,1000,1800),0.001f)
        assertEquals(1f,rotationProgress(1800,1000,1800),0.001f)
        assertEquals(0f,rotationProgress(1040,1000,1080),0.001f)
        assertEquals(180f,rotationAngle(WordEffect.SPIN,0.5f,800),0.001f)
        assertEquals(180f,rotationAngle(WordEffect.FLIP,0.5f,800),0.001f)
        assertEquals(55f,rotationAngle(WordEffect.SWIVEL,0.25f,800),0.001f)
        assertEquals(0.62f,squeezeScale(0.5f),0.001f)
        assertEquals(1f,squeezeScale(1f),0.001f)
        assertEquals(0f,rotationAngle(WordEffect.SPIN,1f,800),0.001f)
        assertTrue(kotlin.math.abs(rotationAngle(WordEffect.SPIN,0.25f,200))<=20f)
    }

    @Test fun rainbowHandoffFadesWithoutAnticipatingWords() {''')
print("v2.8.51: rotation effects, persistent favourites, Random favourites and quick toolbar cycle.")
