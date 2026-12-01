#!/usr/bin/env python3
"""v2.8.49: smooth TV playback chrome visibility without changing remote actions."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app/ui"
def replace(file,old,new,count=1):
    s=file.read_text(encoding="utf-8")
    if s.count(old)!=count: raise RuntimeError(f"{file}: expected {count} matches, got {s.count(old)}: {old[:120]}")
    file.write_text(s.replace(old,new),encoding="utf-8")
(root/"components/TvPlaybackControlsTransition.kt").write_text('''package com.melisma.app.ui.components

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment

// Expand/collapse the measured controls rather than jumping the lyric
// viewport. Compose retains exiting content only for the transition.
// The existing TV root focus handler owns all hide/reveal key actions.
@Composable
internal fun TvPlaybackControlsTransition(
    visible:Boolean,
    content:@Composable () -> Unit
) {
    AnimatedVisibility(
        visible=visible,
        enter=fadeIn(tween(220)) + expandVertically(
            animationSpec=tween(260,easing=FastOutSlowInEasing),
            expandFrom=Alignment.Bottom
        ),
        exit=fadeOut(tween(400)) + shrinkVertically(
            animationSpec=tween(420,easing=FastOutSlowInEasing),
            shrinkTowards=Alignment.Bottom
        )
    ) { content() }
}
''',encoding="utf-8")
p=root/"PlayerScreen.kt"
replace(p,"enter = fadeIn(animationSpec = tween(220)),\n        exit = fadeOut(animationSpec = tween(260)),","enter = fadeIn(animationSpec = tween(220)),\n        exit = fadeOut(animationSpec = tween(420)),")
s=p.read_text(encoding="utf-8")
start=s.index("                } else if (settings.viewMode == ViewMode.LYRICS && playbackChromeVisible) {")
end=s.index("                if (settings.controlsPosition ==\n",start)
chunk=s[start:end]
chunk=chunk.replace("settings.viewMode == ViewMode.LYRICS && playbackChromeVisible","settings.viewMode == ViewMode.LYRICS",1)
anchor="                    Column(Modifier.navigationBarsPadding()) {"
if chunk.count(anchor)!=1:raise RuntimeError("Lyrics transport container changed")
chunk=chunk.replace(anchor,'''                    com.melisma.app.ui.components.TvPlaybackControlsTransition(
                        visible=playbackChromeVisible
                    ) {
                    Column(Modifier.navigationBarsPadding()) {''',1)
close=chunk.rindex("\n                }")
chunk=chunk[:close]+"\n                    }"+chunk[close:]
s=s[:start]+chunk+s[end:]
p.write_text(s,encoding="utf-8")
replace(p,'''                        if (!tvMode || !settings.tvAutoHideAllControls ||
                            toolbarVisible || showSettings || showSyncPanel) {
                            controls()
                        }''','''                        com.melisma.app.ui.components.TvPlaybackControlsTransition(
                            visible=!tvMode || !settings.tvAutoHideAllControls ||
                                toolbarVisible || showSettings || showSyncPanel
                        ) { controls() }''')
# Cinema: animate the whole controls group together, preserving song
# title, cover, horizontal centering and existing transport eligibility.
p=root/"components/MediaPanel.kt"
s=p.read_text(encoding="utf-8")
start=s.index("            if (showPlaybackControls) ScrubBar(")
end=s.index("\n        }\n    }\n}",start)
chunk=s[start:end]
chunk=chunk.replace("if (showPlaybackControls) ScrubBar(","ScrubBar(",1)
for old in ("if (showPlaybackControls && transport.any && roomForTransport)","if (showPlaybackControls && showVolume)","if (showPlaybackControls && roomForOpen)"):
    if chunk.count(old)!=1:raise RuntimeError("Cinema guard changed: "+old)
    chunk=chunk.replace(old,old.replace("showPlaybackControls && ",""),1)
s=s[:start]+'''            TvPlaybackControlsTransition(visible=showPlaybackControls) {
                Column(
                    Modifier.fillMaxWidth(),
                    horizontalAlignment=Alignment.CenterHorizontally,
                ) {
'''+chunk+"\n                }\n            }"+s[end:]
p.write_text(s,encoding="utf-8")
print("v2.8.49: soft TV top toolbar fade, lower controls expand/retract and Cinema chrome transition.")
