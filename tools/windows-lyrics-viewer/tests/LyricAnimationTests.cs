namespace MelismaLyricsViewer;

internal static class LyricAnimationTests
{
    internal static void Run(Action<bool, string> check)
    {
        check((int)MelismaLyricAnimation.AndroidEnlargement == 0 &&
            Enum.GetValues<MelismaLyricAnimation>().Length == 23,
            "Existing Android enlargement stays default with twenty-three animation choices");
        check(Enum.GetValues<MelismaLyricAnimation>().Distinct().Count() == 23,
            "All twenty-three saved animation styles are distinct");
        var bubbleRandom = new RandomLyricAnimation(n => 4);
        check(bubbleRandom.Resolve(MelismaLyricAnimation.Random,1)==MelismaLyricAnimation.SoapBubbles &&
            bubbleRandom.Resolve(MelismaLyricAnimation.Random,2)!=MelismaLyricAnimation.SoapBubbles,
            "Random includes bubbles without immediate repeats");
        check(LyricAnimationMotion.BubbleAge(999,1000)==-1f &&
            LyricAnimationMotion.BubbleAge(1900,1000)==0.5f &&
            LyricAnimationMotion.BubbleAge(2800,1000)==-1f,
            "Bubbles are playhead-timed and expire");
        var atomic = new RandomLyricAnimation(n => n-1);
        check(atomic.Resolve(MelismaLyricAnimation.Random,1)==MelismaLyricAnimation.Outlined,
            "Random includes Outlined");
        check(Math.Abs(LyricAnimationMotion.FlameTravel(0.2f,500f,0f).Angle)<0.001f &&
            Math.Abs(LyricAnimationMotion.FlameTravel(1f,500f,3f).Angle)<0.001f &&
            Math.Abs(LyricAnimationMotion.FlameTravel(0.3f,120f,3f).Angle)>
            Math.Abs(LyricAnimationMotion.FlameTravel(0.3f,500f,3f).Angle),
            "Flame tilts more for faster motion and rests upright");
        check(LyricAnimationMotion.EnergyTransition(0,200)==0 &&
            LyricAnimationMotion.EnergyTransition(200,200)==1 &&
            LyricAnimationMotion.EnergyStretch(0.5f)>0.8f &&
            Math.Abs(LyricAnimationMotion.EnergyStretch(1))<0.001f,
            "Energy handoff starts at previous word, stretches, then settles");
        check(LyricAnimationMotion.EnergyTail(1050,1000,1100)==1 &&
            LyricAnimationMotion.EnergyTail(1200,1000,2000)==0,
            "Short gaps keep energy alive; long gaps fade");
        check(LyricAnimationMotion.MenuOrder[0]==MelismaLyricAnimation.Random &&
            (int)MelismaLyricAnimation.Random==5 && LyricAnimationMotion.MenuOrder.Distinct().Count()==23,
            "Random first in menu; persisted enum identity unchanged");
        check(LyricAnimationMotion.EnergyHeadProgress(0,1000)==0 &&
            LyricAnimationMotion.EnergyHeadProgress(750,1000)==0.75f &&
            LyricAnimationMotion.EnergyHeadProgress(1500,1000)==1,
            "Energy head advances throughout sustained word");
        check(LyricAnimationMotion.IsEnergy(MelismaLyricAnimation.ColorfulGasCloud) &&
            LyricAnimationMotion.MenuOrder[10]==MelismaLyricAnimation.ColorfulGasCloud &&
            (int)MelismaLyricAnimation.AtomicField==9,
            "New gas effect uses continuous motion and preserves saved style IDs");
        check(!LyricAnimationMotion.EnergyWordEligible(2,3,1950,2000) &&
            LyricAnimationMotion.EnergyWordEligible(3,3,1900,2000) &&
            !LyricAnimationMotion.EnergyWordEligible(3,3,2100,2000),
            "Energy head cannot retarget an older or future lyric even with overlapping timestamps");
        var overlap=new[]{(Start:0L,End:1000L,Len:4),(Start:500L,End:1200L,Len:4)};
        var cursor=LyricAnimationMotion.HighlightAt(overlap,750,true,w=>w.Start,w=>w.End,w=>w.Len);
        check(cursor.Word==0 && cursor.Progress==0.75f && cursor.Characters==3f,
            "Overlapping word follows same first unfinished word as cyan fill");
        var hold=LyricAnimationMotion.HighlightAt(overlap,1500,true,w=>w.Start,w=>w.End,w=>w.Len);
        check(hold.Word==1 && hold.Progress==1 && hold.Characters==8,
            "Completed highlight retains final cursor");
        var snap=LyricAnimationMotion.HighlightAt(overlap,750,false,w=>w.Start,w=>w.End,w=>w.Len);
        check(snap.Word==1 && snap.Characters==8,"Onset-only fill and cursor agree");
        var vocalA=new[]{(Start:100L,End:1800L)};
        var vocalB=new[]{(Start:900L,End:2100L)};
        var onsetOnly=new[]{(Start:900L,End:-1L)};
        check(LyricAnimationMotion.ExplicitVocalAt(vocalA,1200,w=>w.Start,w=>w.End) &&
            LyricAnimationMotion.ExplicitVocalAt(vocalB,1200,w=>w.Start,w=>w.End),
            "Two explicitly timed vocals can remain active simultaneously");
        check(!LyricAnimationMotion.ExplicitVocalAt(vocalA,1800,w=>w.Start,w=>w.End) &&
            !LyricAnimationMotion.ExplicitVocalAt(onsetOnly,1200,w=>w.Start,w=>w.End),
            "Expired and onset-only words do not create secondary voices");
        check(LyricAnimationMotion.EnergyHeadX(0,10,50,8)==18 &&
            LyricAnimationMotion.EnergyHeadX(60,10,50,8)==42 &&
            LyricAnimationMotion.EnergyHeadX(10,10,14,8)==12,
            "Energy core is bounded even for short words");
        check(LyricAnimationMotion.IsEnergy(MelismaLyricAnimation.Sparkles) &&
            LyricAnimationMotion.IsEnergy(MelismaLyricAnimation.Fireworks) &&
            (int)MelismaLyricAnimation.ColorfulGasCloud==10 &&
            LyricAnimationMotion.MenuOrder[12]==MelismaLyricAnimation.Fireworks,
            "Sparkles and Fireworks extend menu without changing saved IDs");
        check(LyricAnimationMotion.ParticleBirth(1010,40,0)==1000 &&
            LyricAnimationMotion.ParticleBirth(1039,40,0)==1000 &&
            LyricAnimationMotion.ParticleBirth(1040,40,1)==1000 &&
            LyricAnimationMotion.ParticleAge(1250,1000,500)==0.5f &&
            LyricAnimationMotion.ParticleFade(1f)==0f,
            "Stable playhead emission and particle expiry");
        check(LyricAnimationMotion.IsEnergy(MelismaLyricAnimation.Smoke) &&
            LyricAnimationMotion.MenuOrder[15]==MelismaLyricAnimation.Outlined &&
            (int)MelismaLyricAnimation.Fireworks==12 &&
            LyricAnimationMotion.WarpScale(0,0)>1.3f &&
            Math.Abs(LyricAnimationMotion.WarpScale(4,0)-1)<0.001f,
            "New styles preserve old IDs; warp is localized");
        var favourites = new[] { MelismaLyricAnimation.Rainbow, MelismaLyricAnimation.Spin };
        var favouritesPicker = new RandomLyricAnimation(_ => 0);
        check(favouritesPicker.Resolve(MelismaLyricAnimation.RandomFavourites,1,favourites)==MelismaLyricAnimation.Rainbow &&
            favouritesPicker.Resolve(MelismaLyricAnimation.RandomFavourites,1,favourites)==MelismaLyricAnimation.Rainbow &&
            favouritesPicker.Resolve(MelismaLyricAnimation.RandomFavourites,2,favourites)==MelismaLyricAnimation.Spin,
            "Random favourites stable per track and does not immediately repeat");
        check(LyricAnimationMotion.NextFavourite(MelismaLyricAnimation.Rainbow,favourites)==MelismaLyricAnimation.Spin &&
            LyricAnimationMotion.NextFavourite(MelismaLyricAnimation.Spin,favourites)==MelismaLyricAnimation.Rainbow &&
            LyricAnimationMotion.NextFavourite(MelismaLyricAnimation.Spin,Array.Empty<MelismaLyricAnimation>())==null,
            "Favourite cycling wraps and safely handles empty sets");
        check(favouritesPicker.Resolve(MelismaLyricAnimation.RandomFavourites,3,Array.Empty<MelismaLyricAnimation>())==MelismaLyricAnimation.AndroidEnlargement &&
            favouritesPicker.Resolve(MelismaLyricAnimation.RandomFavourites,4,new[]{MelismaLyricAnimation.Rainbow})==MelismaLyricAnimation.Rainbow &&
            favouritesPicker.Resolve(MelismaLyricAnimation.RandomFavourites,5,new[]{MelismaLyricAnimation.Rainbow})==MelismaLyricAnimation.Rainbow,
            "Empty and single favourite sets are safe");
        check(LyricAnimationMotion.RotationProgress(1325,1000,1800)==0.5f &&
            LyricAnimationMotion.RotationProgress(1040,1000,1080)==0f &&
            Math.Abs(LyricAnimationMotion.RotationAngle(MelismaLyricAnimation.Spin,0.5f,800)-180)<0.001f &&
            Math.Abs(LyricAnimationMotion.RotationAngle(MelismaLyricAnimation.Swivel,0.25f,800)-55)<0.001f &&
            Math.Abs(LyricAnimationMotion.Squeeze(0.5f)-0.62f)<0.001f,
            "Word transforms follow bounded playback timing");
        check(LyricAnimationMotion.RainbowPhase(600)==0.25f &&
            LyricAnimationMotion.RainbowPhase(2400)==0 &&
            Math.Abs(LyricAnimationMotion.RainbowMix(1050,1000,1600)-0.5f)<0.001f,
            "Rainbow phase wraps and fades in smoothly");
        var random = new RandomLyricAnimation(_ => 0);
        var first = random.Resolve(MelismaLyricAnimation.Random, 10);
        check(first == random.Resolve(MelismaLyricAnimation.Random, 10), "Random stable across frames/displays/seeks");
        var second = random.Resolve(MelismaLyricAnimation.Random, 11);
        check(first != second && (int)second < 4, "Random chooses another moving effect on new track");
        check(random.Resolve(MelismaLyricAnimation.Glow, 11) == MelismaLyricAnimation.Glow && random.Resolve(MelismaLyricAnimation.Random, 11) == second, "Explicit style wins; return to Random retains song choice");
        check(LyricAnimationMotion.UsesEnlargement(
                MelismaLyricAnimation.AndroidEnlargement) &&
            !LyricAnimationMotion.UsesEnlargement(
                MelismaLyricAnimation.BouncingBall) &&
            !LyricAnimationMotion.UsesEnlargement(
                MelismaLyricAnimation.Underline) &&
            !LyricAnimationMotion.UsesEnlargement(
                MelismaLyricAnimation.Glow),
            "Only Android style changes the word size; other styles leave ink stationary");
        check(!LyricAnimationMotion.RequiresWordGeometry(
                MelismaLyricAnimation.HighlightOnly),
            "Highlight only adds no rendered shape or motion");
        check(LyricAnimationMotion.RequiresWordGeometry(
                MelismaLyricAnimation.Glow) &&
            LyricAnimationMotion.RequiresWordGeometry(
                MelismaLyricAnimation.Underline) &&
            LyricAnimationMotion.RequiresWordGeometry(
                MelismaLyricAnimation.BouncingBall),
            "Alternative styles follow real active-word geometry");

        check(LyricAnimationMotion.BallTravel(0f) == 0f &&
            LyricAnimationMotion.BallTravel(0.34f) == 1f &&
            LyricAnimationMotion.BallTravel(1f) == 1f,
            "Bouncing ball moves from previous to active word without a late teleport");
        check(LyricAnimationMotion.BallLift(0f) == 0f &&
            LyricAnimationMotion.BallLift(0.5f) > 0.99f &&
            LyricAnimationMotion.BallLift(1f) < 0.001f,
            "Bouncing ball starts and finishes at the same landing baseline");
        check(LyricAnimationMotion.BallTravel(-2f) == 0f &&
            LyricAnimationMotion.BallTravel(2f) == 1f &&
            LyricAnimationMotion.BallLift(-2f) == 0f,
            "Seeking and clamped time never move bouncing ball outside its word");

        var u0 = LyricAnimationMotion.Underline(0f);
        var u30 = LyricAnimationMotion.Underline(0.30f);
        var u70 = LyricAnimationMotion.Underline(0.70f);
        var u100 = LyricAnimationMotion.Underline(1f);
        check(u0.Start == 0f && u0.End == 0f &&
            u30.End > u0.End && u70.End > u30.End &&
            u100.End == 1f,
            "Underline progresses monotonically across genuine word duration");
        check(u30.Start >= 0f && u70.Start >= 0f &&
            u100.Start >= 0f && u100.Start < u100.End &&
            u100.End - u100.Start <= 0.321f,
            "Underline remains within source word ink, with a bounded moving trail");

        check(Math.Abs(LyricAnimationMotion.Glow(0f) - 0.32f) < 0.001f &&
            LyricAnimationMotion.Glow(0.5f) >= 0.99f &&
            Math.Abs(LyricAnimationMotion.Glow(1f) - 0.32f) < 0.001f,
            "Glow brightens during the sung word and returns to its resting level");
        check(LyricAnimationMotion.Glow(0.15f) ==
              LyricAnimationMotion.Glow(0.85f) ||
              Math.Abs(LyricAnimationMotion.Glow(0.15f) -
                  LyricAnimationMotion.Glow(0.85f)) < 0.0001f,
            "Glow envelope is smooth and symmetric about the middle of the word");
    }
}
