namespace MelismaLyricsViewer;

/// <summary>
/// Presentation only. Never change timestamped word/line selection to
/// implement an effect. Android enlargement remains the existing default.
/// </summary>
internal enum MelismaLyricAnimation
{
    AndroidEnlargement,
    BouncingBall,
    Underline,
    Glow,
    HighlightOnly,
    Random,
    SoapBubbles,
    Fireball,
    Electricity,
    AtomicField,
    ColorfulGasCloud,
    Sparkles,
    Fireworks,
    Warped,
    Smoke,
    Outlined,
    Rainbow, Spin, Swivel, Squeeze, Rock, Flip, RandomFavourites
}

internal sealed class RandomLyricAnimation
{
    private ulong? _epoch;
    private MelismaLyricAnimation _selected;
    private readonly Func<int, int> _next;
    internal RandomLyricAnimation(Func<int, int>? next = null) =>
        _next = next ?? (n => System.Random.Shared.Next(n));

    private MelismaLyricAnimation _mode = MelismaLyricAnimation.Random;
    private MelismaLyricAnimation[] _favourites = [];
    internal MelismaLyricAnimation Resolve(MelismaLyricAnimation setting, ulong epoch, IEnumerable<MelismaLyricAnimation>? favourites = null)
    {
        if (setting is not (MelismaLyricAnimation.Random or MelismaLyricAnimation.RandomFavourites)) return setting;
        var saved = setting == MelismaLyricAnimation.RandomFavourites ? LyricAnimationMotion.OrderedFavourites(favourites) : [];
        if (_epoch != epoch || _mode != setting || !_favourites.SequenceEqual(saved))
        {
            MelismaLyricAnimation[] pool = [MelismaLyricAnimation.AndroidEnlargement,
                MelismaLyricAnimation.BouncingBall, MelismaLyricAnimation.Underline,
                MelismaLyricAnimation.Glow, MelismaLyricAnimation.SoapBubbles,
                MelismaLyricAnimation.Fireball, MelismaLyricAnimation.Electricity, MelismaLyricAnimation.AtomicField, MelismaLyricAnimation.ColorfulGasCloud, MelismaLyricAnimation.Sparkles, MelismaLyricAnimation.Fireworks, MelismaLyricAnimation.Warped, MelismaLyricAnimation.Smoke, MelismaLyricAnimation.Spin, MelismaLyricAnimation.Swivel, MelismaLyricAnimation.Squeeze, MelismaLyricAnimation.Rock, MelismaLyricAnimation.Flip, MelismaLyricAnimation.Rainbow, MelismaLyricAnimation.Outlined];
            if (setting == MelismaLyricAnimation.RandomFavourites) pool = saved;
            if (_epoch.HasValue && pool.Length > 1) pool = pool.Where(x => x != _selected).ToArray();
            _selected = pool.Length == 0 ? MelismaLyricAnimation.AndroidEnlargement : pool[_next(pool.Length)];
            _epoch = epoch; _mode = setting; _favourites = saved;
        }
        return _selected;
    }
}

