#!/usr/bin/env python3
"""v2.8.50: fixed lyric viewport with floating TV auto-hide controls."""
from pathlib import Path
import sys
root=Path(sys.argv[1])/"app/src/main/java/com/melisma/app/ui"
p=root/"PlayerScreen.kt"
s=p.read_text(encoding="utf-8")
# Extract the existing transport composable once so its callbacks, focus
# requesters and phone/selection layouts do not diverge.
start=s.index("                } else if (settings.viewMode == ViewMode.LYRICS) {",s.index("val controls: @Composable () -> Unit"))
end=s.index("                if (settings.controlsPosition ==\n",start)
chunk=s[start:end]
assert "TvPlaybackControlsTransition" in chunk
col=chunk.index("                    Column(Modifier.navigationBarsPadding()) {")
wrapper_end=chunk.rindex("\n                    }")
body=chunk[col:wrapper_end]
assert body.rstrip().endswith("}") and "NowBar(" in body
s=s[:start]+'''                } else if (settings.viewMode == ViewMode.LYRICS && !floatingBottomChrome) {
                    bottomPlaybackControls()
                }

'''+s[end:]
anchor="            Column(Modifier.fillMaxSize()) {\n                if (!tvMode &&"
assert s.count(anchor)==1
s=s.replace(anchor,'''            // Overlay mode is stable for the entire clean-screen session.
            // The weighted lyric area never depends on toolbar visibility.
            val floatingBottomChrome = tvMode && settings.tvAutoHideAllControls && !selectionMode
            val bottomPlaybackControls: @Composable () -> Unit = {
'''+body+'''
            }

'''+anchor,1)
anchor='''                    com.melisma.app.settings.ControlsPosition.BOTTOM
                ) {'''
assert s.count(anchor)==1
s=s.replace(anchor,'''                    com.melisma.app.settings.ControlsPosition.BOTTOM && !floatingBottomChrome
                ) {''',1)
anchor='''            if (tvMode &&
                settings.controlsPosition == com.melisma.app.settings.ControlsPosition.TOP
            ) {'''
assert s.count(anchor)==1
s=s.replace(anchor,'''            if (floatingBottomChrome &&
                (settings.viewMode == ViewMode.LYRICS ||
                    settings.controlsPosition == com.melisma.app.settings.ControlsPosition.BOTTOM)
            ) {
                Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth()) {
                    com.melisma.app.ui.components.TvFloatingPlaybackControls(
                        visible=playbackChromeVisible
                    ) {
                        Column(
                            Modifier.fillMaxWidth().background(
                                androidx.compose.ui.graphics.Brush.verticalGradient(
                                    listOf(Color.Transparent, Color.Black.copy(alpha=0.82f))
                                )
                            )
                        ) {
                            if (settings.viewMode == ViewMode.LYRICS) bottomPlaybackControls()
                            if (settings.controlsPosition == com.melisma.app.settings.ControlsPosition.BOTTOM) {
                                Box(Modifier.navigationBarsPadding()) { controls() }
                            }
                        }
                    }
                }
            }

'''+anchor,1)
# background is present in existing PlayerScreen, but make the dependency explicit.
if "import androidx.compose.foundation.background\n" not in s:
    s=s.replace("import androidx.compose.foundation.layout.Box\n",
                "import androidx.compose.foundation.background\nimport androidx.compose.foundation.layout.Box\n",1)
assert "import androidx.compose.foundation.background\n" in s
p.write_text(s,encoding="utf-8")
q=root/"components/TvPlaybackControlsTransition.kt"
s=q.read_text(encoding="utf-8")
s += '''
/** Transitions only the overlay, never the underlying lyric viewport. */
@Composable
internal fun TvFloatingPlaybackControls(
    visible:Boolean,
    content:@Composable () -> Unit
) {
    AnimatedVisibility(
        visible=visible,
        enter=fadeIn(tween(260)) + androidx.compose.animation.slideInVertically(
            animationSpec=tween(300,easing=FastOutSlowInEasing),
            initialOffsetY={ it/5 }
        ),
        exit=fadeOut(tween(520)) + androidx.compose.animation.slideOutVertically(
            animationSpec=tween(520,easing=FastOutSlowInEasing),
            targetOffsetY={ it/5 }
        )
    ) { content() }
}
'''
q.write_text(s,encoding="utf-8")
print("v2.8.50: stable TV lyric viewport; bottom controls now fade and slide as a floating overlay.")