internal static class LyricAnimationMotion
{
    private static float Smooth(float progress)
    {
        float t = Math.Clamp(progress, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // The ball sits over the active word, travels smoothly from the previous
    // word during the first third, then rises and lands once per sung word.
    internal static float BallTravel(float progress) =>
        Smooth(progress / 0.34f);

    // Y lift is positive in screen-independent units (rendering subtracts it).
    // Exactly zero at word onset and end so the ball lands cleanly.
    internal static float BallLift(float progress) =>
        MathF.Sin(MathF.PI * Math.Clamp(progress, 0f, 1f)) *
        MathF.Sin(MathF.PI * Math.Clamp(progress, 0f, 1f));

    // Word-following underline draws a 32%-word-wide indicator. Clamping
    // allows it to appear and disappear without drawing outside the word.
    internal static (float Start, float End) Underline(float progress)
    {
        float end = Smooth(progress);
        return (Math.Max(0f, end - 0.32f), end);
    }

    // A glow grows and recedes around its original word. No re-layout.
    internal static float Glow(float progress) =>
        0.32f + 0.68f * BallLift(progress);

    internal static (float Travel,float Angle) FlameTravel(float progress,float durationMs,float distanceInFonts)
    {
        float travelMs=Math.Clamp(durationMs*0.65f,1f,300f);
        float t=Math.Clamp(progress*durationMs/travelMs,0f,1f);
        float speed=distanceInFonts*1000f/travelMs*6f*t*(1f-t);
        return (Smooth(t),Math.Clamp(-MathF.Atan(speed/4f)*180f/MathF.PI,-85f,85f));
    }

    internal static bool IsEnergy(MelismaLyricAnimation s) =>
        s is MelismaLyricAnimation.Fireball or MelismaLyricAnimation.Electricity or MelismaLyricAnimation.AtomicField or MelismaLyricAnimation.ColorfulGasCloud or MelismaLyricAnimation.Sparkles or MelismaLyricAnimation.Fireworks or MelismaLyricAnimation.Smoke;
    // Both the cyan fill and the energy head consume this exact cursor.
    internal readonly record struct HighlightCursor(int Word,float Progress,float Characters);
    internal static HighlightCursor HighlightAt<T>(IReadOnlyList<T> words,long pos,bool smooth,
        Func<T,long> start,Func<T,long> end,Func<T,int> length)
    {
        int current=-1;float p=0,chars=0;
        for(int i=0;i<words.Count;i++)
        {
            T w=words[i];long at=start(w),until=end(w);
            if(pos<at)break;
            current=i;
            p=smooth && until>at?Math.Clamp((pos-at)/(float)(until-at),0,1):1;
            chars+=length(w)*p;
            if(p<1)break;
        }
        return new(current,p,chars);
    }
    // A secondary line needs actual timed evidence. Onset-only sources
    // cannot establish an overlapping vocal and keep single-line playback.
    internal static bool ExplicitVocalAt<T>(IReadOnlyList<T>? words,long pos,
        Func<T,long> start,Func<T,long> end) =>
        words!=null && words.Any(w=>end(w)>start(w) && start(w)<=pos && pos<end(w));

    // Keep the luminous head on the measured glyphs, with a soft trail free
    // to extend behind it. Short words use a proportional inset.
    // Fixed emission times, independent of repaint frequency. Reconstruct
    // particles at the same source position after a pause or seek.
    internal static float WarpScale(float distanceInFonts,float time)
    {
        float envelope=MathF.Exp(-distanceInFonts*distanceInFonts*2.2f);
        return 1f+envelope*(0.34f+0.10f*MathF.Sin(time*7f));
    }
    internal static long ParticleBirth(long pos,int interval,int index) =>
        pos - ((pos % interval + interval) % interval) - index*(long)interval;
    internal static float ParticleAge(long pos,long birth,int life) =>
        Math.Clamp((pos-birth)/(float)life,0f,1f);
    internal static float ParticleFade(float age) =>
        (1f-Math.Clamp(age,0f,1f))*(1f-Math.Clamp(age,0f,1f));
    internal static float EnergyHeadX(float x,float left,float right,float inset)
    {
        float margin=Math.Min(Math.Max(0,inset),Math.Max(0,(right-left)*0.5f));
        return Math.Clamp(x,left+margin,right-margin);
    }

    internal static bool EnergyWordEligible(int line,int owner,long start,long position)=>line==owner && start<=position;
    internal static float EnergyEase(float t)=>Smooth(t);
    internal static float EnergyHeadProgress(float elapsed,float duration)=>Math.Clamp(elapsed/Math.Max(1f,duration),0f,1f);
    internal static readonly MelismaLyricAnimation[] MenuOrder=Enum.GetValues<MelismaLyricAnimation>().Where(x=>x!=MelismaLyricAnimation.Random).Prepend(MelismaLyricAnimation.Random).ToArray();
    internal static float EnergyTransition(float elapsed,float duration)=>
        Math.Clamp(elapsed/Math.Clamp(duration*0.78f,1f,180f),0f,1f);
    internal static float EnergyStretch(float t)=>MathF.Sin(MathF.PI*Math.Clamp(t,0f,1f))*0.85f;
    internal static float EnergyAngle(float t,float duration,float distanceInFonts)
    {
        float speed=distanceInFonts*1000f/Math.Clamp(duration*0.78f,1f,180f)*6f*t*(1-t);
        return Math.Clamp(-MathF.Atan(speed/4f)*180f/MathF.PI,-85f,85f);
    }
    internal static float EnergyTail(long pos,long end,long next)=>
        pos<=end || (next>=end && next-end<=180) ? 1f : 1f-Smooth((pos-end)/140f);

    internal const int BubbleLifetimeMs = 1800;
    internal const int MaxVisibleBubbles = 18;
    internal static float BubbleAge(long position, long birth)
    {
        long elapsed = position - birth;
        return elapsed < 0 || elapsed >= BubbleLifetimeMs ? -1f : elapsed / (float)BubbleLifetimeMs;
    }
    internal static bool RequiresWordGeometry(MelismaLyricAnimation style) =>
        style != MelismaLyricAnimation.HighlightOnly && style != MelismaLyricAnimation.SoapBubbles;

    internal static bool CanFavourite(MelismaLyricAnimation style) => Enum.IsDefined(style) && style is not (MelismaLyricAnimation.Random or MelismaLyricAnimation.RandomFavourites);
    internal static MelismaLyricAnimation[] OrderedFavourites(IEnumerable<MelismaLyricAnimation>? saved) =>
        saved == null ? [] : Enum.GetValues<MelismaLyricAnimation>().Where(x => CanFavourite(x) && saved.Contains(x)).ToArray();
    internal static MelismaLyricAnimation? NextFavourite(MelismaLyricAnimation current, IEnumerable<MelismaLyricAnimation>? saved)
    {
        var choices = OrderedFavourites(saved);
        return choices.Length == 0 ? null : choices[(Array.IndexOf(choices,current)+1)%choices.Length];
    }
    internal static bool IsRotation(MelismaLyricAnimation s) => s is MelismaLyricAnimation.Spin or MelismaLyricAnimation.Swivel or MelismaLyricAnimation.Squeeze or MelismaLyricAnimation.Rock or MelismaLyricAnimation.Flip;
    internal static bool UsesEnlargement(MelismaLyricAnimation style) =>
        style == MelismaLyricAnimation.AndroidEnlargement || style == MelismaLyricAnimation.Rainbow || IsRotation(style);
    internal static float RainbowPhase(long ms) => ((ms%2400+2400)%2400)/2400f;
    internal static float RainbowMix(long position,long start,long end)
    {
        long duration=end-start, elapsed=position-start;
        if(duration<=0 || elapsed<0)return 0;
        return elapsed<duration ? Smooth(elapsed/Math.Clamp(duration*0.35f,1f,100f)) : Smooth(1f-(elapsed-duration)/Math.Clamp(duration*0.60f,1f,140f));
    }
    internal static float RotationProgress(long position,long start,long end) => end-start<140 ? 0 : Math.Clamp((position-start)/(float)Math.Min(650,end-start),0,1);
    internal static float RotationAngle(MelismaLyricAnimation style,float t,long duration)
    {
        if(t<=0 || t>=1 || duration<140)return 0;
        float wave=MathF.Sin(2*MathF.PI*t);
        return style switch {
            MelismaLyricAnimation.Spin => duration>=480 ? 360*Smooth(t) : 20*wave,
            MelismaLyricAnimation.Swivel => 55*wave,
            MelismaLyricAnimation.Rock => 13*wave,
            MelismaLyricAnimation.Flip => duration>=480 ? 360*Smooth(t) : 45*MathF.Sin(MathF.PI*t),
            _=>0
        };
    }
    internal static float Squeeze(float t) { float wave=MathF.Sin(MathF.PI*Math.Clamp(t,0,1)); return 1-0.38f*wave*wave; }
    internal static string Label(MelismaLyricAnimation s) => s switch {
        MelismaLyricAnimation.Random=>"Random (each song)", MelismaLyricAnimation.RandomFavourites=>"Random favourites",
        MelismaLyricAnimation.AndroidEnlargement=>"Android-style enlargement", MelismaLyricAnimation.BouncingBall=>"Bouncing ball",
        MelismaLyricAnimation.HighlightOnly=>"Highlight only (no motion)", MelismaLyricAnimation.SoapBubbles=>"Soap bubbles",
        MelismaLyricAnimation.AtomicField=>"Atomic field", MelismaLyricAnimation.ColorfulGasCloud=>"Colorful gas cloud", _=>s.ToString()
    };
}
