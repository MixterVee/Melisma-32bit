using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.Media.Control;
using Windows.Storage.Streams;
using System.Drawing.Imaging;
using System.Diagnostics;

namespace MelismaLyricsViewer;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new LyricsController());
    }
}

// EndMs is optional because enhanced LRC often supplies word onset only.
// TTML supplies both start/end, enabling true continuous word fill.
internal sealed record LrcWord(long AtMs, string Text, long EndMs = -1);
internal sealed record LrcLine(long AtMs, string Text, IReadOnlyList<LrcWord>? Words = null);
internal sealed record LyricFrame(
    IReadOnlyList<LrcLine> Lines, int ActiveIndex,
    string Song, string Artist, string Message, long LyricPositionMs,
    string Source, string? PlainLyrics = null, ulong TrackEpoch = 0);

internal sealed class LyricsController : Form
{
    private readonly NativeTimelineReader _bridge = new();
    private readonly NativeTrackMetadataReader _nativeTags = new();
    private readonly NativeArtworkReader _nativeArtwork = new();
    private readonly SongOffsetStore _offsets = new();
    private readonly LyricsResultCache _lyricCache = new();
    private readonly AlbumArtworkState _artwork = new();
    private readonly MelismaDisplaySettings _display = MelismaDisplaySettings.Load();
    private readonly PlaybackIdleBackground _idleBackground = new();
    private MelismaDisplaySettingsForm? _settingsWindow;
    private readonly System.Windows.Forms.Timer _screenTimer = new() { Interval = 25 };
    private readonly System.Windows.Forms.Timer _mediaTimer = new() { Interval = 1200 };
    private readonly Label _trackLabel = Label(18, Color.White, true);
    private readonly Label _statusLabel = Label(10, Color.FromArgb(126, 225, 223));
    private readonly Label _infoLabel = Label(10, Color.FromArgb(170, 181, 203));
    private readonly Button _secondScreenButton = Button("Second screen", 146);
    private readonly Button _minusButton = Button("−100 ms", 108);
    private readonly Button _plusButton = Button("+100 ms", 108);
    private readonly Button _resetButton = Button("Reset", 84);
    private readonly LyricsCanvas _preview;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private KaraokeDisplay? _projection;
    private CastTabServer? _castServer;
    private DirectTvSender? _directTv;
    private DirectTvAudio? _directAudio;
    private bool _connectingTv;
    private LyricsCanvas? _castCanvas;
    private int _castLeadMs = CastTimingSettings.Read();
    private ToolStripMenuItem? _castTimingMenu;
    private readonly System.Windows.Forms.Timer _castCaptureTimer = new()
        { Interval = 100 }; // max 10 fps; only runs when Cast tab enabled
    private readonly ContextMenuStrip _castMenu = new();
    private readonly Button _castButton = Button("TV / Cast", 112);
    private bool _mediaBusy;
    private readonly List<LrcLine> _lines = new();
    private string _plainLyrics = "";
    private readonly HashSet<string> _upgradedCacheThisSession = new(StringComparer.Ordinal);
    private string _song = "", _artist = "", _album = "";
    private string _source = "No lyrics loaded";
    private string _lookupReport = "No lookup has been run yet.";
    private string _notice = "Start playing an MP3 in Foobar2000.";
    private long _positionMs;
    private long _durationMs;
    private int _offsetMs;
    private bool _offsetSaved = true;
    private int _playerState;
    private bool _bridgeFound;
    private bool _everHadNativeBridge;
    private bool _bridgeWasStale;
    private long _bridgeAgeMs = -1;
    private string _clockSource = "No playback clock";
    private bool _clockUsable;
    private long _lastClockLabelTick;
    private ulong _lastFoobarTrackGeneration;
    private ulong _lastLoadedGeneration;
    private ulong _trackVisualEpoch;
    private long _lastMetadataRetry;

    // Secondary Windows media-session timeline, usable when Foobar's
    // native bridge is absent. Unlike track metadata, this may not be
    // published by every foobar2000 configuration.
    private bool _windowsTimelineValid;
    private int _windowsState;
    private long _windowsPositionMs;
    private long _windowsDurationMs;
    private long _windowsSampleTick;
    private string _loadedFor = "";
    private CancellationTokenSource? _searchCancellation;
    private int _artworkRequestId;
    private string _artworkStatus = "No track artwork loaded";
    private long _nativeCoverRequestedAt;
    private bool _artworkFallbackStarted;
    private bool _manualArtworkForTrack;
    private int _nativeCoverSequence = -1;
    private ulong _nativeCoverGeneration;
    private static readonly HttpClient Client = CreateHttpClient();

    public LyricsController()
    {
        Text = "Melisma Universal · Windows v0.6.49";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(825, 590);
        Size = new Size(1050, 780);
        ControllerWindowPlacement.Restore(this);
        BackColor = Color.FromArgb(11, 15, 28);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
            Padding = new Padding(18, 14, 18, 13),
            BackColor = BackColor
        };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        Controls.Add(grid);

        var headings = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        headings.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        headings.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _trackLabel.Text = "Melisma / Windows Karaoke Preview";
        _trackLabel.Dock = DockStyle.Fill;
        _statusLabel.Text = "Read-only Foobar2000 bridge · Searching lyric providers";
        _statusLabel.Dock = DockStyle.Fill;
        headings.Controls.Add(_trackLabel, 0, 0);
        headings.Controls.Add(_statusLabel, 0, 1);
        grid.Controls.Add(headings, 0, 0);

        var hint = Label(10, Color.FromArgb(175, 188, 204));
        hint.Dock = DockStyle.Fill;
        hint.Text = _notice;
        grid.Controls.Add(hint, 0, 1);

        var toolbarArea = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        toolbarArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 51));
        toolbarArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, AutoScroll = true
        };
        var online = Button("Find lyrics", 120);
        online.Click += (_, _) => _ = LoadLyricsAsync(true);
        toolbar.Controls.Add(online);

        var open = Button("Open lyrics", 115);
        open.Click += OpenLrc;
        toolbar.Controls.Add(open);

        _minusButton.Click += (_, _) => ChangeOffset(-100);
        _plusButton.Click += (_, _) => ChangeOffset(100);
        _resetButton.Click += (_, _) => ChangeOffset(-_offsetMs);
        toolbar.Controls.AddRange([_minusButton, _plusButton, _resetButton]);

        _secondScreenButton.Click += ToggleSecondScreen;
        toolbar.Controls.Add(_secondScreenButton);
        _castMenu.Items.Add("Connect directly to Android TV (lyrics only)",
            null, async (_, _) => await ConnectDirectTvAsync());
        _castMenu.Items.Add("Connect to Android TV (lyrics + audio) — test",
            null, async (_, _) => await ConnectDirectTvAsync(true));
        _castMenu.Items.Add("Stop direct TV casting",
            null, (_, _) => StopDirectTv());
        _castMenu.Items.Add(new ToolStripSeparator());
        _castMenu.Items.Add("Cast lyrics via Chrome tab (fallback)",
            null, (_, _) => OpenCastTab());
        _castMenu.Items.Add("HDMI / extended TV display",
            null, (_, _) => ToggleSecondScreen(this, EventArgs.Empty));
        _castMenu.Items.Add(new ToolStripSeparator());
        _castTimingMenu = new ToolStripMenuItem("Cast lyric timing (TV only)");
        _castTimingMenu.DropDownItems.Add("Show words 250 ms earlier",
            null, (_, _) => AdjustCastTiming(CastPlaybackTiming.StepMs));
        _castTimingMenu.DropDownItems.Add("Show words 250 ms later",
            null, (_, _) => AdjustCastTiming(-CastPlaybackTiming.StepMs));
        _castTimingMenu.DropDownItems.Add("Reset cast timing",
            null, (_, _) => AdjustCastTiming(-_castLeadMs));
        _castMenu.Items.Add(_castTimingMenu);
        UpdateCastTimingLabel();
        _castMenu.Items.Add("Copy cast-tab address",
            null, (_, _) => CopyCastAddress());
        _castMenu.Items.Add("Stop cast-tab sharing",
            null, (_, _) => StopCastTab());
        _castMenu.Items.Add("Casting and audio instructions",
            null, (_, _) => ShowCastGuide());
        _castButton.Click += (_, _) => _castMenu.Show(_castButton,
            new Point(0, _castButton.Height));
        toolbar.Controls.Add(_castButton);
        toolbarArea.Controls.Add(toolbar, 0, 0);

        var extraControls = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true,
            FlowDirection = FlowDirection.LeftToRight
        };
        var settingsButton = Button("Display…", 119);
        settingsButton.Click += OpenDisplaySettings;
        extraControls.Controls.Add(settingsButton);
        var noteFavourite = Label(9.5f, Color.FromArgb(175, 188, 204));
        noteFavourite.Width=160; noteFavourite.Height=37;
        var nextFavourite = Button("★ Next favourite", 145);
        nextFavourite.Click += (_, _) =>
        {
            var current=CurrentFrame();
            var chosen=LyricAnimationMotion.NextFavourite(
                _display.ResolveAnimation(current.TrackEpoch),_display.FavouriteAnimations);
            if(chosen is null)
            {
                MessageBox.Show(this,"Star your favourite effects in Display → Animations first.","Melisma");
                return;
            }
            _display.AnimationStyle=chosen.Value;
            _display.GrowActiveWord=chosen.Value==MelismaLyricAnimation.AndroidEnlargement;
            _display.Save();
            _preview.Invalidate();
            _projection?.Redraw();
            _castCanvas?.Invalidate();
            noteFavourite.Text="Effect: "+LyricAnimationMotion.Label(chosen.Value);
        };
        extraControls.Controls.Add(nextFavourite);
        extraControls.Controls.Add(noteFavourite);
        var openCover = Button("Cover…", 106);
        openCover.Click += OpenCoverImage;
        extraControls.Controls.Add(openCover);
        var lookupDetails = Button("Sources…", 120);
        lookupDetails.Click += (_, _) => MessageBox.Show(this,
            BuildDiagnostics(),
            "Melisma · Lyrics and playback diagnostics",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        extraControls.Controls.Add(lookupDetails);
        var note = Label(9.5f, Color.FromArgb(175, 188, 204));
        note.Text = "Cinema · Artwork · Lyrics";
        note.Width = 400;
        note.Height = 37;
        extraControls.Controls.Add(note);
        toolbarArea.Controls.Add(extraControls, 0, 1);
        grid.Controls.Add(toolbarArea, 0, 2);

        _preview = new LyricsCanvas(CurrentFrame, _artwork, _display, _idleBackground, controllerPreview: true) { Dock = DockStyle.Fill };
        grid.Controls.Add(_preview, 0, 3);

        // Keep the footer quiet: it only changes when the selected song or
        // the user's timing adjustment changes, never on the animation paint tick.
        _infoLabel.Dock = DockStyle.Fill;
        _infoLabel.Text = "Lyrics delay: 0 ms";
        grid.Controls.Add(_infoLabel, 0, 4);

        _screenTimer.Tick += (_, _) =>
        {
            ReadBridge();
            ProcessNativeArtwork();
            _idleBackground.Update(_playerState == 1, _display);
            long now = Environment.TickCount64;
            if (now - _lastClockLabelTick >= 400)
            {
                _lastClockLabelTick = now;
                UpdateDelayLabel();
            }

            // Android uses a fast tick only while it has moving lyrics.
            // The older unconditional 25ms loop repainted full cover art
            // and Living effects even for silence, paused music and misses.
            var current = CurrentFrame();
            bool timedWord = _playerState == 1 && current.ActiveIndex >= 0 &&
                current.ActiveIndex < current.Lines.Count &&
                current.Lines[current.ActiveIndex].Words is { Count: > 0 } &&
                (LyricAnimationMotion.RequiresWordGeometry(
                    _display.ResolveAnimation(current.TrackEpoch)) || _display.SmoothWordFill);
            int interval = timedWord ? 25 :
                _playerState == 1 && current.Lines.Count > 0 ? 65 :
                _playerState == 1 ? 75 : 120;
            if (_screenTimer.Interval != interval) _screenTimer.Interval = interval;

            if (WindowState != FormWindowState.Minimized && _preview.Visible)
                _preview.Invalidate();
            // Single shared paint clock: attached TV displays never start
            // independent lyric retrievals or playback timers.
            _projection?.Redraw();
            if (hint.Text != _notice) hint.Text = _notice;
        };
        _mediaTimer.Tick += async (_, _) => await PollMediaAsync();
        Shown += async (_, _) =>
        {
            _screenTimer.Start();
            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                _mediaTimer.Start();
                await PollMediaAsync();
            }
            catch (Exception ex) { _notice = "Windows media access failed: " + ex.Message; }
        };
        _castCaptureTimer.Tick += (_, _) => CaptureCastFrame();
        FormClosing += (_, _) => ControllerWindowPlacement.Save(this);
        FormClosed += (_, _) =>
        {
            StopDirectTv();
            StopCastTab();
            _castMenu.Dispose();
            _screenTimer.Stop();
            _mediaTimer.Stop();
            _bridge.Dispose();
            _nativeTags.Dispose();
            _nativeArtwork.Dispose();
            _searchCancellation?.Cancel();
            _searchCancellation?.Dispose();
            _projection?.Close();
            _settingsWindow?.Close();
            _artwork.Dispose();
        };
    }

    private static Label Label(float pts, Color color, bool strong = false) => new()
    {
        Font = new Font("Segoe UI", pts, strong ? FontStyle.Bold : FontStyle.Regular),
        ForeColor = color, BackColor = Color.Transparent,
        TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true
    };
    private static Button Button(string text, int width) => new()
    {
        Text = text, Width = width, Height = 39,
        FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
        BackColor = Color.FromArgb(41, 60, 87), ForeColor = Color.White,
        Font = new Font("Segoe UI", 9.5f),
        Margin = new Padding(0, 2, 8, 2)
    };
    private static string Clock(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
    }
    private string StateText() => _playerState switch
    {
        1 => "Playing", 2 => "Paused", _ => "Stopped"
    };

    // Called synchronously on Foobar stop, bridge loss, and native track
    // generation change BEFORE any async metadata/lyric lookup can complete.
    // It prevents a stopped/older document from scrolling to new audio.
    private void InvalidateTrack(string message, bool clearArtwork)
    {
        // Track identities are distinct even if two plays have identical
        // title, artist and cached lyric timestamps. Canvas uses this epoch
        // to restart its 750ms lyric fade on each new playback document.
        ++_trackVisualEpoch;
        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        _searchCancellation = null;
        ++_artworkRequestId; // Stale album lookups may not repaint old art.
        _loadedFor = "";
        _song = _artist = _album = "";
        _lines.Clear();
        _plainLyrics = "";
        _offsetMs = 0;
        _offsetSaved = true;
        _source = "No current Foobar lyrics";
        _notice = message;
        _lookupReport = message;
        _trackLabel.Text = "Melisma · Waiting for current Foobar track";
        _statusLabel.Text = message;
        _lastLoadedGeneration = ulong.MaxValue;
        if (clearArtwork)
        {
            _artwork.Replace(null);
            _artworkStatus = "Foobar session ended · old cover cleared";
            _manualArtworkForTrack = false;
        }
        UpdateDelayLabel();
        _preview.Invalidate();
        _projection?.Redraw();
    }

    private void DisconnectNativeSession(string message)
    {
        bool hadTrack = _loadedFor.Length > 0 || _lines.Count > 0 ||
            _song.Length > 0;
        _bridge.Dispose();
        // IMPORTANT: All three shared-memory views retain old mapping
        // objects after Foobar exits. Releasing only the timeline prevents
        // the restarted writer from reopening its metadata/artwork channels.
        _nativeTags.Dispose();
        _nativeArtwork.Dispose();
        _bridgeFound = false;
        _lastFoobarTrackGeneration = 0;
        _lastLoadedGeneration = ulong.MaxValue;
        _windowsState = 0;
        _windowsTimelineValid = false;
        _clockUsable = false;
        _playerState = 0;
        _positionMs = 0;
        _durationMs = 0;
        _clockSource = message;
        if (hadTrack) InvalidateTrack(message, clearArtwork: true);
    }

    private void ReadBridge()
    {
        long nowTick = Environment.TickCount64;
        if (_bridge.TryRead(out var native))
        {
            long sampleAge = nowTick - native.TickMs;
            _bridgeAgeMs = sampleAge;
            if (PlaybackClockHealth.Fresh(nowTick, native.TickMs))
            {
                bool newlyConnected = !_bridgeFound;
                _bridgeFound = true;
                _everHadNativeBridge = true;
                _bridgeWasStale = false;
                _clockUsable = true;
                _clockSource = "Foobar bridge";
                _playerState = native.State;
                _durationMs = native.DurationMs > 0 ? (long)native.DurationMs : 0;
                _positionMs = (long)native.PositionMs +
                    (native.State == 1 ? Math.Clamp(sampleAge, 0L, 350L) : 0);
                if (_durationMs > 0)
                    _positionMs = Math.Min(_positionMs, _durationMs);

                if (native.State == 0)
                {
                    if (FoobarSessionSafety.MustClearTrack(
                        _loadedFor.Length > 0 || _lines.Count > 0,
                        clockFresh: true, playbackState: 0))
                        InvalidateTrack("Foobar playback stopped", clearArtwork: true);
                    _lastFoobarTrackGeneration = native.Generation;
                    return;
                }

                bool newTrack = FoobarSessionSafety.NewSong(
                    _lastFoobarTrackGeneration, native.Generation,
                    newlyConnected);
                _lastFoobarTrackGeneration = native.Generation;
                if (newTrack)
                {
                    // Never let old song text scroll while Foobar is
                    // publishing the new song's tags. The original cover
                    // is retained only as the outgoing crossfade image.
                    InvalidateTrack("Waiting for new Foobar track metadata…",
                        clearArtwork: false);
                    _nativeCoverRequestedAt = nowTick;
                    _nativeCoverSequence = -1;
                    _nativeCoverGeneration = 0;
                    _artworkFallbackStarted = false;
                    _manualArtworkForTrack = false;
                }

                // Retry if tags were not ready on the first bridge tick,
                // including when a metadata poll was already in flight.
                if ((newTrack || _loadedFor.Length == 0) &&
                    nowTick - _lastMetadataRetry >= 220 && !_mediaBusy)
                {
                    _lastMetadataRetry = nowTick;
                    _ = PollMediaAsync();
                }
                return;
            }
            _bridgeWasStale = true;
            DisconnectNativeSession("Foobar bridge stale · reconnecting");
        }
        else if (_bridgeFound)
        {
            DisconnectNativeSession("Foobar bridge disconnected");
        }

        if (!FoobarSessionSafety.AcceptWindowsFallback(
                _everHadNativeBridge, _bridgeFound))
        {
            // A previously-live Foobar may still have a stale GSMTC
            // title/timeline. Do not animate old lyrics against it.
            _clockUsable = false;
            _playerState = 0;
            _clockSource = _bridgeWasStale
                ? "Foobar bridge stale · waiting for restart"
                : "Waiting for Foobar bridge";
            _positionMs = 0;
            _durationMs = 0;
            return;
        }

        _bridgeFound = false;
        // Preserve GSMTC-only compatibility on systems that never exposed
        // a native Foobar bridge.
        _playerState = _windowsState;
        if (_windowsTimelineValid &&
            nowTick >= _windowsSampleTick &&
            nowTick - _windowsSampleTick <= 4000)
        {
            _clockUsable = true;
            _clockSource = "Windows media timeline";
            _durationMs = _windowsDurationMs;
            long age = Math.Clamp(nowTick - _windowsSampleTick, 0, 2500);
            _positionMs = _windowsPositionMs + (_windowsState == 1 ? age : 0);
            if (_durationMs > 0)
                _positionMs = Math.Min(_positionMs, _durationMs);
            return;
        }
        _clockUsable = false;
        _clockSource = "No playback clock · check Foobar bridge";
        _positionMs = 0;
        _durationMs = 0;
    }

    private void CaptureWindowsTimeline(
        GlobalSystemMediaTransportControlsSession session)
    {
        var info = session.GetPlaybackInfo();
        _windowsState = info.PlaybackStatus switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => 1,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => 2,
            _ => 0
        };
        var timeline = session.GetTimelineProperties();
        _windowsTimelineValid = false;
        if (timeline.LastUpdatedTime.Year < 2000) return;
        double ms = timeline.Position.TotalMilliseconds;
        double durationMs = timeline.EndTime > timeline.StartTime
            ? (timeline.EndTime - timeline.StartTime).TotalMilliseconds
            : timeline.EndTime.TotalMilliseconds;
        if (!double.IsFinite(ms) || ms < 0 ||
            !double.IsFinite(durationMs) || durationMs < 0 ||
            (durationMs <= 0 && ms <= 0)) return;
        double ageMs = Math.Max(0,
            (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalMilliseconds);
        if (!double.IsFinite(ageMs) || ageMs > 24 * 3600_000) return;
        _windowsDurationMs = (long)durationMs;
        _windowsPositionMs = (long)(ms +
            (_windowsState == 1 ? ageMs : 0));
        if (_windowsDurationMs > 0)
            _windowsPositionMs = Math.Min(_windowsPositionMs, _windowsDurationMs);
        _windowsSampleTick = Environment.TickCount64;
        _windowsTimelineValid = true;
    }

    private string BuildDiagnostics()
    {
        var frame = CurrentFrame();
        string active = frame.ActiveIndex >= 0 &&
            frame.ActiveIndex < frame.Lines.Count
            ? $"Line {frame.ActiveIndex + 1}/{frame.Lines.Count} " +
              $"(starts at {Clock(frame.Lines[frame.ActiveIndex].AtMs)})"
            : $"None active yet ({frame.Lines.Count} lines loaded)";
        string native = _bridgeFound
            ? $"Connected, sample age {_bridgeAgeMs} ms"
            : _bridgeWasStale
                ? $"STALE — latest sample age {_bridgeAgeMs} ms"
                : "Not connected / unreadable";
        string nativeTags = _nativeTags.TryRead(out var tags)
            ? $"Available · Title: '{tags.Title}' · Artist: '{tags.Artist}' · Album: '{tags.Album}'"
            : "Not available (Foobar bridge v0.2 required)";
        string nativeCover = _nativeArtwork.TryRead(out var cover)
            ? $"Connected · Track generation {cover.Generation}" +
              $" · Status {(cover.State == NativeArtworkState.HasCover ? "front cover" :
                         cover.State == NativeArtworkState.NoCover ? "no cover" : "loading")}" +
              $" · Bytes {cover.Bytes?.Length ?? 0}"
            : "Not available (Foobar bridge v0.3 required)";
        return "PLAYBACK TIMING (live)\n" +
            $"Playback status: {StateText()}\n" +
            $"Clock: {_clockSource}\n" +
            $"Current position: {(_clockUsable ? Clock(_positionMs) : "UNAVAILABLE")}\n" +
            $"Duration: {(_clockUsable ? Clock(_durationMs) : "UNAVAILABLE")}\n" +
            $"Native Foobar bridge: {native}\n" +
            $"Foobar native song tags: {nativeTags}\n" +
            $"Foobar native artwork: {nativeCover}\n" +
            $"Windows media timeline: {(_windowsTimelineValid ? "Available" : "Not published")}\n" +
            $"Active lyric: {active}\n" +
            $"Animation: {_preview.AnimationDiagnostic}\n" +
            "Startup history: %LOCALAPPDATA%\\MelismaUniversal\\WindowsLyricsViewer\\animation-startup.log\n" +
            $"Artwork: {_artworkStatus}\n\n" +
            "If the position is unavailable, check Foobar2000 → " +
            "Preferences → Components for 'Melisma Foobar2000 Bridge' " +
            "and restart Foobar2000 if needed.\n\n" +
            "LYRIC SOURCE DETAILS\n" + _lookupReport;
    }

    private async Task PollMediaAsync()
    {
        if (_mediaBusy || _manager == null || IsDisposed ||
            (_everHadNativeBridge && (!_bridgeFound || _playerState == 0)))
            return;
        _mediaBusy = true;
        try
        {
            var session = _manager.GetSessions().FirstOrDefault(s =>
                s.SourceAppUserModelId.Contains("foobar", StringComparison.OrdinalIgnoreCase));
            if (session != null)
            {
                try { CaptureWindowsTimeline(session); }
                catch (Exception ex) when (ex is InvalidOperationException or
                            System.Runtime.InteropServices.COMException)
                {
                    _windowsTimelineValid = false;
                }
            }
            else
            {
                _windowsState = 0;
                _windowsTimelineValid = false;
            }
            var props = session == null ? null : await session.TryGetMediaPropertiesAsync();

            // The native bridge is authoritative whenever one has been
            // observed. GSMTC may still report the PREVIOUS track for a
            // little while after Foobar exits/restarts.
            NativeTagSample? tags = _nativeTags.TryRead(out var sample)
                ? sample : null;
            bool nativeCurrent = FoobarSessionSafety.AcceptNativeTags(
                _bridgeFound && _clockUsable, _playerState,
                _lastFoobarTrackGeneration, tags);
            if (_everHadNativeBridge && !nativeCurrent)
            {
                _notice = "Waiting for Foobar's current song identity…";
                return;
            }
            // Do not load a new lyric document until the native writer's
            // clock agrees with the metadata generation. A restarted
            // Foobar may have reused the same number on bridge v0.3.
            if (nativeCurrent &&
                (!_bridge.TryRead(out var currentClock) ||
                 !PlaybackClockHealth.Fresh(
                     Environment.TickCount64, currentClock.TickMs) ||
                 currentClock.Generation != tags!.Generation ||
                 currentClock.State == 0))
                return;

            string title = nativeCurrent ? tags!.Title : (props?.Title ?? "").Trim();
            string artist = nativeCurrent ? tags!.Artist : (props?.Artist ?? "").Trim();
            string album = nativeCurrent ? tags!.Album : (props?.AlbumTitle ?? "").Trim();
            if (title.Length == 0)
            {
                _notice = "Waiting for Foobar2000 song metadata.";
                return;
            }

            // Read duration from Foobar directly before constructing the
            // provider request; zero-duration GSMTC is not authoritative.
            if (_bridgeFound && _bridge.TryRead(out var live) &&
                PlaybackClockHealth.Fresh(
                    Environment.TickCount64, live.TickMs) &&
                live.DurationMs > 0 &&
                (!nativeCurrent || live.Generation == tags!.Generation))
                _durationMs = (long)live.DurationMs;

            if (title == _song && artist == _artist && album == _album &&
                _lastLoadedGeneration == _lastFoobarTrackGeneration) return;
            _lastLoadedGeneration = _lastFoobarTrackGeneration;
            _song = title; _artist = artist; _album = album;
            _loadedFor = title + "|" + artist + "|" + album + "|" + _durationMs;
            // Keep the previous cover displayed until the replacement arrives.
            // Clearing here produced a blank panel followed by a new fade-IN,
            // instead of the selected old-cover-to-new-cover crossfade.
            int artworkRequest = ++_artworkRequestId;
            _artworkFallbackStarted = false;
            _manualArtworkForTrack = false;
            _nativeCoverRequestedAt = Environment.TickCount64;
            // With Bridge v0.4, front-cover bytes can arrive during the
            // ReadBridge tick BEFORE PollMediaAsync resolves the song title.
            // Never reset an already accepted sample for the SAME generation:
            // processing it a second time makes old/new artwork both "new".
            if (NativeArtworkTransitionGuard.NeedsReset(
                _nativeCoverGeneration, _lastFoobarTrackGeneration))
            {
                _nativeCoverSequence = -1;
                _nativeCoverGeneration = _lastFoobarTrackGeneration;
            }

            // Bridge v0.3 publishes the actual front cover for the Foobar
            // track. Never prefer a GSMTC thumbnail when this interface is
            // available: Windows can keep the PREVIOUS song's image.
            if (_nativeArtwork.TryRead(out _))
            {
                _artworkStatus = "Loading front cover from Foobar2000";
            }
            else
            {
                _artworkStatus = "Legacy Windows thumbnail (bridge v0.3 unavailable)";
                var thumbnail = props != null &&
                    string.Equals((props.Title ?? "").Trim(), title,
                        StringComparison.OrdinalIgnoreCase) ? props.Thumbnail : null;
                _artworkFallbackStarted = true;
                _ = LoadArtworkAsync(thumbnail, title, artist, album,
                    _durationMs, _loadedFor, artworkRequest);
            }
            _trackLabel.Text = title + "  —  " + artist;
            _offsetMs = _offsets.Read(title, artist, album);
            _offsetSaved = true;
            UpdateDelayLabel();
            _lines.Clear();
            _plainLyrics = "";
            _lookupReport = "Waiting for provider responses for " +
                title + " — " + artist + "…";
            _source = "Looking up time-synced lyrics";
            _notice = "Fetching synced lyrics for " + title + "…";
            _searchCancellation?.Cancel();
            _searchCancellation?.Dispose();
            _searchCancellation = null;
            _ = LoadLyricsAsync(false);
        }
        catch (Exception ex) { _notice = "Media metadata: " + ex.Message; }
        finally { _mediaBusy = false; }
    }

    private void ProcessNativeArtwork()
    {
        if (IsDisposed || !_bridgeFound || _playerState == 0 ||
            _manualArtworkForTrack ||
            !_nativeArtwork.TryRead(out var sample))
            return;

        if (_loadedFor.Length == 0 ||
            _lastLoadedGeneration != _lastFoobarTrackGeneration)
        {
            // Art is independent of the artist/title fields: an untagged MP3
            // can still contain an excellent front cover. Match it directly
            // by the native playback generation rather than dropping it.
            if (NativeArtworkState.Matches(_lastFoobarTrackGeneration, sample) &&
                sample.State == NativeArtworkState.HasCover &&
                sample.Bytes is { Length: > 128 } bytes &&
                (sample.Sequence != _nativeCoverSequence ||
                 sample.Generation != _nativeCoverGeneration))
            {
                _nativeCoverSequence = sample.Sequence;
                _nativeCoverGeneration = sample.Generation;
                ++_artworkRequestId;
                try
                {
                    _artwork.Replace(bytes);
                    _artworkStatus = "Foobar2000 front cover (untagged track)";
                }
                catch (Exception ex) when (ex is ArgumentException or
                    OutOfMemoryException or InvalidOperationException)
                {
                    _artwork.Replace(null);
                    _artworkStatus = "Invalid Foobar cover: " + ex.GetType().Name;
                }
                _preview.Invalidate();
                _projection?.Redraw();
                return;
            }
            // A completely untagged / delayed metadata track with no native
            // cover must still stop showing the prior song indefinitely.
            if (Environment.TickCount64 - _nativeCoverRequestedAt >= 1800 &&
                !_artworkFallbackStarted)
            {
                _artworkFallbackStarted = true;
                _artwork.Replace(null);
                _artworkStatus = "Waiting for current track tags · old cover cleared";
                _preview.Invalidate();
                _projection?.Redraw();
            }
            return;
        }

        // The painting loop must not mistake the last track's bytes for the
        // new track's cover while Foobar is loading its own album-art manager.
        bool matches = NativeArtworkState.Matches(
            _lastFoobarTrackGeneration, sample);
        if (matches &&
            (sample.Sequence != _nativeCoverSequence ||
             sample.Generation != _nativeCoverGeneration))
        {
            _nativeCoverSequence = sample.Sequence;
            _nativeCoverGeneration = sample.Generation;

            if (sample.State == NativeArtworkState.HasCover &&
                sample.Bytes is { Length: > 128 } data)
            {
                ++_artworkRequestId; // Cancel stale thumbnail/catalog results.
                try
                {
                    _artwork.Replace(data);
                    _artworkStatus = "Foobar2000 front cover (track matched)";
                }
                catch (Exception ex) when (ex is ArgumentException or
                    OutOfMemoryException or InvalidOperationException)
                {
                    _artwork.Replace(null);
                    _artworkStatus = "Invalid Foobar cover: " + ex.GetType().Name;
                }
                _preview.Invalidate();
                _projection?.Redraw();
                return;
            }

            if (sample.State == NativeArtworkState.NoCover)
            {
                StartArtworkFallback("No Foobar front cover for this song");
                return;
            }
        }

        // A missing/slow artwork callback must not leave a previous cover
        // up indefinitely. The timer is a lookup deadline, not a lyric timer.
        if (!matches || sample.State == NativeArtworkState.Pending)
        {
            if (Environment.TickCount64 - _nativeCoverRequestedAt >= 1800)
                StartArtworkFallback("Foobar cover timed out");
        }
    }

    private void StartArtworkFallback(string reason)
    {
        if (_artworkFallbackStarted || _loadedFor.Length == 0) return;
        _artworkFallbackStarted = true;
        ++_artworkRequestId;
        // Mark this track as artless immediately. The prior cover is
        // now only an outgoing crossfade image, not current song artwork.
        _artwork.Replace(null);
        _artworkStatus = reason + " · checking optional catalog";
        _preview.Invalidate();
        _projection?.Redraw();
        _ = LoadArtworkAsync(null, _song, _artist, _album,
            _durationMs, _loadedFor, _artworkRequestId);
    }

    private async Task LoadArtworkAsync(IRandomAccessStreamReference? thumbnail,
        string title, string artist, string album, long durationMs,
        string trackKey, int requestId)
    {
        bool StillCurrent() => !IsDisposed && requestId == _artworkRequestId &&
            trackKey == _loadedFor;
        try
        {
            // Legacy v0.2 or missing-embedded-art fallback only. Native v0.3
            // artwork takes priority and can invalidate this request.
            if (thumbnail != null)
            {
                try
                {
                    using var random = await thumbnail.OpenReadAsync();
                    if (random.Size is > 128 and <= 8388608)
                    {
                        using var reader = new DataReader(random);
                        uint count = (uint)random.Size;
                        if (await reader.LoadAsync(count) == count)
                        {
                            byte[] data = new byte[count];
                            reader.ReadBytes(data);
                            if (!StillCurrent()) return;
                            _artwork.Replace(data);
                            _artworkStatus = "Player-supplied album artwork";
                            _preview.Invalidate();
                            _projection?.Redraw();
                            return;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or
                            InvalidOperationException or
                            System.Runtime.InteropServices.COMException)
                {
                    // A missing or unreadable GSMTC thumbnail can happen even
                    // for a song with embedded cover art; try online fallback.
                }
            }
            if (!StillCurrent()) return;
            if (!_display.AutoArtworkLookup)
            {
                _artwork.Replace(null); // Fade away only after this track is confirmed artless.
                _artworkStatus = "No current-song cover (online fallback off)";
                return;
            }
            byte[]? matched = await OnlineArtworkProvider.FindAsync(
                title, artist, album, durationMs, CancellationToken.None);
            if (!StillCurrent()) return;
            if (matched == null)
            {
                _artwork.Replace(null); // No replacement exists: fade the old cover out.
                _artworkStatus = "No current-song cover or reliable catalog match";
                return;
            }
            _artwork.Replace(matched);
            _artworkStatus = "Matched iTunes album artwork (online fallback)";
            _preview.Invalidate();
            _projection?.Redraw();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                        or ArgumentException or InvalidOperationException
                        or System.Runtime.InteropServices.COMException
                        or OutOfMemoryException)
        {
            if (StillCurrent())
            {
                _artwork.Replace(null);
                _artworkStatus = "Cover image unavailable: " + ex.GetType().Name;
            }
            // Artwork is optional. Never interrupt lyrics/playback.
        }
    }

    private void OpenCoverImage(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Cover images (*.jpg;*.jpeg;*.png;*.webp;*.bmp)|*.jpg;*.jpeg;*.png;*.webp;*.bmp|All files (*.*)|*.*",
            Title = "Choose a cover image for the current display"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var imageBytes = File.ReadAllBytes(dialog.FileName);
            if (imageBytes.Length > 8388608)
                throw new InvalidOperationException("Maximum cover size is 8 MB.");
            ++_artworkRequestId;
            _manualArtworkForTrack = true;
            _artwork.Replace(imageBytes);
            _artworkStatus = "Manually selected cover image";
            _preview.Invalidate();
            _projection?.Redraw();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Cannot open cover image: " + ex.Message,
                "Melisma", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenDisplaySettings(object? sender, EventArgs e)
    {
        if (_settingsWindow != null && !_settingsWindow.IsDisposed)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new MelismaDisplaySettingsForm(_display, _artwork, () =>
        {
            _preview.Invalidate();
            _projection?.Redraw();
            _castCanvas?.Invalidate();
        });
        _settingsWindow.FormClosed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show(this);
    }

    private void ChangeOffset(int delta)
    {
        _offsetMs = Math.Clamp(_offsetMs + delta, -20000, 20000);
        if (_song.Length > 0)
        {
            _offsetSaved = _offsets.TryWrite(_song, _artist, _album, _offsetMs);
            if (!_offsetSaved)
                _notice = "Timing changed, but Windows could not save it to your profile.";
        }
        UpdateDelayLabel();
        _preview.Invalidate();
        _projection?.Redraw();
    }

    private void UpdateDelayLabel()
    {
        // A WinForms Label redraws its complete surface on every Text
        // change. A moving mm:ss counter made the whole footer flash
        // approximately every 400ms. Precise current position remains
        // available in Sources... -> PLAYBACK TIMING (live), on demand.
        string text = $"Lyrics delay: {_offsetMs:+0;-0;0} ms" +
            (_song.Length > 0
                ? $" ({(_offsetSaved ? "saved" : "not saved")})"
                : "") +
            (_clockUsable
                ? $"   |   Playback: {StateText()} · {_clockSource}"
                : $"   |   ⚠ Playback position UNAVAILABLE · {_clockSource}");
        if (_infoLabel.Text != text) _infoLabel.Text = text;
    }

    private LyricFrame CurrentFrame()
    {
        int current = -1;
        long lyricMs = _positionMs - _offsetMs;
        for (int i = 0; i < _lines.Count; i++)
        {
            if (_lines[i].AtMs > lyricMs) break;
            current = i;
        }
        return new LyricFrame(_lines, current,
            _song.Length > 0 ? _song : "Melisma Karaoke",
            _artist, _notice, lyricMs, _source, _plainLyrics,
            _trackVisualEpoch);
    }

    private void ToggleSecondScreen(object? sender, EventArgs e)
    {
        if (_projection != null)
        {
            _projection.Close();
            return;
        }
        var screen = Screen.AllScreens.FirstOrDefault(s => !s.Primary);
        if (screen == null)
        {
            MessageBox.Show(this, "No second monitor detected. Connect your TV with HDMI and choose Win + P → Extend.",
                "Melisma — second display", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _projection = new KaraokeDisplay(screen, CurrentFrame, _artwork, _display, _idleBackground);
        _projection.FormClosed += (_, _) =>
        {
            _projection = null;
            if (!IsDisposed) _secondScreenButton.Text = "Second screen";
        };
        _projection.Show(this);
        _secondScreenButton.Text = "Close second";
    }

    private void ShowCastGuide()
    {
        MessageBox.Show(this,
            "DIRECT TV CASTING — NO BROWSER\n\n" +
            "1. Install Melisma Receiver on your Shield, Onn 4K Pro or " +
                "Google TV once (separate APK).\n" +
            "2. Open Melisma Receiver on the TV; leave it running. " +
                "It shows its pairing code and IP address.\n" +
            "3. Windows Melisma → TV / Cast → Connect directly to Android TV.\n" +
            "4. Choose the detected TV and enter its six-digit code. " +
                "If scanning misses it, type the TV IP shown on screen.\n" +
            "5. The TV displays the karaoke lyrics and animations. " +
                "Chrome is NOT involved.\n\n" +
            "Foobar2000 continues playing music through the Windows " +
            "audio device you select in lyrics-only mode. For lyrics + audio, choose the experimental audio mode " +
            "with Receiver v0.2.0. It captures the default shared-mode Windows output, including other apps. " +
            "If TV lyrics are early or late, use TV / Cast → Cast lyric timing " +
            "→ Show words earlier (250 ms per click).\n\n" +
            "This is a direct local-network receiver, not Google's " +
            "built-in Chromecast protocol. You do not need a Google login, " +
            "a browser, an Internet service, or router port forwarding. " +
            "Windows pushes frames outbound to TCP port 49831 on the TV. " +
            "Both devices must be reachable on the home network.\n\n" +
            "BACKUPS: Chrome tab casting is still available. For the " +
            "lowest possible video latency, use the existing HDMI " +
            "Second screen / Extend display mode.",
            "Melisma · Browser-free TV casting",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private LyricFrame CurrentCastFrame()
    {
        var frame = CurrentFrame();
        if (_castLeadMs == 0 || frame.Lines.Count == 0) return frame;
        long shifted = CastPlaybackTiming.Apply(frame.LyricPositionMs, _castLeadMs);
        return frame with
        {
            LyricPositionMs = shifted,
            ActiveIndex = CastPlaybackTiming.ActiveLine(frame.Lines, shifted)
        };
    }

    private void UpdateCastTimingLabel()
    {
        if (_castTimingMenu == null) return;
        _castTimingMenu.Text = _castLeadMs == 0
            ? "Cast lyric timing: 0 ms (TV only)"
            : _castLeadMs > 0
                ? $"Cast lyric timing: {_castLeadMs:+0;-0} ms (earlier on TV)"
                : $"Cast lyric timing: {_castLeadMs:+0;-0} ms (later on TV)";
    }

    private void AdjustCastTiming(int deltaMs)
    {
        _castLeadMs = CastPlaybackTiming.ClampLead(_castLeadMs + deltaMs);
        bool saved = CastTimingSettings.Save(_castLeadMs);
        UpdateCastTimingLabel();
        _notice = $"Cast lyrics: {_castLeadMs:+0;-0;0} ms shift" +
            (saved ? "" : " (not saved)");
        // The next shared 10fps Cast snapshot adopts the updated timing.
        // Local lyrics and Foobar audio are unchanged.
    }

    private void EnsureCastingCanvas()
    {
        if (_castCanvas == null)
        {
            _castCanvas = new LyricsCanvas(CurrentCastFrame, _artwork,
                _display, _idleBackground) { Size = new Size(1280, 720) };
        }
        _castCaptureTimer.Start();
        CaptureCastFrame();
    }

    private void ReleaseCastingCanvasIfUnused()
    {
        if (_castServer != null || _directTv is { IsConnected: true }) return;
        _castCaptureTimer.Stop();
        _castCanvas?.Dispose();
        _castCanvas = null;
        _castButton.Text = "TV / Cast";
    }

    private async Task ConnectDirectTvAsync(bool withAudio = false)
    {
        if (_connectingTv) return;
        if (withAudio && MessageBox.Show(this,
            "Audio cast captures the DEFAULT Windows playback device, including other apps and system sounds. " +
            "Set Foobar to that shared-mode device (not exclusive WASAPI/ASIO), and silence other apps. " +
            "The PC continues playing locally. Use your speaker's physical volume to avoid echo.\n\n" +
            "Receiver v0.2.0 is required. Start audio casting?",
            "Melisma · Audio casting (test)", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
        using var picker = new DirectTvPicker();
        if (picker.ShowDialog(this) != DialogResult.OK ||
            picker.SelectedDevice == null) return;

        StopDirectTv();
        _connectingTv = true;
        _notice = "Connecting to Melisma Receiver on " +
            picker.SelectedDevice.Address + "…";
        try
        {
            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(8));
            var connected = await DirectTvSender.ConnectAsync(
                picker.SelectedDevice, picker.PairingCode, timeout.Token);
            if (IsDisposed) { connected.Dispose(); return; }
            _directTv = connected;
            connected.Disconnected += message =>
            {
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(new Action(() =>
                    {
                        if (!IsDisposed && ReferenceEquals(_directTv, connected))
                        {
                            _notice = message;
                            StopDirectTv();
                        }
                    }));
            };
            EnsureCastingCanvas();
            _castButton.Text = "TV connected";
            _notice = "Direct lyrics cast active: " +
                picker.SelectedDevice.Name + " · Foobar audio stays on PC";
            if (withAudio)
            {
                try
                {
                    using var audioTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    var audio = await DirectTvAudio.ConnectAsync(picker.SelectedDevice, picker.PairingCode, audioTimeout.Token);
                    if (IsDisposed || !ReferenceEquals(_directTv, connected) || !connected.IsConnected)
                    { audio.Dispose(); return; }
                    _directAudio = audio;
                    audio.Disconnected += message =>
                    {
                        try
                        {
                            if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() =>
                            {
                                if (ReferenceEquals(_directAudio, audio))
                                {
                                    _directAudio = null;
                                    audio.Dispose();
                                    _castButton.Text = "TV connected";
                                    _notice = message + " (lyrics only now)";
                                    MessageBox.Show(this, _notice, "TV audio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                }
                            }));
                        }
                        catch (InvalidOperationException) { }
                    };
                    if (!audio.IsConnected) { _directAudio = null; audio.Dispose(); throw new IOException("Audio capture did not stay active."); }
                    _castButton.Text = "TV + Audio";
                    _notice = "Lyrics + audio cast active: " + picker.SelectedDevice.Name +
                        " · default Windows output";
                }
                catch (Exception ex)
                {
                    if (!IsDisposed && ReferenceEquals(_directTv, connected))
                    {
                        _notice = "Lyrics connected, audio unavailable: " + ex.Message;
                        MessageBox.Show(this, _notice + "\n\nCheck receiver v0.2.0 and Windows shared-mode output.",
                            "Melisma · TV audio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or
            UnauthorizedAccessException or InvalidOperationException or
            ArgumentException or OperationCanceledException)
        {
            _notice = "Cannot connect to TV: " + ex.Message;
            MessageBox.Show(this, _notice +
                "\n\nOpen Melisma Receiver on the TV and check its code. " +
                "If discovery fails, use the IP address displayed on the TV.",
                "Melisma · Direct TV receiver",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _connectingTv = false; }
    }

    private void StopDirectTv()
    {
        var audio = _directAudio;
        _directAudio = null;
        audio?.Dispose();
        _directTv?.Dispose();
        _directTv = null;
        ReleaseCastingCanvasIfUnused();
    }

    private void OpenCastTab()
    {
        try
        {
            if (_castServer == null)
            {
                _castServer = new CastTabServer();
                _castServer.Start();
                EnsureCastingCanvas();
            }
            Process.Start(new ProcessStartInfo(_castServer.Address)
                { UseShellExecute = true });
            _notice = "Lyrics cast page ready · Chrome → Cast → Cast tab → TV";
            _castButton.Text = "Lyrics cast";
        }
        catch (Exception ex) when (ex is IOException or SocketException or
            System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _notice = "Unable to open cast page: " + ex.Message;
            StopCastTab();
            MessageBox.Show(this, _notice, "Melisma TV casting",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void CopyCastAddress()
    {
        if (_castServer == null)
        {
            OpenCastTab();
            if (_castServer == null) return;
        }
        try
        {
            Clipboard.SetText(_castServer.Address);
            _notice = "Chrome casting page address copied";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or
            InvalidOperationException)
        {
            _notice = "Unable to copy cast page address: " + ex.Message;
        }
    }

    private void CaptureCastFrame()
    {
        if ((_castServer == null && _directTv == null) ||
            _castCanvas == null || IsDisposed) return;
        try
        {
            var jpeg = _castCanvas.RenderCastJpeg();
            _castServer?.Publish(jpeg);
            _directTv?.Publish(jpeg);
        }
        catch (Exception ex) when (ex is ArgumentException or
            OutOfMemoryException or InvalidOperationException or
            System.Runtime.InteropServices.ExternalException)
        {
            _notice = "Casting image failed: " + ex.GetType().Name;
            StopDirectTv();
            StopCastTab();
        }
    }

    private void StopCastTab()
    {
        _castServer?.Dispose();
        _castServer = null;
        ReleaseCastingCanvasIfUnused();
    }

    private void OpenLrc(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Timed lyric files (*.ttml;*.xml;*.lrc)|*.ttml;*.xml;*.lrc|TTML files (*.ttml;*.xml)|*.ttml;*.xml|Enhanced LRC (*.lrc)|*.lrc|All files (*.*)|*.*",
            Title = "Open genuine word-timed TTML or synchronized LRC lyrics"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            string extension = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            string text = File.ReadAllText(dialog.FileName);
            bool ttml = extension is ".ttml" or ".xml";
            var lines = ttml ? WordTimedLyrics.ParseTtml(text) : LrcParser.Parse(text);
            if (lines.Count == 0)
            {
                MessageBox.Show(this,
                    "No usable timed lyrics were found. Use genuine TTML or [mm:ss.xx] LRC timestamps.",
                    "Melisma", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _searchCancellation?.Cancel();
            _lines.Clear();
            _lines.AddRange(lines);
            bool wordTimed = WordTimedLyrics.HasWordTimings(lines);
            _source = "Local " + (ttml ? "TTML" : "LRC") + " · " + Path.GetFileName(dialog.FileName);
            _statusLabel.Text = wordTimed ? "Word-timed lyrics · Local file" :
                "Line-timed lyrics · Local file";
            _notice = wordTimed
                ? $"{lines.Count} lines with genuine word timestamps loaded."
                : $"{lines.Count} timestamped lines loaded. No word timing found.";
        }
        catch (Exception ex) { _notice = "Cannot open LRC: " + ex.Message; }
    }

    private async Task LoadLyricsAsync(bool requested)
    {
        // Android's LyricsRequest.isUsable only requires a title.
        // A missing artist reduces confidence, but should not block all lookup.
        if (_song.Length == 0)
        {
            _lookupReport = "Foobar2000 has not published a track title.";
            _notice = "Waiting for a title from Foobar2000.";
            _statusLabel.Text = "Lyrics lookup unavailable · Missing title";
            return;
        }

        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;
        var token = cancellation.Token;
        var searchFor = _loadedFor;
        var title = _song;
        var artist = _artist;
        var album = _album;
        var duration = _durationMs;
        _source = "Searching lyrics";
        _statusLabel.Text = "Checking lyric providers…";
        _notice = requested ? "Checking all lyric sources again…" :
            "Finding the best real word-timed lyrics…";
        _lookupReport = $"Song: {title}\nArtist: {artist}\nAlbum: {album}\n" +
            $"Foobar bridge duration: {duration / 1000d:F1}s\n" +
            "Providers: checking concurrently…";
        long searchStartedTick = Environment.TickCount64;
        long? firstDisplayMs = null;
        string? shownSource = null;
        string? shownName = null;
        int shownCount = -1;
        LyricsResultCache.Entry? cached = null;

        // Like Android's already-cached path, the same song can show lyrics
        // immediately when replayed, even if lyric providers are slow.
        // Continue searching so genuinely improved timing can replace an
        // outdated cached source. Manual "Find lyrics" always refreshes.
        if (!requested && _lyricCache.TryLoad(title, artist, album,
                duration, out cached) && cached != null)
        {
            _lines.Clear();
            _lines.AddRange(cached.Lines);
            _plainLyrics = cached.PlainLyrics ?? "";
            _source = cached.SourceId == "lrcred" ? "lrc.red" : cached.SourceName;
            firstDisplayMs = 0;
            shownSource = "cache:" + cached.SourceId;
            shownName = cached.SourceName;
            shownCount = cached.Lines.Count;
            _statusLabel.Text = cached.WordTimed ? "Word-synced · Cached " + cached.SourceName
                : cached.Lines.Count > 0 ? "Line-synced · Cached " + cached.SourceName
                : "Plain lyrics · Cached " + cached.SourceName;
            _notice = "Lyrics loaded immediately from disk";
            _lookupReport = "Immediately displayed stored lyrics from " + cached.SourceName +
                ".\nAndroid-style cache: no fresh search required for word timing.";
            _preview.Invalidate();
            _projection?.Redraw();
            // Android does not hammer every provider on every replay.
            // Background improvement for lower-tier results is attempted
            // just once per running session, never before showing the cache.
            // Word-timed cache entries ordinarily need no fresh lookup.
            // Exception: some older cached YRC/QRC sources have missing
            // English spaces. Check providers ONCE this app session for
            // an authoritative text reference, while displaying the cache
            // immediately and preserving its accurate word timestamps.
            if ((cached.WordTimed && !LyricWordSpacing.NeedsRepair(cached.Lines)) ||
                !_upgradedCacheThisSession.Add(searchFor)) return;
        }

        bool CurrentSearch() =>
            !token.IsCancellationRequested && !IsDisposed &&
            searchFor == _loadedFor;

        string? plainSpacingReference = null;
        int restoredFromReference = 0;
        string lastSpacingReference = "";

        void RepairVisibleCachedSpacing(
            IReadOnlyList<LrcLine>? lineReference, string? plainReference,
            string referenceName)
        {
            if (!CurrentSearch() ||
                cached is not { WordTimed: true } ||
                !LyricWordSpacing.NeedsRepair(_lines)) return;

            var (repaired, count) = lineReference is { Count: > 0 }
                ? LyricWordSpacing.Restore(_lines, lineReference)
                : LyricWordSpacing.RestoreFromPlain(_lines, plainReference);
            if (count <= 0) return;

            _lines.Clear();
            _lines.AddRange(repaired);
            cached = cached with { Lines = repaired };
            _lyricCache.Save(title, artist, album, duration,
                cached.SourceId, cached.SourceName, repaired);
            restoredFromReference += count;
            lastSpacingReference = referenceName;
            _statusLabel.Text = "Word-synced · Spacing restored · " + cached.SourceName;
            _notice = $"Restored word spacing on {count} lines using {referenceName}";
            _lookupReport += $"\nWord spacing repaired on {count} cached lines " +
                $"from {referenceName}; original word timestamps preserved.";
            _preview.Invalidate();
            _projection?.Redraw();
        }

        LyricsSourceOrchestrator.Lookup ApplyPlainSpacing(
            LyricsSourceOrchestrator.Lookup value)
        {
            if (string.IsNullOrWhiteSpace(plainSpacingReference) ||
                value.Best is not { WordTimed: true, Lines: { Count: > 0 } } best)
                return value;
            var (repaired, count) = LyricWordSpacing.RestoreFromPlain(
                best.Lines, plainSpacingReference);
            return count > 0
                ? value with { Best = best with { Lines = repaired,
                    Reason = best.Reason +
                        $"; spacing corrected on {count} lines from LRCLIB plain text" },
                    Report = value.Report + $"\nWord spacing restored on {count} " +
                        "matching lines from LRCLIB plain text (timestamps unchanged)." }
                : value;
        }

        void Present(LyricsSourceOrchestrator.Lookup result, bool complete)
        {
            if (!CurrentSearch()) return;
            var best = result.Best;
            if (cached is { WordTimed: true } &&
                LyricWordSpacing.NeedsRepair(_lines))
            {
                var references = result.All
                    .Where(answer => answer.Id != cached.SourceId &&
                        answer.Lines is { Count: > 0 })
                    .SelectMany(answer => answer.Lines!)
                    .ToList();
                RepairVisibleCachedSpacing(references, null,
                    "another synchronized lyric source");
            }
            long elapsed = Math.Max(0, Environment.TickCount64 - searchStartedTick);
            bool hasLines = best is { Lines: { Count: > 0 } };
            // Never replace a good cached word-synced song with a slower
            // provider's incomplete/line-only first result. Only upgrade
            // when the fresh response is genuinely as good or better.
            bool accepted = hasLines &&
                (cached == null || LyricsResultCache.ShouldReplace(cached, best!));
            bool newResult = accepted && (
                shownSource != best!.Id || shownName != best.Name ||
                shownCount != best.Total || _lines.Count == 0);

            if (newResult)
            {
                // The first accessible provider can begin displaying lyrics
                // immediately. A later provider may upgrade line timing to
                // real word timing, or fill a missing first verse.
                _lines.Clear();
                _lines.AddRange(best!.Lines!);
                _plainLyrics = "";
                cached = null;
                shownSource = best.Id;
                shownName = best.Name;
                shownCount = best.Total;
                firstDisplayMs ??= elapsed;
                _preview.Invalidate();
                _projection?.Redraw();
            }

            _lookupReport = $"Foobar2000 metadata:\n" +
                $"Title: {title}\nArtist: {artist}\nAlbum: {album}\n" +
                $"Duration: {duration / 1000d:F1} seconds\n\n" +
                $"Lyric search elapsed: {elapsed / 1000d:F1} seconds\n" +
                $"First playable lyrics displayed after: " +
                (firstDisplayMs.HasValue ? $"{firstDisplayMs.Value / 1000d:F1} seconds"
                                         : "not available yet") + "\n" +
                $"Providers completed: {result.All.Count}/5\n\n" +
                "Sources checked:\n" + result.Report +
                "\n\nSelected: " + (best?.Name ?? "No timed lyrics yet") +
                (cached != null
                    ? "\nDisplayed immediately from cached source: " + cached.SourceName
                    : "") +
                "\n\nOnly genuine source timestamps are used." +
                (restoredFromReference > 0
                    ? $"\nCached word spacing repaired on {restoredFromReference} lines " +
                        $"from {lastSpacingReference}; word timestamps unchanged."
                    : complete && LyricWordSpacing.NeedsRepair(_lines)
                        ? "\nSome English timed lines appear to lack spaces, but no " +
                          "matching trustworthy lyric text was available to repair them."
                        : "");

            if (!hasLines)
            {
                if (complete && cached == null && _lines.Count == 0)
                {
                    _source = _plainLyrics.Length > 0 ? "LRCLIB plain lyrics"
                        : "No synchronized lyrics found";
                    _statusLabel.Text = _plainLyrics.Length > 0
                        ? "Plain lyrics · No synchronized timestamps"
                        : "No synchronized lyrics found · Sources…";
                    _notice = _plainLyrics.Length > 0
                        ? "Plain lyrics are available (no word timing)"
                        : "No matching timed lyrics. Check Sources… for the reason.";
                }
                return;
            }
            if ((newResult || complete) && cached == null)
            {
                bool introAdded = best!.Name.Contains("+ LRCLIB intro",
                    StringComparison.Ordinal);
                _source = best.Id == "lrcred" ? (introAdded
                    ? "lrc.red + LRCLIB intro" : "lrc.red") : best.Name;
                string timing = introAdded
                    ? "Word-synced + line-timed intro"
                    : best.WordTimed ? "Word-synced" : "Line-synced";
                _statusLabel.Text = $"{timing} · {best.Name}" +
                    (complete ? "" : " · refining");
                _notice = !complete
                    ? $"{best.Total} synchronized lines ready · refining sources"
                    : introAdded
                        ? $"{best.Total} lines · Opening line-timed, later word-timed"
                        : best.WordTimed
                            ? $"{best.Timed} word-timed lines · Pause or seek to test"
                            : $"{best.Total} line-timed lines · Sources… for details";
            }
        }

        try
        {
            // Stream the first valid provider result instead of waiting for
            // every service to finish or hit its 12-second timeout.
            // This fixes the 15–20s delayed lyric appearance on track change
            // while still allowing an improved word-timed source to arrive.
            var lookup = await LyricsSourceOrchestrator.QueryAsync(Client,
                title, artist, album, duration,
                async ct =>
                {
                    var synced = await Lrclib.FindAsync(
                        title, artist, album, duration, ct, plain =>
                        {
                            if (!CurrentSearch() ||
                                string.IsNullOrWhiteSpace(plain)) return;
                            plainSpacingReference = plain;
                            RepairVisibleCachedSpacing(null, plain,
                                "matching LRCLIB plain lyrics");
                            // Never replace working timed lyrics with an
                            // untimed fallback. Plain text may still repair
                            // their word spacing, without changing timing.
                            if (_lines.Count > 0) return;
                            _plainLyrics = plain;
                            _source = "LRCLIB plain lyrics";
                            _statusLabel.Text = "Plain lyrics · Seeking timed lyrics";
                            _notice = "Showing plain lyrics while other sources are checked";
                            _preview.Invalidate();
                            _projection?.Redraw();
                            if (!requested)
                                _lyricCache.SavePlain(title, artist, album, duration, plain);
                        });
                    return synced == null ? null : LrcParser.Parse(synced);
                }, token, partial =>
                    Present(ApplyPlainSpacing(partial), complete: false));
            lookup = ApplyPlainSpacing(lookup);
            Present(lookup, complete: true);
            // Store only the final selected successful result, never
            // provisional incomplete data or failed/network-timeout states.
            if (CurrentSearch() && cached == null &&
                lookup.Best is { Lines: { Count: > 0 } } final)
                _lyricCache.Save(title, artist, album, duration, final.Id,
                    final.Name, final.Lines);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!IsDisposed && !token.IsCancellationRequested)
            {
                _source = "Lyrics lookup unavailable";
                _statusLabel.Text = "Lyrics lookup failed · Source details…";
                _notice = "A source lookup failed: " + ex.Message;
                _lookupReport += "\n\nLookup error: " +
                    ex.GetType().Name + ": " + ex.Message;
            }
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "MelismaWindows/0.6.20 (Windows; https://github.com/MixterVee/Melisma-32bit)");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    private static class Lrclib
    {
        private static string Arg(string value) => Uri.EscapeDataString(value);
        private static string? Field(JsonElement item, string name) =>
            item.TryGetProperty(name, out var field) &&
            field.ValueKind == JsonValueKind.String ? field.GetString() : null;

        // Android tries exact tags, cleaned title + primary artist, then
        // a scored search. This avoids silently discarding valid lyrics
        // because Foobar tags contain a featured artist or different album.
        public static async Task<string?> FindAsync(
            string title, string artist, string album, long durationMs,
            CancellationToken token, Action<string>? onPlain = null)
        {
            string clean = AndroidLyricsMatch.CleanTitle(title);
            string primary = AndroidLyricsMatch.SplitArtists(artist).FirstOrDefault() ?? artist;
            string? plainCandidate = null;

            var exacts = new List<(string Title, string Artist, string Album, bool Duration)>
            {
                (title, artist, album, true)
            };
            if (clean != title || primary != artist || album.Length > 0 || durationMs > 0)
                exacts.Add((clean, primary, "", false));

            foreach (var exact in exacts)
            {
                if (string.IsNullOrWhiteSpace(exact.Artist)) continue;
                string url = "https://lrclib.net/api/get?track_name=" +
                    Arg(exact.Title) + "&artist_name=" + Arg(exact.Artist);
                if (exact.Album.Length > 0)
                    url += "&album_name=" + Arg(exact.Album);
                if (exact.Duration && durationMs > 0)
                    url += "&duration=" + Math.Round(durationMs / 1000d)
                        .ToString(CultureInfo.InvariantCulture);
                using var response = await Client.GetAsync(url, token);
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                    throw new HttpRequestException("LRCLIB rate limited the request");
                if (response.StatusCode == HttpStatusCode.NotFound) continue;
                response.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(
                    await response.Content.ReadAsStringAsync(token));
                var item = doc.RootElement;
                if (item.TryGetProperty("instrumental", out var instrumental) &&
                    instrumental.ValueKind == JsonValueKind.True) continue;
                var synced = Field(item, "syncedLyrics");
                if (!string.IsNullOrWhiteSpace(synced)) return synced;
                var plain = Field(item, "plainLyrics");
                if (plain is { Length: > 4 and <= 30000 }) plainCandidate ??= plain;
            }

            string searchUrl = "https://lrclib.net/api/search?track_name=" + Arg(clean);
            if (!string.IsNullOrWhiteSpace(primary))
                searchUrl += "&artist_name=" + Arg(primary);
            using var search = await Client.GetAsync(searchUrl, token);
            if (search.StatusCode == HttpStatusCode.TooManyRequests)
                throw new HttpRequestException("LRCLIB rate limited search");
            search.EnsureSuccessStatusCode();
            using var results = JsonDocument.Parse(
                await search.Content.ReadAsStringAsync(token));
            string? bestTimed = null, bestPlain = null;
            float bestTimedScore = -1f, bestPlainScore = -1f;
            if (results.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in results.RootElement.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Object) continue;
                    if (row.TryGetProperty("instrumental", out var instrumental) &&
                        instrumental.ValueKind == JsonValueKind.True) continue;
                    string candidateTitle = Field(row, "trackName") ?? "";
                    string candidateArtist = Field(row, "artistName") ?? "";
                    long candidateDuration = row.TryGetProperty("duration", out var d) &&
                        d.ValueKind == JsonValueKind.Number
                            ? (long)(d.GetDouble() * 1000d) : 0L;
                    if (!Accepts(title, artist, durationMs, candidateTitle,
                        candidateArtist, candidateDuration)) continue;
                    float score = AndroidLyricsMatch.Score(title, artist, durationMs,
                        candidateTitle, candidateArtist, candidateDuration);

                    var synced = Field(row, "syncedLyrics");
                    if (!string.IsNullOrWhiteSpace(synced) && score > bestTimedScore)
                    {
                        bestTimed = synced;
                        bestTimedScore = score;
                    }
                    var plain = Field(row, "plainLyrics");
                    if (plain is { Length: > 4 and <= 30000 } && score > bestPlainScore)
                    {
                        bestPlain = plain;
                        bestPlainScore = score;
                    }
                }
            }
            if (bestTimed != null) return bestTimed;
            onPlain?.Invoke(bestPlain ?? plainCandidate ?? "");
            return null;
        }

        internal static bool Accepts(string title, string artist, long durationMs,
            string candidateTitle, string candidateArtist, long candidateDurationMs)
        {
            if (title.Length == 0 || candidateTitle.Length == 0) return false;
            if (durationMs > 0 && candidateDurationMs > 0 &&
                Math.Abs(durationMs - candidateDurationMs) > 10000) return false;
            // Title only is ambiguous. With no artist, insist on a matching
            // recording length and canonical title before showing lyrics.
            if (string.IsNullOrWhiteSpace(artist))
                return durationMs > 0 && candidateDurationMs > 0 &&
                    Math.Abs(durationMs - candidateDurationMs) <= 5000 &&
                    string.Equals(AndroidLyricsMatch.CleanTitle(title),
                        AndroidLyricsMatch.CleanTitle(candidateTitle),
                        StringComparison.OrdinalIgnoreCase);
            return AndroidLyricsMatch.Score(title, artist, durationMs,
                candidateTitle, candidateArtist, candidateDurationMs) >= 0.62f;
        }
    }
}

internal sealed class SongOffsetStore
{
    // Timing is local to this Windows profile; no login or Firebase needed.
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MelismaUniversal", "WindowsLyricsViewer", "timing-offsets.json");
    private readonly Dictionary<string, int> _values = new(StringComparer.Ordinal);

    public SongOffsetStore()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var saved = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(_path));
            if (saved == null) return;
            foreach (var entry in saved)
                _values[entry.Key] = Math.Clamp(entry.Value, -20000, 20000);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A corrupt or inaccessible settings file must not prevent playback.
        }
    }

    private static string Key(string title, string artist, string album) =>
        string.Join("\u001f", title.Trim().ToUpperInvariant(),
            artist.Trim().ToUpperInvariant(), album.Trim().ToUpperInvariant());

    public int Read(string title, string artist, string album) =>
        _values.TryGetValue(Key(title, artist, album), out var value) ? value : 0;

    public bool TryWrite(string title, string artist, string album, int value)
    {
        var key = Key(title, artist, album);
        if (value == 0) _values.Remove(key);
        else _values[key] = Math.Clamp(value, -20000, 20000);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_values));
            File.Move(temp, _path, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}


// Restore the controller only, not the borderless second-screen projection.
// A monitor may be disconnected or its resolution/DPI may have changed since
// the last run, so saved coordinates are always clamped to a visible work area.
internal sealed class SavedControllerPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

internal static class ControllerWindowPlacement
{
    private static readonly string PathName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MelismaUniversal", "WindowsLyricsViewer", "window-placement.json");

    public static void Restore(Form window)
    {
        try
        {
            if (!File.Exists(PathName)) return;
            var saved = JsonSerializer.Deserialize<SavedControllerPlacement>(File.ReadAllText(PathName));
            if (saved == null || saved.Width < 825 || saved.Height < 590 ||
                saved.Width > 16000 || saved.Height > 16000) return;
            var wanted = new Rectangle(saved.X, saved.Y, saved.Width, saved.Height);
            var screens = Screen.AllScreens.Select(s => s.WorkingArea).ToArray();
            if (screens.Length == 0) return;
            Rectangle best = screens[0];
            long bestArea = 0;
            foreach (var area in screens)
            {
                var overlap = Rectangle.Intersect(wanted, area);
                long visible = Math.Max(0, overlap.Width) * (long)Math.Max(0, overlap.Height);
                if (visible <= bestArea) continue;
                bestArea = visible;
                best = area;
            }
            if (bestArea < 100 * 100)
                best = Screen.PrimaryScreen?.WorkingArea ?? screens[0];
            int width = Math.Min(Math.Max(saved.Width, window.MinimumSize.Width), best.Width);
            int height = Math.Min(Math.Max(saved.Height, window.MinimumSize.Height), best.Height);
            int x = bestArea < 100 * 100 ? best.Left + (best.Width - width) / 2
                : Math.Clamp(saved.X, best.Left, best.Right - width);
            int y = bestArea < 100 * 100 ? best.Top + (best.Height - height) / 2
                : Math.Clamp(saved.Y, best.Top, best.Bottom - height);
            window.StartPosition = FormStartPosition.Manual;
            window.Bounds = new Rectangle(x, y, width, height);
            if (saved.Maximized) window.WindowState = FormWindowState.Maximized;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or JsonException or ArgumentException or OverflowException)
        {
            // A corrupt or inaccessible optional profile must not block startup.
        }
    }

    public static void Save(Form window)
    {
        try
        {
            var bounds = window.WindowState == FormWindowState.Normal
                ? window.Bounds : window.RestoreBounds;
            if (bounds.Width < 825 || bounds.Height < 590) return;
            var value = new SavedControllerPlacement
            {
                X = bounds.X, Y = bounds.Y,
                Width = bounds.Width, Height = bounds.Height,
                Maximized = window.WindowState == FormWindowState.Maximized
            };
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            string temp = PathName + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, PathName, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Continue closing normally even on a read-only Windows profile.
        }
    }
}

// Property initializers are important: existing v0.5 album-art.json files
// have only Enabled and FadeSeconds. CoverFadeSeconds defaults to the
// previously hard-coded 3.4s when that setting is missing.
internal sealed class AlbumArtOptions
{
    public bool Enabled { get; set; } = true;
    public float FadeSeconds { get; set; } = 4f;
    public float CoverFadeSeconds { get; set; } = 3.4f;
}

internal sealed class AlbumArtworkState : IDisposable
{
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MelismaUniversal", "WindowsLyricsViewer", "album-art.json");

    private Bitmap? _previous;
    private Bitmap? _current;
    private ulong? _currentContentHash;
    private long _transitionTick = Environment.TickCount64;
    public bool Enabled { get; set; } = true;
    public float FadeSeconds { get; set; } = 4f;
    public float CoverFadeSeconds { get; set; } = 3.4f;
    public Image? Previous => _previous;
    // Outgoing art is permitted ONLY while its configured fade is active.
    // Previously _previous survived indefinitely when the new song had no art.
    public Image? VisiblePrevious => PanelProgress < 1f ? _previous : null;
    public Image? VisibleBackground => _current ??
        (Progress < 1f ? _previous : null);
    public Image? Current => _current;
    public float Progress => ProgressFor(FadeSeconds);
    public float PanelProgress => ProgressFor(CoverFadeSeconds);
    private float ProgressFor(float seconds) => Math.Clamp(
        (Environment.TickCount64 - _transitionTick) /
            (Math.Max(1f, seconds) * 1000f), 0f, 1f);

    public AlbumArtworkState()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var saved = JsonSerializer.Deserialize<AlbumArtOptions>(File.ReadAllText(_path));
            if (saved == null) return;
            Enabled = saved.Enabled;
            FadeSeconds = float.IsFinite(saved.FadeSeconds)
                ? Math.Clamp(saved.FadeSeconds, 1f, 10f) : 4f;
            CoverFadeSeconds = float.IsFinite(saved.CoverFadeSeconds)
                ? Math.Clamp(saved.CoverFadeSeconds, 1f, 10f) : 3.4f;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Optional display settings should never prevent lyric playback.
        }
    }

    public void SaveOptions()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(
                new AlbumArtOptions
                {
                    Enabled = Enabled,
                    FadeSeconds = FadeSeconds,
                    CoverFadeSeconds = CoverFadeSeconds
                }));
            File.Move(temp, _path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings can be adjusted for this session even on read-only profiles.
        }
    }

    public void Replace(byte[]? imageBytes)
    {
        ulong? nextHash = imageBytes is { Length: > 0 }
            ? NativeArtworkTransitionGuard.Fingerprint(imageBytes) : null;
        if (nextHash.HasValue && _current != null &&
            nextHash == _currentContentHash)
        {
            // Identical callback/catalog art must not restart the fade or
            // discard the original outgoing cover. This also prevents an
            // unnecessary same-album transition between neighboring tracks.
            return;
        }
        Bitmap? next = null;
        if (imageBytes is { Length: > 0 })
        {
            using var memory = new MemoryStream(imageBytes);
            using var decoded = Image.FromStream(memory, true, true);
            // Detach bitmap from stream and keep only decoded pixels.
            next = new Bitmap(decoded);
        }

        // Bridge v0.4 reconnects safely, but an intervening stop used to
        // call Replace(null). A rapid reopen then replaced that *null*
        // current image, disposing the still-visible outgoing cover and
        // making the replacement pop/fade in against a blank panel.
        //
        // Preserve the prior bitmap only while either user-configured
        // fade is still running. Never reuse it once both durations expire.
        if (next == null && _current == null) return;
        Bitmap? outgoing = _current;
        if (outgoing == null && _previous != null &&
            CoverFade.ReuseOutgoingAfterStop(Progress, PanelProgress))
        {
            outgoing = _previous;
            _previous = null; // transfer ownership, don't dispose bitmap
        }
        _previous?.Dispose();
        _previous = outgoing;
        _current = next;
        _currentContentHash = nextHash;
        _transitionTick = Environment.TickCount64;
    }

    public void Dispose()
    {
        _previous?.Dispose();
        _current?.Dispose();
        _previous = null;
        _current = null;
        _currentContentHash = null;
    }
}

/// <summary>
/// Shared idle-state controller for the laptop preview and full-screen TV.
/// Brief track gaps do nothing. Long pauses/stops smoothly fade to Living,
/// and the saved background is restored when playback resumes.
/// </summary>
internal sealed class PlaybackIdleBackground
{
    private long _notPlayingSince = -1;
    private long _lastTick = -1;
    public float LivingMix { get; private set; }

    public void Update(bool isPlaying, MelismaDisplaySettings settings)
    {
        long now = Environment.TickCount64;
        if (_lastTick < 0) _lastTick = now;
        long deltaMs = Math.Clamp(now - _lastTick, 0, 250);
        _lastTick = now;

        if (isPlaying)
            _notPlayingSince = -1;
        else if (_notPlayingSince < 0)
            _notPlayingSince = now;

        bool idleLongEnough = !isPlaying && _notPlayingSince >= 0 &&
            now - _notPlayingSince >=
            Math.Clamp(settings.IdleLivingDelaySeconds, 10, 15) * 1000L;
        float target = settings.IdleLivingEnabled && idleLongEnough ? 1f : 0f;
        // One user-selected fade time applies in both directions. Underlying
        // lyrics and artwork keep updating even when fully covered, so the
        // correct live content is revealed smoothly when playback resumes.
        float transitionMs = Math.Clamp(settings.IdleLivingFadeSeconds,
            2f, 12f) * 1000f;
        float step = deltaMs / transitionMs;
        LivingMix = Math.Clamp(LivingMix +
            (target > LivingMix ? step : target < LivingMix ? -step : 0f),
            0f, 1f);
    }
}

internal sealed class LyricsCanvas : Control
{
    private readonly Func<LyricFrame> _frame;
    private readonly AlbumArtworkState _artwork;
    private readonly MelismaDisplaySettings _display;
    private readonly PlaybackIdleBackground _idleBackground;
    private readonly FluidLivingRenderer _fluidLiving = new();
    private readonly bool _controllerPreview;
    private readonly List<(Image Source, int Blur, Bitmap Reduced)> _blurCache = new();
    private static readonly Color Highlight = Color.FromArgb(113, 236, 227);
    private static readonly Color Other = Color.FromArgb(142, 157, 181);
    private const float SidePadding = 26f;
    private int _lastActive = int.MinValue;
    private int _transitionFrom = -1;
    private long _transitionTick;
    private int _previewedIndex = -1;
    private string _revealedDocumentKey = "";
    private long _revealTick;
    // Layout belongs to the song and viewport, never to the highlighted
    // line. Pre-layout all lines at full-size before they scroll into view.
    private readonly List<TextLayout> _planned = new();
    private Bitmap? _energySurface;
    internal string AnimationDiagnostic { get; private set; } = "Waiting for first paint";
    private string _lastAnimationLogState="";
    private int _animationLogEvents;
    private void LogAnimationState(LyricFrame frame,string status)
    {
        if(!_controllerPreview || _animationLogEvents>=120)return;
        var style=_display.ResolveAnimation(frame.TrackEpoch);
        string key=$"{_display.AnimationStyle}/{style}/{status}/{frame.Lines.Count}/{EnergyTextures.IsValueCreated}";
        if(key==_lastAnimationLogState)return;
        _lastAnimationLogState=key;
        _animationLogEvents++;
        MelismaDisplaySettings.LogAnimation($"selected={_display.AnimationStyle} resolved={style} lines={frame.Lines.Count} texturesReady={EnergyTextures.IsValueCreated} status={status}; {AnimationDiagnostic}");
    }
    private LyricAnimationMotion.HighlightCursor HighlightCursor(LrcLine line,long pos) =>
        LyricAnimationMotion.HighlightAt(line.Words ?? Array.Empty<LrcWord>(),pos,_display.SmoothWordFill,
            w=>w.AtMs,w=>w.EndMs,w=>w.Text.Length);
    private readonly List<string> _plannedTexts = new();
    private readonly List<LrcLine> _plannedTimings = new();
    private float[] _lineCenters = [];
    private float[] _interludeCenters = [];
    private InterludeSpan? _dotGap;
    private long _dotFrameTick;
    private readonly AndroidSpring[] _dotScale = Enumerable.Range(0, 3)
        .Select(_ => new AndroidSpring(0.75f, 0.7f, 0.6f)).ToArray();
    private readonly AndroidSpring[] _dotLift = Enumerable.Range(0, 3)
        .Select(_ => new AndroidSpring(0f, 1.25f, 0.4f)).ToArray();
    private readonly AndroidSpring[] _dotOpacity = Enumerable.Range(0, 3)
        .Select(_ => new AndroidSpring(0.35f, 1f, 0.5f)).ToArray();
    private readonly AndroidSpring _wordSpring = new(1f, 0.88f, 0.64f);
    private string _wordSpringIdentity = "";
    private long _wordFrameTick;
    private float _plannedWidth = -1f, _plannedPoints = -1f, _plannedDpi = -1f;
    private string _plannedSong = "", _plannedArtist = "", _plannedFontFamily = "";
    private string _lastPlainLyrics = "";
    private int _plainScrollLines;

    // A visual row remembers its original character offset so enhanced-LRC
    // word highlighting still follows the right words after a line wraps.
    private sealed record VisualRow(string Text, int Start);
    private sealed class TextLayout : IDisposable
    {
        public required Font Font { get; init; }
        public required List<VisualRow> Rows { get; init; }
        public required float RowHeight { get; init; }
        public float TotalHeight => Rows.Count * RowHeight;
        public void Dispose() => Font.Dispose();
    }

    public LyricsCanvas(Func<LyricFrame> frame, AlbumArtworkState artwork,
        MelismaDisplaySettings display, PlaybackIdleBackground idleBackground,
        bool controllerPreview = false)
    {
        _frame = frame;
        _artwork = artwork;
        _display = display;
        _idleBackground = idleBackground;
        _controllerPreview = controllerPreview;
        if(controllerPreview && (LyricAnimationMotion.IsEnergy(display.AnimationStyle) || display.AnimationStyle==MelismaLyricAnimation.Random))
        {
            _=EnergyTextures.Value;
            MelismaDisplaySettings.LogAnimation("energy textures initialized at canvas creation");
        }
        // Paint background, art and lyrics together in a single buffered
        // frame. Separate background erases can cause a brief visible flash,
        // especially in the smaller controller preview.
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = Color.FromArgb(17, 23, 39);
        Dock = DockStyle.Fill;
        MouseWheel += (_, e) =>
        {
            _plainScrollLines = Math.Max(0, _plainScrollLines - Math.Sign(e.Delta) * 3);
            Invalidate();
        };
    }

    // Render a dedicated 1280x720 off-screen TV canvas for the local
    // Chrome Cast tab. Reuses this exact renderer (with all animation,
    // artwork, source attribution and synchronization); no parallel lyric
    // engine, external MP3 streaming or additional 25ms paint timer.
    internal byte[] RenderCastJpeg()
    {
        using var bitmap = new Bitmap(1280, 720, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            using var paint = new PaintEventArgs(graphics,
                new Rectangle(0, 0, 1280, 720));
            OnPaint(paint);
        }
        using var bytes = new MemoryStream();
        var encoder = ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(x => x.MimeType == "image/jpeg");
        if (encoder == null)
            bitmap.Save(bytes, ImageFormat.Jpeg);
        else
        {
            using var parameters = new EncoderParameters(1);
            parameters.Param[0] = new EncoderParameter(
                System.Drawing.Imaging.Encoder.Quality, 78L);
            bitmap.Save(bytes, encoder, parameters);
        }
        return bytes.ToArray();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // OnPaint always fills the entire canvas with the gradient and optional
        // cover art, so a separate erase would only make flicker more likely.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        DrawArtworkBackground(g);
        var frame = _frame();
        if (_display.Layout == MelismaViewMode.Cinema)
            DrawCinemaPanel(g, frame);
        var region = LyricsArea;
        var textClip = g.Save();
        g.SetClip(region, CombineMode.Intersect);

        if (frame.Lines.Count == 0)
        {
            AnimationDiagnostic=$"Selected: {_display.AnimationStyle}; waiting for timed lyrics";
            LogAnimationState(frame,"waiting for timed lyrics");
            ClearPlan();
            _lastActive = int.MinValue;
            _transitionFrom = -1;
            _previewedIndex = -1;
            _revealedDocumentKey = "";
            if (!string.IsNullOrWhiteSpace(frame.PlainLyrics))
                DrawPlainLyrics(g, frame.PlainLyrics);
            else
            {
                DrawBouncingDots(g, Environment.TickCount64);
                string display = frame.Message.Contains("No matching", StringComparison.OrdinalIgnoreCase)
                    ? "No synchronized lyrics found" : "Looking for lyrics…";
                DrawMessage(g, display, Height * 0.58f, 20, Color.White, true);
                DrawMessage(g, frame.Message, Height * 0.67f, 12, Other, false);
            }
            g.Restore(textClip);
            DrawIdleTakeover(g);
            return;
        }

        // Android displays upcoming lyric lines even during an instrumental
        // introduction: the three dots are one row in its lyric layout, not
        // a full-screen replacement for the text. Windows v0.6.9 mistakenly
        // returned here, hiding ALL 57 lines until the first vocal timestamp.
        EnsurePlan(g, frame);

        var interludeWindow = LyricsInterlude.Around(frame.Lines,
            frame.LyricPositionMs);
        bool inGap = interludeWindow.HasValue;
        // Keep the dot row visible into its final landing. v0.6.16
        // stopped painting 500ms early, while its Y spring was raised.
        // The final dot now rests on its baseline just before vocals start.
        bool showDots = inGap;

        // A successful cache/provider result becomes readable right away.
        // Fade only the presentation; the actual lyric times stay unchanged.
        string documentKey = LyricPreviewMotion.DocumentKey(
            frame.TrackEpoch, frame.Song, frame.Artist,
            frame.Lines.Count, frame.Lines[0].AtMs, frame.Lines[^1].AtMs);
        long paintTick = Environment.TickCount64;
        if (_revealedDocumentKey != documentKey)
        {
            _revealedDocumentKey = documentKey;
            _revealTick = paintTick;
        }
        float reveal = LyricPreviewMotion.Reveal(paintTick - _revealTick);
        int active = frame.ActiveIndex;
        // Approach the next lyric during the interlude; no second jump at onset.
        var completedGap = !inGap && active >= 0 &&
            active < frame.Lines.Count
                ? LyricsInterlude.Before(frame.Lines, active) : null;
        bool exitGap = completedGap.HasValue &&
            frame.LyricPositionMs >= completedGap.Value.EndMs &&
            frame.LyricPositionMs <
                completedGap.Value.EndMs + AndroidInterludeRow.ExitScrollDurationMs;
        if (active != _lastActive)
        {
            // If we spent the instrumental gap reading the incoming line,
            // do not jump back to the previous line when singing begins.
            _transitionFrom = active == _previewedIndex ? -1 : _lastActive;
            _lastActive = active;
            _transitionTick = paintTick;
        }

        int center = Math.Clamp(active < 0 ? 0 : active, 0, _planned.Count - 1);
        int upcoming = inGap
            ? LyricPreviewMotion.UpcomingIndex(active, _planned.Count) : -1;
        if (upcoming >= 0) _previewedIndex = upcoming;
        else if (active != _previewedIndex) _previewedIndex = -1;
        bool animate = !inGap && active >= 0 && _transitionFrom >= 0 &&
                       Math.Abs(active - _transitionFrom) == 1;
        float progress = animate
            ? Math.Clamp((Environment.TickCount64 - _transitionTick) / 340f, 0f, 1f)
            : 1f;
        float eased = progress * progress * (3f - 2f * progress);

        // All lines have a stable, precomputed vertical position. Interpolate
        // the viewport between those positions; never recalculate positions
        // when a line becomes highlighted or its rendered font grows.
        float anchor = _lineCenters[center];
        if (inGap && upcoming >= 0 &&
            upcoming < _interludeCenters.Length &&
            !float.IsNaN(_interludeCenters[upcoming]))
        {
            // Android's active element is the interlude ROW inserted before
            // the next lyric, focused at 42% of the screen. Preview lyrics
            // stay in the same scrolling layout above and below it.
            anchor = AndroidInterludeRow.Focus(interludeWindow!.Value,
                frame.LyricPositionMs, _interludeCenters[upcoming],
                _lineCenters[upcoming],
                active >= 0 ? _lineCenters[active] : null);
        }
        else if (exitGap &&
            center < _interludeCenters.Length &&
            !float.IsNaN(_interludeCenters[center]))
        {
            // Keep this after-gap glide purely presentational; word/cyan
            // timing already follows frame.LyricPositionMs independently.
            anchor = AndroidInterludeRow.ExitFocus(completedGap!.Value,
                frame.LyricPositionMs, _interludeCenters[center],
                _lineCenters[center]);
        }
        else if (animate)
        {
            anchor = _lineCenters[_transitionFrom] +
                (_lineCenters[center] - _lineCenters[_transitionFrom]) * eased;
        }

        var style = _display.ResolveAnimation(frame.TrackEpoch);
        if(LyricAnimationMotion.IsEnergy(style)) _=EnergyTextures.Value;
        var vocalOwners=inGap?Array.Empty<int>():VocalOwners(frame,frame.LyricPositionMs,active);
        AnimationDiagnostic=$"Selected: {_display.AnimationStyle}; resolved: {style}; line: {active+1}; {(inGap?"interlude":"painting")}";
        for (int index = 0; index < _planned.Count; index++)
        {
            bool singing=vocalOwners.Contains(index);
            if (_display.MinimalMode && index < active && !singing) continue;
            var layout = _planned[index];
            float y = Height * AndroidInterludeRow.FocusFraction +
                _lineCenters[index] - anchor;
            if (y + layout.TotalHeight / 2f < 0 ||
                y - layout.TotalHeight / 2f > Height) continue;

            // The controller has a much shorter lyric viewport than the TV.
            // Make partially exposed top/bottom lines ease into visibility
            // rather than flash as glyphs enter/leave the clipped edge.
            float edgeOpacity = _controllerPreview
                ? PreviewEdgeOpacity(y, layout.TotalHeight) : 1f;
            if (edgeOpacity <= 0f) continue;
            if (_controllerPreview) y = (float)Math.Round(y);

            // A line is not still being sung just because it was the last
            // timestamp seen. In a true interlude it dims while the next
            // (already visible) line stays legible but NOT cyan.
            float emphasis = inGap ? 0f :
                index == active ? eased : singing ? 0.82f :
                animate && index == _transitionFrom ? 1f - eased : 0f;
            var baseColor = index < active || (inGap && index == active)
                ? Color.FromArgb(158, 109, 133)
                : inGap && index == upcoming
                    ? Color.FromArgb(194, 207, 224) : Other;
            var color = Blend(baseColor, Highlight, emphasis);
            var line = frame.Lines[index];
            float? playedCharacters = null;
            if (singing && line.Words is { Count: > 0 })
            {
                var cursor=HighlightCursor(line,frame.LyricPositionMs);
                playedCharacters=Math.Clamp(cursor.Characters,0f,line.Text.Length);
            }
            // Paint the animated word ONCE. v0.6.6 first painted the
            // complete line and then painted the larger word over itself,
            // creating the visibly doubled/overlapping letters in Edamame.
            // Exclude the active word from the normal row paint, then
            // render that one word at its measured position.
            // Do not delay the beginning of word growth until 70% of the
            // line scroll animation: that gate suddenly switched from the
            // base font to the enlarged overlay mid-word (a visible pop).
            AnimatedWord? animated = singing &&
                LyricAnimationMotion.RequiresWordGeometry(style) && !LyricAnimationMotion.IsEnergy(style)
                    ? LocateAnimatedWord(layout, line, frame.LyricPositionMs)
                    : null;
            // Only Android enlargement masks/replaces the original word.
            // Ball, underline and glow decorate the existing full-size row;
            // Highlight only never adds extra rendering or movement.
            bool enlarged = animated.HasValue &&
                LyricAnimationMotion.UsesEnlargement(style);
            DrawLayout(g, layout, y, playedCharacters.HasValue ? Other : color,
                playedCharacters, emphasis, edgeOpacity * reveal,
                enlarged ? animated : null,style,frame.LyricPositionMs);
            if (animated.HasValue)
            {
                if (enlarged)
                    DrawActiveWordOverlay(g, layout, y, line,
                        animated.Value, emphasis, edgeOpacity * reveal, style, frame.LyricPositionMs);
                else
                    DrawAlternativeWordEffect(g, layout, y, line,
                        animated.Value, edgeOpacity * reveal, style, frame.LyricPositionMs);
            }
        }

        if (showDots && upcoming >= 0 &&
            upcoming < _interludeCenters.Length &&
            !float.IsNaN(_interludeCenters[upcoming]))
        {
            // Android's three bullet glyphs occupy their own LEFT-ALIGNED
            // row, BEFORE the upcoming lyric, not below it or centered as
            // a floating overlay. Each dot owns a third of the gap.
            float dotsY = Height * AndroidInterludeRow.FocusFraction +
                _interludeCenters[upcoming] - anchor;
            DrawAndroidInterlude(g, interludeWindow!.Value,
                frame.LyricPositionMs, dotsY, upcoming, reveal);
        }
        if (style == MelismaLyricAnimation.SoapBubbles)
            DrawSoapBubbles(g, frame, anchor, reveal);
        if (LyricAnimationMotion.IsEnergy(style))
            DrawContinuousEnergy(g,frame,active,anchor,reveal,style,inGap,vocalOwners);
        LogAnimationState(frame,AnimationDiagnostic.Contains("rendered")?"rendered":AnimationDiagnostic.Contains("no usable")?"no usable word geometry":AnimationDiagnostic.Contains("no word timing")?"no word timing":inGap?"interlude":AnimationDiagnostic.Contains("outside viewport")?"outside viewport":"paint");
        g.Restore(textClip);
        DrawSourceCredit(g, frame);
        DrawIdleTakeover(g);
    }

    private void DrawPlainLyrics(Graphics g, string plain)
    {
        // A real Android fallback: static text is displayed without
        // inventing any lyric timing. Mouse wheel scrolls through lines.
        if (_lastPlainLyrics != plain)
        {
            _lastPlainLyrics = plain;
            _plainScrollLines = 0;
        }
        var area = LyricsArea;
        var rect = RectangleF.Inflate(area, -Math.Min(38f, area.Width * 0.07f), -12f);
        float points = Math.Clamp(rect.Width / 37f, 14f, 24f) * _display.FontScale;
        using var heading = new Font("Segoe UI", Math.Clamp(points * 0.65f, 10f, 15f),
            FontStyle.Bold);
        using var font = new Font(_display.FontFamily, points, FontStyle.Regular);
        using var textBrush = new SolidBrush(Color.FromArgb(233, 226, 240, 245));
        using var headingBrush = new SolidBrush(Highlight);
        g.DrawString("PLAIN LYRICS · NOT SYNCHRONIZED · SCROLL WITH MOUSE WHEEL",
            heading, headingBrush, new RectangleF(rect.Left, rect.Top, rect.Width, 35f));
        string[] rows = plain.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        float top = rect.Top + 37f;
        float lineHeight = Math.Max(23f, font.GetHeight(g) * 1.27f);
        int showing = Math.Max(1, (int)((rect.Bottom - top) / lineHeight));
        _plainScrollLines = Math.Clamp(_plainScrollLines, 0, Math.Max(0, rows.Length - showing));
        using var format = new StringFormat
        {
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
            Alignment = _display.Layout == MelismaViewMode.Lyrics
                ? StringAlignment.Center : StringAlignment.Near
        };
        for (int i = _plainScrollLines;
            i < Math.Min(rows.Length, _plainScrollLines + showing); i++)
            g.DrawString(rows[i].Trim(), font, textBrush,
                new RectangleF(rect.Left, top + (i - _plainScrollLines) * lineHeight,
                    rect.Width, lineHeight), format);
    }

    private void DrawAndroidInterlude(Graphics g, InterludeSpan gap,
        long positionMs, float centerY, int upcoming, float reveal)
    {
        // Actual Android behaviour: LyricsLayout.interludeLayout allocates
        // three BULLET glyphs in a left-aligned row before the next lyric.
        // Each dot uses its own 1/3-gap window with spring-driven opacity,
        // scale and lift. No repeating 1.8s loading-spinner animation.
        long now = Environment.TickCount64;
        if (_dotGap != gap)
        {
            _dotGap = gap;
            _dotFrameTick = now;
            for (int i = 0; i < 3; i++)
            {
                _dotScale[i].Snap(0.75f);
                _dotLift[i].Snap(0f);
                _dotOpacity[i].Snap(_display.SimpleMode ? 0.27f : 0.35f);
            }
        }
        float dt = Math.Clamp((now - _dotFrameTick) / 1000f, 0f, 1f / 15f);
        _dotFrameTick = now;

        float fontPoints = _planned[upcoming].Font.SizeInPoints *
            AndroidInterludeRow.DotFontMultiplier;
        using var measuringFont = new Font(_display.FontFamily, fontPoints,
            FontStyle.Bold);
        float dotWidth = TextWidth(g, "•", measuringFont);
        float dotFontPx = fontPoints * g.DpiY / 72f;
        float gapPx = dotFontPx * AndroidInterludeRow.DotGapMultiplier;
        float left = LyricsArea.Left + SidePadding;
        if (_display.Layout == MelismaViewMode.Lyrics &&
            _planned[upcoming].Rows.Count > 0)
        {
            float width = Math.Max(1f, LyricsArea.Width - 2f * SidePadding);
            float rowWidth = dotWidth * 3f + gapPx * 2f;
            left = LyricRowAlignment.RowLeft(left, width, rowWidth, true);
        }
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };

        // The original Android dot timings still end 500ms before vocals,
        // leaving a short settle interval. Do not fade out that entire
        // interval as Windows did: the final dot must be SEEN landing.
        float outOpacity = AndroidInterludeRow.FinalDotsOpacity(gap, positionMs);
        for (int i = 0; i < 3; i++)
        {
            float t = AndroidInterludeRow.DotProgress(gap, positionMs, i);
            _dotScale[i].SetGoal(AndroidInterludeRow.DotScale(t));
            _dotLift[i].SetGoal(AndroidInterludeRow.DotLift(t));
            _dotOpacity[i].SetGoal(AndroidInterludeRow.DotOpacity(t, _display.SimpleMode));
            float scale = Math.Clamp(_dotScale[i].Step(dt), 0.65f, 1.2f);
            float lift = _dotLift[i].Step(dt) * dotFontPx;
            if (i == 2)
                lift *= AndroidInterludeRow.FinalDotLandingFactor(gap, positionMs);
            float alpha = Math.Clamp(_dotOpacity[i].Step(dt) * reveal *
                outOpacity, 0f, 1f);
            if (alpha < 0.01f) continue;
            using var font = new Font(_display.FontFamily,
                fontPoints * 0.75f * scale, FontStyle.Bold);
            float x = left + i * (dotWidth + gapPx);
            var dotRect = new RectangleF(x,
                centerY - dotFontPx * 0.7f + lift,
                dotWidth + 8f, dotFontPx * 1.5f);
            using var halo = new SolidBrush(Color.FromArgb(
                Math.Clamp((int)(38f * alpha), 0, 255), Highlight));
            using var white = new SolidBrush(Color.FromArgb(
                Math.Clamp((int)(255f * alpha), 0, 255), Color.White));
            var glowRect = dotRect;
            glowRect.Offset(0f, 0.9f);
            g.DrawString("•", font, halo, glowRect, format);
            g.DrawString("•", font, white, dotRect, format);
        }
    }

    private void DrawBouncingDots(Graphics g, long clockMs,
        float? centerY = null, float fade = 1f)
    {
        // Three round dots rise in sequence. The animation is subtle enough
        // for a TV, yet legible in the controller's smaller preview.
        var area = LyricsArea;
        float radius = Math.Clamp(area.Width / 90f, 4.5f, 10.5f);
        float separation = radius * 3.5f;
        float left = area.Left + area.Width * 0.5f - separation;
        float middle = centerY ?? (area.Top + area.Height * 0.5f);
        float phase = (float)((clockMs % 1800 + 1800) % 1800) / 1800f;
        for (int i = 0; i < 3; i++)
        {
            float wave = (1f - MathF.Cos(2f * MathF.PI * (phase - i * 0.18f))) * 0.5f;
            wave *= wave * (3f - 2f * wave);
            float size = radius * (0.83f + 0.23f * wave);
            float y = middle - radius * 1.35f * wave;
            int alpha = Math.Clamp((int)((115f + 140f * wave) *
                Math.Clamp(fade, 0f, 1f)), 0, 255);
            using var brush = new SolidBrush(Color.FromArgb(alpha, Highlight));
            g.FillEllipse(brush, left + separation * i - size, y - size,
                size * 2f, size * 2f);
        }
    }

    private void DrawSourceCredit(Graphics g, LyricFrame frame)
    {
        // lrc.red requires visible attribution and a link to its source.
        if (!frame.Source.StartsWith("lrc.red", StringComparison.OrdinalIgnoreCase)) return;
        using var font = new Font("Segoe UI", 9.5f);
        using var brush = new SolidBrush(Color.FromArgb(210, 216, 225, 236));
        using var align = new StringFormat { Alignment = StringAlignment.Center };
        var area = LyricsArea;
        g.DrawString("Lyrics: lrc.red · https://lrc.red",
            font, brush, new RectangleF(area.Left, Height - 27f,
                area.Width, 22f), align);
    }

    // Drawn LAST, outside the lyric-column clip. This is a screensaver,
    // not a background overlay: at full opacity it hides the album panel,
    // song title, lyrics, and every other element of the TV canvas.
    // The playback clock and underlying lyric layout keep running.
    private void DrawIdleTakeover(Graphics g)
    {
        if (_idleBackground.LivingMix <= 0.001f) return;
        // Idle takeover uses the same smoothly blended palette as regular
        // Living background; stopping playback must not snap its colours.
        _fluidLiving.DrawTransition(g, ClientRectangle,
            _artwork.Enabled ? _artwork.Previous : null,
            _artwork.Enabled ? _artwork.Current : null,
            _artwork.Progress, _idleBackground.LivingMix);
    }

    private RectangleF LyricsArea
    {
        get
        {
            if (_display.Layout != MelismaViewMode.Cinema)
                return ClientRectangle;
            float panelWidth = Width * 0.42f;
            if (_display.ArtworkSide == ArtworkPanelSide.Left)
                return new RectangleF(panelWidth, 0, Width - panelWidth, Height);
            return new RectangleF(0, 0, Width - panelWidth, Height);
        }
    }

    private RectangleF MediaArea
    {
        get
        {
            float panelWidth = Width * 0.42f;
            return _display.ArtworkSide == ArtworkPanelSide.Left
                ? new RectangleF(0, 0, panelWidth, Height)
                : new RectangleF(Width - panelWidth, 0, panelWidth, Height);
        }
    }

    private float PreviewEdgeOpacity(float y, float lineHeight)
    {
        float transition = Math.Clamp(Height * 0.16f, 40f, 85f);
        float topGap = y - lineHeight * 0.5f;
        float bottomGap = Height - (y + lineHeight * 0.5f);
        // Allow a little text to show while crossing the boundary, but
        // smoothly suppress half-clipped characters near both edges.
        float top = Math.Clamp((topGap + lineHeight * 0.25f) / transition, 0f, 1f);
        float bottom = Math.Clamp((bottomGap + lineHeight * 0.25f) / transition, 0f, 1f);
        float strength = Math.Min(top, bottom);
        return strength * strength * (3f - 2f * strength);
    }

    private static Color Sample(Image? image, float x, float y, Color fallback)
    {
        try
        {
            if (image is Bitmap bitmap && bitmap.Width > 0 && bitmap.Height > 0)
                return bitmap.GetPixel(
                    Math.Clamp((int)(bitmap.Width * x), 0, bitmap.Width - 1),
                    Math.Clamp((int)(bitmap.Height * y), 0, bitmap.Height - 1));
        }
        catch (Exception) { /* A missing/invalid image falls back to the palette. */ }
        return fallback;
    }

    private void DrawArtworkBackground(Graphics g)
    {
        var selected = _display.Background == MelismaBackgroundStyle.Auto
            ? MelismaBackgroundStyle.Living : _display.Background;
        DrawBackgroundStyle(g, selected, 1f);

        // The idle full-screen Living takeover is drawn *after* the Cinema
        // panel and the lyrics, not here. Changing the saved background is
        // never necessary.
    }

    private void DrawBackgroundStyle(Graphics g, MelismaBackgroundStyle style,
        float layerOpacity)
    {
        layerOpacity = Math.Clamp(layerOpacity, 0f, 1f);
        if (layerOpacity <= 0f) return;

        if (style == MelismaBackgroundStyle.Living)
        {
            // The previous version selected Current immediately, bypassing
            // the 1–10s artwork fade entirely in the default Living mode.
            _fluidLiving.DrawTransition(g, ClientRectangle,
                _artwork.Enabled ? _artwork.Previous : null,
                _artwork.Enabled ? _artwork.Current : null,
                _artwork.Progress, layerOpacity);
            // Darken the regular Living BACKGROUND for readable lyrics.
            // The idle screensaver is intentionally shown without this scrim.
            using var veil = new SolidBrush(Color.FromArgb(
                (int)(112f * layerOpacity), 8, 12, 25));
            g.FillRectangle(veil, ClientRectangle);
            return;
        }

        if (style == MelismaBackgroundStyle.Black)
        {
            if (layerOpacity >= 1f) g.Clear(Color.Black);
            else
            {
                using var black = new SolidBrush(Color.FromArgb(
                    (int)(255f * layerOpacity), Color.Black));
                g.FillRectangle(black, ClientRectangle);
            }
            return;
        }

        var current = _artwork.Enabled ? _artwork.Current : null;
        var previous = _artwork.Enabled ? _artwork.Previous : null;
        float progress = _artwork.Progress;
        // The palette must transition too: sampling only the incoming cover
        // switched colours abruptly on the very first frame.
        DrawPalette(g, previous, current, progress,
            style is MelismaBackgroundStyle.Living
                or MelismaBackgroundStyle.LivingClassic, layerOpacity);

        if (style is MelismaBackgroundStyle.Colour
            or MelismaBackgroundStyle.LivingClassic) return;

        if (!_artwork.Enabled) return;

        int blur = style == MelismaBackgroundStyle.Living
            ? 30 : _display.CoverBlur;
        float opacity = (style == MelismaBackgroundStyle.Living ? 0.56f : 0.76f)
            * layerOpacity;

        Rectangle target = ClientRectangle;
        if (style == MelismaBackgroundStyle.Living)
        {
            float t = Environment.TickCount64 / 1000f;
            int marginX = (int)(Width * 0.065f);
            int marginY = (int)(Height * 0.065f);
            target = new Rectangle(
                -marginX + (int)(MathF.Sin(t * 0.13f) * marginX * 0.45f),
                -marginY + (int)(MathF.Cos(t * 0.10f) * marginY * 0.45f),
                Width + marginX * 2, Height + marginY * 2);
        }
        if (previous != null && progress < 1f)
            DrawCover(g, ReducedCover(previous, blur),
                opacity * (1f - progress), target);
        if (current != null && progress > 0f)
            DrawCover(g, ReducedCover(current, blur), opacity * progress, target);

        if (previous != null || current != null)
        {
            using var scrim = new SolidBrush(Color.FromArgb(
                (int)(157f * layerOpacity), 8, 12, 25));
            g.FillRectangle(scrim, ClientRectangle);
        }
    }

    private void DrawPalette(Graphics g, Image? previous, Image? current,
        float progress, bool moving, float layerOpacity)
    {
        var one = Blend(
            Sample(previous, 0.24f, 0.28f, Color.FromArgb(42, 73, 107)),
            Sample(current, 0.24f, 0.28f, Color.FromArgb(42, 73, 107)),
            previous == null && current == null ? 1f : progress);
        var two = Blend(
            Sample(previous, 0.75f, 0.68f, Color.FromArgb(91, 36, 99)),
            Sample(current, 0.75f, 0.68f, Color.FromArgb(91, 36, 99)),
            previous == null && current == null ? 1f : progress);
        float motion = moving ? MathF.Sin(Environment.TickCount64 / 4800f) * 0.18f : 0f;
        float angle = 38f + motion * 115f;
        int alpha = Math.Clamp((int)(255f * layerOpacity), 0, 255);
        using var fill = new LinearGradientBrush(ClientRectangle,
            Color.FromArgb(alpha, Darken(one, 0.40f)),
            Color.FromArgb(alpha, Darken(two, 0.43f)), angle);
        g.FillRectangle(fill, ClientRectangle);
        using var veil = new SolidBrush(Color.FromArgb(
            (int)(75f * layerOpacity), 5, 11, 27));
        g.FillRectangle(veil, ClientRectangle);
    }

    private static Color Darken(Color c, float amount) =>
        Color.FromArgb((int)(c.R * amount),
                       (int)(c.G * amount), (int)(c.B * amount));

    private Image ReducedCover(Image source, int blur)
    {
        if (blur <= 0) return source;
        blur = Math.Clamp(blur, 0, 67);
        foreach (var item in _blurCache)
            if (ReferenceEquals(item.Source, source) && item.Blur == blur)
                return item.Reduced;

        int target = Math.Clamp((int)(320f / (1f + blur / 4f)), 12, 320);
        var reduced = new Bitmap(target, target);
        using (var g = Graphics.FromImage(reduced))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, new Rectangle(0, 0, target, target));
        }
        _blurCache.Add((source, blur, reduced));
        while (_blurCache.Count > 2)
        {
            _blurCache[0].Reduced.Dispose();
            _blurCache.RemoveAt(0);
        }
        return reduced;
    }

    private static void DrawCover(Graphics g, Image image, float opacity,
        Rectangle target)
    {
        if (target.Width <= 0 || target.Height <= 0 || opacity <= 0f ||
            image.Width <= 0 || image.Height <= 0) return;
        float imageRatio = image.Width / (float)image.Height;
        float viewRatio = target.Width / (float)target.Height;
        float croppedWidth = image.Width;
        float croppedHeight = image.Height;
        if (imageRatio > viewRatio) croppedWidth = image.Height * viewRatio;
        else croppedHeight = image.Width / viewRatio;

        float x = (image.Width - croppedWidth) * 0.5f;
        float y = (image.Height - croppedHeight) * 0.5f;
        using var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix
        {
            Matrix33 = Math.Clamp(opacity, 0f, 1f)
        });
        g.DrawImage(image, target, x, y, croppedWidth, croppedHeight,
            GraphicsUnit.Pixel, attributes);
    }

    private void DrawCinemaPanel(Graphics g, LyricFrame frame)
    {
        RectangleF area = MediaArea;
        // The media and lyric zones are layout bounds only, not visually
        // separate panels. The full-screen background flows continuously
        // underneath both columns, with no shade or divider line.
        float pad = Math.Clamp(area.Width * 0.065f, 13f, 36f);
        float maxCover = Math.Min(area.Width - pad * 2f, area.Height * 0.58f);
        maxCover = Math.Max(20f, maxCover);
        float top = Math.Max(10f, area.Height * 0.10f);
        var coverBox = new Rectangle(
            (int)(area.Left + (area.Width - maxCover) / 2f),
            (int)top, (int)maxCover, (int)maxCover);
        using (var backing = new SolidBrush(Color.FromArgb(180, 20, 25, 39)))
            g.FillRectangle(backing, coverBox);

        if (_artwork.Enabled)
        {
            float fade = _artwork.PanelProgress; // User-selected cover transition.
            // Keep the outgoing cover fully opaque underneath the incoming
            // one. Fading both against a dark backing made the old cover
            // appear to disappear before the replacement was visible.
            if (_artwork.Previous != null && fade < 1f)
                DrawCover(g, _artwork.Previous,
                    CoverFade.OldOpacity(fade, _artwork.Current != null), coverBox);
            if (_artwork.Current != null && fade > 0f)
                DrawCover(g, _artwork.Current, CoverFade.NewOpacity(fade), coverBox);
        }
        if (!_artwork.Enabled || _artwork.Current == null && _artwork.VisiblePrevious == null)
        {
            using var markFont = new Font("Segoe UI Symbol", Math.Clamp(maxCover / 5f, 14, 54));
            using var mark = new SolidBrush(Color.FromArgb(180, 198, 216, 230));
            using var center = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString("♪", markFont, mark, coverBox, center);
        }

        float textTop = coverBox.Bottom + Math.Clamp(area.Height * 0.035f, 10f, 25f);
        float textHeight = Math.Max(48f, area.Bottom - textTop - 9f);
        using var titleFont = new Font("Segoe UI",
            Math.Clamp(area.Width / 21f, 13f, 23f), FontStyle.Bold);
        using var artistFont = new Font("Segoe UI",
            Math.Clamp(area.Width / 29f, 11f, 17f));
        using var titleBrush = new SolidBrush(Color.White);
        using var artistBrush = new SolidBrush(Color.FromArgb(205, 199, 212, 226));
        // A subtle shadow just under the text preserves readability over
        // light album artwork without tinting the entire Cinema column.
        using var textShadow = new SolidBrush(Color.FromArgb(150, 0, 0, 0));
        using var alignment = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Near,
            Trimming = StringTrimming.EllipsisWord
        };
        var titleRect = new RectangleF(area.Left + pad, textTop,
            area.Width - pad * 2f, Math.Min(65f, textHeight * 0.58f));
        var titleShadowRect = titleRect;
        titleShadowRect.Offset(1.5f, 2f);
        g.DrawString(frame.Song, titleFont, textShadow, titleShadowRect, alignment);
        g.DrawString(frame.Song, titleFont, titleBrush, titleRect, alignment);
        if (frame.Artist.Length > 0)
        {
            var artistRect = new RectangleF(area.Left + pad,
                titleRect.Bottom + 5f, area.Width - pad * 2f,
                Math.Max(15f, textHeight - titleRect.Height - 8f));
            var artistShadowRect = artistRect;
            artistShadowRect.Offset(1f, 2f);
            g.DrawString(frame.Artist, artistFont, textShadow, artistShadowRect, alignment);
            g.DrawString(frame.Artist, artistFont, artistBrush, artistRect, alignment);
        }
    }

    private void ClearPlan()
    {
        foreach (var layout in _planned) layout.Dispose();
        _planned.Clear();
        _plannedTexts.Clear();
        _plannedTimings.Clear();
        _lineCenters = [];
        _plannedWidth = -1;
        _plannedPoints = -1;
        _plannedDpi = -1;
        _plannedSong = "";
        _plannedArtist = "";
        _plannedFontFamily = "";
    }

    private void EnsurePlan(Graphics g, LyricFrame frame)
    {
        float availableWidth = Math.Max(1f, LyricsArea.Width - 2f * SidePadding);
        float preferredPoints = Math.Clamp(LyricsArea.Width / 31f, 20f, 43f) *
            _display.FontScale;
        bool changed = _planned.Count != frame.Lines.Count ||
            _plannedWidth != availableWidth ||
            _plannedPoints != preferredPoints ||
            _plannedDpi != g.DpiY ||
            _plannedFontFamily != _display.FontFamily ||
            _plannedSong != frame.Song || _plannedArtist != frame.Artist;
        if (!changed)
        {
            for (int i = 0; i < frame.Lines.Count; i++)
            {
                if (_plannedTexts[i] == frame.Lines[i].Text &&
                    ReferenceEquals(_plannedTimings[i],frame.Lines[i])) continue;
                changed = true;
                break;
            }
        }
        if (!changed) return;

        ClearPlan();
        _plannedWidth = availableWidth;
        _plannedPoints = preferredPoints;
        _plannedDpi = g.DpiY;
        _plannedSong = frame.Song;
        _plannedArtist = frame.Artist;
        _plannedFontFamily = _display.FontFamily;
        _lineCenters = new float[frame.Lines.Count];
        _interludeCenters = Enumerable.Repeat(float.NaN,
            frame.Lines.Count).ToArray();

        float fontPx = preferredPoints * g.DpiY / 72f;
        float interludeHeight = AndroidInterludeRow.Height(fontPx,
            _controllerPreview);
        for (int i = 0; i < frame.Lines.Count; i++)
        {
            var lyric = frame.Lines[i];
            // Keep a full-sized, stable layout, like Android. Neither the
            // line's font size nor its left edge should shift when sung.
            _planned.Add(MakeLayout(g, lyric.Text, preferredPoints,
                true, availableWidth * 0.96f));
            _plannedTexts.Add(lyric.Text);
            _plannedTimings.Add(lyric);

            // Android Lyrics.withInterludes inserts a real dot row BEFORE
            // each vocal that follows >=3s without vocals. Reserve its
            // height in the permanent layout, even when dots are hidden.
            var gap = LyricsInterlude.Before(frame.Lines, i);
            if (i == 0)
            {
                if (gap.HasValue)
                    _interludeCenters[0] = AndroidInterludeRow.IntroCenter(
                        _lineCenters[0], _planned[0].TotalHeight, interludeHeight);
            }
            else
            {
                _lineCenters[i] = _lineCenters[i - 1] +
                    Separation(_planned[i - 1], _planned[i]) +
                    (gap.HasValue ? interludeHeight : 0f);
                if (gap.HasValue)
                    _interludeCenters[i] = AndroidInterludeRow.BetweenCenter(
                        _lineCenters[i - 1], _lineCenters[i]);
            }
        }
        _lastActive = int.MinValue;
        _transitionFrom = -1;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ClearPlan();
            _energySurface?.Dispose();
            foreach (var cached in _blurCache) cached.Reduced.Dispose();
            _blurCache.Clear();
            _fluidLiving.Dispose();
        }
        base.Dispose(disposing);
    }

    private float Separation(TextLayout left, TextLayout right)
    {
        float originalSpacing = Math.Clamp(Height / 6.5f, 52f, 105f);
        float breathingRoom = Math.Clamp(Height / 55f, 10f, 21f);
        return Math.Max(originalSpacing,
            (left.TotalHeight + right.TotalHeight) / 2f + breathingRoom);
    }

    private static Color Blend(Color a, Color b, float fraction)
    {
        fraction = Math.Clamp(fraction, 0f, 1f);
        return Color.FromArgb(
            (int)(a.R + (b.R - a.R) * fraction),
            (int)(a.G + (b.G - a.G) * fraction),
            (int)(a.B + (b.B - a.B) * fraction));
    }

    private static float TextWidth(Graphics g, string text, Font font)
    {
        if (text.Length == 0) return 0f;
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.NoWrap
        };
        return g.MeasureString(text, font, 10000, format).Width;
    }

    private static List<VisualRow> Wrap(Graphics g, string text, Font font, float width)
    {
        if (TextWidth(g, text, font) <= width || text.Length < 2)
            return [new VisualRow(text, 0)];

        // Prefer a word boundary near the middle, balancing both visible rows.
        // Fall back to a character boundary only for a long unbroken token.
        var breaks = Enumerable.Range(1, text.Length - 1)
            .Where(i => char.IsWhiteSpace(text[i])).ToList();
        if (breaks.Count == 0)
            breaks = Enumerable.Range(1, text.Length - 1).ToList();

        float bestPenalty = float.PositiveInfinity;
        int bestBreak = -1, bestNextStart = -1;
        foreach (int split in breaks)
        {
            var a = text[..split].TrimEnd();
            int next = split;
            while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
            if (a.Length == 0 || next >= text.Length) continue;
            var b = text[next..];
            float wa = TextWidth(g, a, font);
            float wb = TextWidth(g, b, font);
            float max = Math.Max(wa, wb);
            // Width overflow is heavily penalized, while natural balance wins
            // among split points that both fit.
            float penalty = Math.Max(0, max - width) * 1000f + Math.Abs(wa - wb);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestBreak = a.Length;
                bestNextStart = next;
            }
        }

        if (bestBreak < 0)
            return [new VisualRow(text, 0)];

        return [new VisualRow(text[..bestBreak], 0),
                new VisualRow(text[bestNextStart..], bestNextStart)];
    }

    private TextLayout MakeLayout(Graphics g, string text,
        float preferredSize, bool bold, float width)
    {
        float size = Math.Max(10f, preferredSize);
        while (true)
        {
            var font = new Font(_display.FontFamily, size,
                bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
            var rows = Wrap(g, text, font, width);
            bool allFit = rows.All(row => TextWidth(g, row.Text, font) <= width);
            if (allFit || size <= 10.01f)
            {
                return new TextLayout
                {
                    Font = font,
                    Rows = rows,
                    RowHeight = font.GetHeight(g) * 1.10f
                };
            }
            font.Dispose();
            size = Math.Max(10f, size * 0.90f);
        }
    }

    private void DrawMessage(Graphics g, string text, float y,
        float points, Color color, bool bold)
    {
        using var layout = MakeLayout(g, text, points, bold,
            Math.Max(1f, LyricsArea.Width - 2f * SidePadding));
        DrawLayout(g, layout, y, color, null, 1f);
    }

    private readonly record struct AnimatedWord(
        int RowIndex, int Start, int End, int WordIndex,
        ActiveWordPulse.Focus Pulse);

    private AnimatedWord? LocateAnimatedWord(
        TextLayout layout, LrcLine line, long playbackMs)
    {
        var focus = ActiveWordPulse.At(line.Words, playbackMs,
            _display.SimpleMode);
        if (!focus.HasValue ||
            line.Words is not { Count: > 0 } words ||
            string.Concat(words.Select(w => w.Text)) != line.Text)
            return null;

        int index = focus.Value.WordIndex;
        string rawWord = words[index].Text;
        string visible = rawWord.Trim();
        if (visible.Length == 0) return null;

        int prefix = 0;
        for (int i = 0; i < index; i++) prefix += words[i].Text.Length;
        int start = prefix + (rawWord.Length - rawWord.TrimStart().Length);
        int end = start + visible.Length;
        for (int row = 0; row < layout.Rows.Count; row++)
        {
            var visual = layout.Rows[row];
            if (start >= visual.Start && end <= visual.Start + visual.Text.Length)
                return new AnimatedWord(row, start, end, index, focus.Value);
        }
        return null;
    }

    // Measure the active characters from their ORIGINAL complete, aligned
    // lyric row. GDI+ character spacing/kerning and DrawString padding make
    // independently measured word widths unreliable, particularly for
    // centered lyrics. Using the very same complete-row layout also keeps
    // the word omission mask and enlarged glyphs pixel-aligned.
    private static RectangleF WordInkBounds(Graphics g, string rowText,
        Font font, RectangleF rowRect, StringFormat format,
        int start, int length)
    {
        if (start < 0 || length <= 0 || start + length > rowText.Length)
            return RectangleF.Empty;

        using var measured = (StringFormat)format.Clone();
        measured.SetMeasurableCharacterRanges(
            [new CharacterRange(start, length)]);
        var regions = g.MeasureCharacterRanges(rowText, font, rowRect, measured);
        try
        {
            var bounds = regions[0].GetBounds(g);
            if (bounds.Width >= 0.5f && bounds.Height >= 0.5f &&
                float.IsFinite(bounds.X) && float.IsFinite(bounds.Y))
                return bounds;
        }
        finally
        {
            foreach (var region in regions) region.Dispose();
        }

        // Defensive fallback for fonts that do not expose measurable
        // character regions. Normal rendering uses the full-row result.
        bool center = format.Alignment == StringAlignment.Center;
        float rowWidth = TextWidth(g, rowText, font);
        float left = LyricRowAlignment.RowLeft(rowRect.Left, rowRect.Width,
            rowWidth, center);
        float before = TextWidth(g, rowText[..start], font);
        float through = TextWidth(g, rowText[..(start + length)], font);
        return new RectangleF(left + before, rowRect.Top,
            Math.Max(1f, through - before), rowRect.Height);
    }

    // Same bounded, playhead-derived bubble trail as Android. No particle
    // state, timer, or queue; seeks and pauses never accumulate effects.
    private void DrawSoapBubbles(Graphics g, LyricFrame frame, float anchor, float opacity)
    {
        int budget = LyricAnimationMotion.MaxVisibleBubbles;
        int active = Math.Max(0, frame.ActiveIndex);
        int first = Math.Max(0, active - 6);
        int last = Math.Min(_planned.Count - 1, active + 2);
        var saved = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var format = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = _display.Layout == MelismaViewMode.Lyrics ?
                    StringAlignment.Center : StringAlignment.Near,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap
            };
            using var fill = new SolidBrush(Color.Transparent);
            using var rim = new Pen(Color.Transparent);
            for (int index = last; index >= first; index--)
            {
                var line = frame.Lines[index];
                if (line.AtMs > frame.LyricPositionMs ||
                    line.Words is not { Count: > 0 } words) continue;
                var layout = _planned[index];
                float centerY = Height * AndroidInterludeRow.FocusFraction +
                    _lineCenters[index] - anchor;
                if (centerY + layout.TotalHeight / 2f < 0f ||
                    centerY - layout.TotalHeight / 2f > Height + layout.RowHeight * 3f) continue;
                float font = layout.Font.GetHeight(g);
                int prefix = words.Sum(w => w.Text.Length);
                for (int i = words.Count - 1; i >= 0; i--)
                {
                    var word = words[i];
                    prefix -= word.Text.Length;
                    long duration = word.EndMs > word.AtMs ? word.EndMs - word.AtMs : 0;
                    int count = duration >= 450 ? 2 : 1;
                    if (LyricAnimationMotion.BubbleAge(frame.LyricPositionMs,
                        word.AtMs + (count == 2 ? duration / 2 : 0)) < 0f &&
                        LyricAnimationMotion.BubbleAge(frame.LyricPositionMs, word.AtMs) < 0f) continue;
                    int start = prefix + word.Text.Length - word.Text.TrimStart().Length;
                    int length = word.Text.Trim().Length;
                    if (length == 0) continue;
                    for (int rowIndex = 0; rowIndex < layout.Rows.Count; rowIndex++)
                    {
                        var row = layout.Rows[rowIndex];
                        int from = Math.Max(start, row.Start);
                        int to = Math.Min(start + length, row.Start + row.Text.Length);
                        if (to <= from) continue;
                        var rect = new RectangleF(LyricsArea.Left + SidePadding,
                            centerY - layout.TotalHeight / 2f + rowIndex * layout.RowHeight,
                            Math.Max(1f, LyricsArea.Width - 2f * SidePadding), layout.RowHeight);
                        var ink = WordInkBounds(g, row.Text, layout.Font, rect,
                            format, from - row.Start, to - from);
                        if (ink.IsEmpty) continue;
                        for (int part = count - 1; part >= 0; part--)
                        {
                            float age = LyricAnimationMotion.BubbleAge(frame.LyricPositionMs,
                                word.AtMs + (part == 0 ? 0 : duration / 2));
                            if (age < 0f) continue;
                            int seed = (index * 31 + i * 17 + part * 13) & 255;
                            float direction = seed % 2 == 0 ? -1f : 1f;
                            float radius = Math.Max(2f, font * (0.11f + seed % 5 * 0.014f) *
                                (0.7f + 0.3f * Math.Clamp(age * 5f, 0f, 1f)));
                            float x = ink.Left + ink.Width / 2f + direction * font * age * 0.45f +
                                MathF.Sin(age * 5f + seed * 0.1f) * font * age * 0.15f;
                            float y = ink.Top - font * (0.15f + age * 1.65f);
                            if (y + radius < 0f || y - radius > Height) continue;
                            float alpha = (1f - age) * (1f - age) * Math.Clamp(opacity, 0f, 1f);
                            var bubble = new RectangleF(x-radius,y-radius,radius*2f,radius*2f);
                            fill.Color = Color.FromArgb((int)(alpha * 24f),165,220,255);
                            g.FillEllipse(fill,bubble);
                            rim.Width = Math.Max(0.9f,radius*0.12f);
                            rim.Color = Color.FromArgb((int)(alpha * 190f),195,238,255);
                            g.DrawEllipse(rim,bubble);
                            rim.Color = Color.FromArgb((int)(alpha * 160f),255,174,232);
                            g.DrawArc(rim,bubble,15f,110f);
                            fill.Color = Color.FromArgb((int)(alpha * 230f),255,255,255);
                            g.FillEllipse(fill,x-radius*0.53f,y-radius*0.53f,radius*0.36f,radius*0.36f);
                            if (--budget == 0) return;
                        }
                        break;
                    }
                }
            }
        }
        finally { g.Restore(saved); }
    }

    private void DrawAlternativeWordEffect(Graphics g, TextLayout layout,
        float centerY, LrcLine line, AnimatedWord active,
        float opacity, MelismaLyricAnimation style, long positionMs)
    {
        if (line.Words is not { Count: > 0 } words ||
            !LyricAnimationMotion.RequiresWordGeometry(style)) return;

        var row = layout.Rows[active.RowIndex];
        int start = active.Start - row.Start;
        int length = active.End - active.Start;
        if (start < 0 || length <= 0 || start + length > row.Text.Length) return;

        float rowTop = centerY - layout.TotalHeight / 2f +
            active.RowIndex * layout.RowHeight;
        var rowRect = new RectangleF(LyricsArea.Left + SidePadding,
            rowTop, Math.Max(1f, LyricsArea.Width - 2f * SidePadding),
            layout.RowHeight);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = _display.Layout == MelismaViewMode.Lyrics
                ? StringAlignment.Center : StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };
        // Use exactly the same full-row text geometry and font as v0.6.18.
        // The other effects NEVER move or resize the sung word itself.
        var ink = WordInkBounds(g, row.Text, layout.Font,
            rowRect, format, start, length);
        if (ink.IsEmpty) return;
        var center = ActiveWordGeometry.Pivot(ink);
        float fontHeight = layout.Font.GetHeight(g);
        float progress = Math.Clamp(active.Pulse.Progress, 0f, 1f);
        opacity = Math.Clamp(opacity, 0f, 1f);

        var saved = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            switch (style)
            {
                case MelismaLyricAnimation.BouncingBall:
                {
                    float x = center.X;
                    // Travel from the preceding word over the first third
                    // of this word's timing, avoiding a teleport between
                    // adjacent words in a continuous lyric line.
                    if (active.WordIndex > 0)
                    {
                        int previousIndex = active.WordIndex - 1;
                        string previous = words[previousIndex].Text;
                        int priorPrefix = 0;
                        for (int i = 0; i < previousIndex; i++)
                            priorPrefix += words[i].Text.Length;
                        int priorStart = priorPrefix +
                            (previous.Length - previous.TrimStart().Length);
                        int priorLength = previous.Trim().Length;
                        if (priorLength > 0 &&
                            priorStart >= row.Start &&
                            priorStart + priorLength <= row.Start + row.Text.Length)
                        {
                            var previousInk = WordInkBounds(g, row.Text,
                                layout.Font, rowRect, format,
                                priorStart - row.Start, priorLength);
                            if (!previousInk.IsEmpty)
                            {
                                float from = ActiveWordGeometry.Pivot(previousInk).X;
                                x = from + (x - from) *
                                    LyricAnimationMotion.BallTravel(progress);
                            }
                        }
                    }
                    float radius = Math.Clamp(fontHeight * 0.135f, 4f, 10f);
                    float y = ink.Top - radius * 1.65f -
                        fontHeight * 0.35f * LyricAnimationMotion.BallLift(progress);
                    using var aura = new SolidBrush(Color.FromArgb(
                        (int)(47f * opacity), Highlight));
                    using var body = new SolidBrush(Color.FromArgb(
                        (int)(245f * opacity), Highlight));
                    using var glint = new SolidBrush(Color.FromArgb(
                        (int)(230f * opacity), Color.White));
                    g.FillEllipse(aura, x - radius * 1.75f,
                        y - radius * 1.75f, radius * 3.5f, radius * 3.5f);
                    g.FillEllipse(body, x - radius, y - radius,
                        radius * 2f, radius * 2f);
                    g.FillEllipse(glint, x - radius * 0.42f,
                        y - radius * 0.52f, radius * 0.50f, radius * 0.50f);
                    break;
                }
                case MelismaLyricAnimation.Underline:
                {
                    var (from, to) = LyricAnimationMotion.Underline(progress);
                    float x1 = ink.Left + ink.Width * from;
                    float x2 = ink.Left + ink.Width * to;
                    float y = ink.Bottom + Math.Clamp(fontHeight * 0.10f,
                        3f, 7f);
                    if (x2 - x1 < 0.5f) break;
                    using var aura = new Pen(Color.FromArgb(
                        (int)(76f * opacity), Highlight), 6f);
                    using var linePen = new Pen(Color.FromArgb(
                        (int)(245f * opacity), Highlight), 2.7f);
                    aura.StartCap = aura.EndCap = LineCap.Round;
                    linePen.StartCap = linePen.EndCap = LineCap.Round;
                    g.DrawLine(aura, x1, y, x2, y);
                    g.DrawLine(linePen, x1, y, x2, y);
                    break;
                }
                case MelismaLyricAnimation.Glow:
                {
                    float intensity = LyricAnimationMotion.Glow(progress) *
                        opacity;
                    var haloBounds = RectangleF.Inflate(ink,
                        Math.Clamp(fontHeight * 0.35f, 9f, 19f),
                        Math.Clamp(fontHeight * 0.18f, 6f, 14f));
                    using var path = new GraphicsPath();
                    path.AddEllipse(haloBounds);
                    using var aura = new PathGradientBrush(path)
                    {
                        CenterColor = Color.FromArgb(
                            (int)(97f * intensity), Highlight),
                        SurroundColors = [Color.FromArgb(0, Highlight)]
                    };
                    g.FillPath(aura, path);

                    // Restore crisp, legible ink above the halo using the
                    // SAME complete-line layout, without scaling the text.
                    var glyphState = g.Save();
                    try
                    {
                        g.SetClip(RectangleF.Inflate(ink, 1.5f, 2f),
                            CombineMode.Intersect);
                        using var bright = new SolidBrush(Color.FromArgb(
                            (int)(225f * opacity), Color.White));
                        g.DrawString(row.Text, layout.Font, bright,
                            rowRect, format);
                    }
                    finally { g.Restore(glyphState); }
                    break;
                }
                case MelismaLyricAnimation.HighlightOnly:
                case MelismaLyricAnimation.AndroidEnlargement:
                default:
                    break;
            }
        }
        finally { g.Restore(saved); }
    }

    private readonly record struct EnergyTarget(RectangleF Ink,RectangleF Row,float Font,int Line,int RowIndex,long Start,long End);

    // Locate the effect independently of active-word highlighting, so brief
    // gaps and changes in the active-word index cannot reset its animation.
    private static int[] VocalOwners(LyricFrame frame,long pos,int primary)
    {
        if(primary<0 || primary>=frame.Lines.Count)return [];
        // Keep scroll focus separate from actual vocal activity.
        // A previous line may still have a genuine timed vocal.
        var result=new List<int>{primary};
        for(int i=primary-1;i>=0;i--)
        {
            if(LyricAnimationMotion.ExplicitVocalAt(frame.Lines[i].Words,pos,w=>w.AtMs,w=>w.EndMs))
            {
                result.Add(i);
                if(result.Count==2)break; // bounded two-voice presentation
            }
        }
        return result.ToArray();
    }

    private void DrawContinuousEnergy(Graphics g,LyricFrame frame,int active,float anchor,
        float opacity,MelismaLyricAnimation style,bool inGap,int[] vocalOwners)
    {
        if(active<0 || active>=_planned.Count)return;
        long pos=frame.LyricPositionMs;
        bool smoke=style==MelismaLyricAnimation.Smoke;
        bool gas=style==MelismaLyricAnimation.ColorfulGasCloud;
        bool sparkle=style==MelismaLyricAnimation.Sparkles;
        bool fireworks=style==MelismaLyricAnimation.Fireworks;
        bool emitted=sparkle||fireworks||smoke;
        int step=fireworks?480:sparkle?40:smoke?85:gas?65:40;
        int count=fireworks?3:sparkle?11:smoke?19:gas?18:11;
        int lifetime=fireworks?1450:sparkle?440:smoke?1650:(count+1)*step;
        // Each historical sample carries the same owners as its original
        // lyric time, including a concurrently sung earlier line.
        var histories=new List<(long when,int[] owners,float age)>(count+1);
        var needed=new HashSet<int>(vocalOwners);
        int historicalPrimary=active;
        for(int n=emitted?0:1;n<=count;n++)
        {
            long when=emitted?LyricAnimationMotion.ParticleBirth(pos,step,n):pos-n*(long)step;
            if(when<0 || pos-when>=lifetime)continue;
            while(historicalPrimary>0 && frame.Lines[historicalPrimary].AtMs>when)historicalPrimary--;
            if(frame.Lines[historicalPrimary].AtMs>when || LyricsInterlude.Around(frame.Lines,when).HasValue)continue;
            var owners=VocalOwners(frame,when,historicalPrimary);
            histories.Add((when,owners,emitted?LyricAnimationMotion.ParticleAge(pos,when,lifetime):n/(float)(count+1)));
            needed.UnionWith(owners);
        }
        var keys=new List<(int line,int word,long start)>();
        foreach(int l in needed)
        {
            if(frame.Lines[l].Words is not { Count:>0 } ws)continue;
            for(int k=0;k<ws.Count;k++)
                if(!string.IsNullOrWhiteSpace(ws[k].Text))
                    keys.Add((l,k,ws[k].AtMs));
        }
        keys.Sort((a,b)=>{int order=a.line.CompareTo(b.line);return order!=0?order:a.start.CompareTo(b.start);});
        if(keys.Count==0){AnimationDiagnostic+="; no word timing";return;}
        var cache=new Dictionary<int,EnergyTarget?>();
        EnergyTarget? Target((int line,int word) k)
        {
            var line=frame.Lines[k.line];
            var words=line.Words!;
            var layout=_planned[k.line];
            var word=words[k.word];
            int prefix=0;
            for(int n=0;n<k.word;n++)prefix+=words[n].Text.Length;
            int start=prefix+word.Text.Length-word.Text.TrimStart().Length;
            int len=word.Text.Trim().Length;
            if(len<=0 || string.Concat(words.Select(w=>w.Text))!=line.Text)return null;
            float y=Height*AndroidInterludeRow.FocusFraction+_lineCenters[k.line]-anchor;
            if(_controllerPreview)y=(float)Math.Round(y);
            using var fmt=new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment=_display.Layout==MelismaViewMode.Lyrics?StringAlignment.Center:StringAlignment.Near,
                LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap
            };
            for(int rowIndex=0;rowIndex<layout.Rows.Count;rowIndex++)
            {
                var row=layout.Rows[rowIndex];
                if(start<row.Start || start+len>row.Start+row.Text.Length)continue;
                var rr=new RectangleF(LyricsArea.Left+SidePadding,y-layout.TotalHeight/2+rowIndex*layout.RowHeight,
                    Math.Max(1,LyricsArea.Width-2*SidePadding),layout.RowHeight);
                var ink=WordInkBounds(g,row.Text,layout.Font,rr,fmt,start-row.Start,len);
                if(ink.IsEmpty)return null;
                long end=word.EndMs>word.AtMs?word.EndMs:
                    k.word+1<words.Count?words[k.word+1].AtMs:
                    k.line+1<frame.Lines.Count?Math.Min(word.AtMs+650,frame.Lines[k.line+1].AtMs):word.AtMs+650;
                return new EnergyTarget(ink,rr,layout.Font.GetHeight(g),k.line,rowIndex,word.AtMs,Math.Max(word.AtMs+1,end));
            }
            return null;
        }
        EnergyTarget? At(int n)
        {
            if(n<0 || n>=keys.Count)return null;
            if(!cache.TryGetValue(n,out var result))
            {
                result=Target((keys[n].line,keys[n].word));
                cache[n]=result;
            }
            return result;
        }
        // Reconstruct the same trajectory at past playhead times; no particle
        // state to reset on a word change, pause, seek or cast render.
        (EnergyTarget target,float x,float alpha,float speed,float progress)? Sample(long when,int owner)
        {
            var cursor=HighlightCursor(frame.Lines[owner],when);
            int k=keys.FindIndex(v=>v.line==owner && v.word==cursor.Word);
            if(At(k) is not {} to)return null;
            long next=k+1<keys.Count && keys[k+1].line==owner?keys[k+1].start:long.MaxValue;
            long end=Math.Max(to.Start+1,Math.Min(to.End,next));
            float duration=Math.Max(1,end-to.Start);
            float p=cursor.Progress;
            // Current highlighted line remains alive even after its last word ends.
            // Historical samples still expire naturally.
            float fade=1f;
            if(fade<=0)return null;
            float x=to.Ink.Left+to.Ink.Width*p;
            float speed=p<1?to.Ink.Width/Math.Max(1,to.Font)*1000f/Math.Max(1,to.End-to.Start):0;
            if(At(k-1) is {} prior && prior.Line==to.Line && prior.RowIndex==to.RowIndex &&
                to.Start-prior.End<=180)
            {
                float t=LyricAnimationMotion.EnergyEase((when-to.Start)/Math.Clamp(duration*0.35f,1f,70f));
                x=prior.Ink.Right+(x-prior.Ink.Right)*t;
            }
            else if(owner!=active)fade*=0.65f+0.35f*LyricAnimationMotion.EnergyEase((when-to.Start)/55f);
            return (to,x,fade,speed,p);
        }
        var heads=vocalOwners.Select(owner=>Sample(pos,owner))
            .Where(v=>v.HasValue).Select(v=>v!.Value).ToList();
        var selected=HighlightCursor(frame.Lines[active],pos);
        AnimationDiagnostic+=$"; word {selected.Word+1}, {selected.Progress:P0}; heads {heads.Count}/{vocalOwners.Length}; {(inGap?"interlude":heads.Count==0?"no usable word geometry":"head ready")}";
        var particles=new List<(EnergyTarget target,float x,float alpha,float age,int seed,float speed)>();
        foreach(var h in histories.AsEnumerable().Reverse())
        {
            foreach(int owner in h.owners)
            {
                if(Sample(h.when,owner) is {} p)
                    particles.Add((p.target,p.x,p.alpha*(emitted||vocalOwners.Contains(owner)?1f:0.48f),h.age,
                        unchecked((int)(h.when/step)*7919+owner*104729),p.speed));
            }
        }
        if(heads.Count==0 && particles.Count==0)return;
        RectangleF bounds=RectangleF.Empty;
        void Include(EnergyTarget v,float x,float extent)
        {
            float f=Math.Max(1,v.Font);
            var b=new RectangleF(x-f*extent,v.Ink.Top+v.Ink.Height/2-f*3.0f,
                f*extent*2,f*5.6f);
            bounds=bounds.IsEmpty?b:RectangleF.Union(bounds,b);
        }
        foreach(var h in heads)Include(h.target,h.x,gas?4.5f:3.6f);
        foreach(var p in particles)Include(p.target,p.x,fireworks||smoke?3.6f:gas?3.3f:2.1f);
        bounds=RectangleF.Intersect(bounds,LyricsArea);
        if(bounds.Width<2 || bounds.Height<2){AnimationDiagnostic+="; outside viewport";return;}
        int bw=(int)Math.Ceiling(bounds.Width),bh=(int)Math.Ceiling(bounds.Height);
        int sw=(bw+63)/64*64,sh=(bh+63)/64*64;
        if(_energySurface==null || _energySurface.Width<sw || _energySurface.Height<sh ||
            _energySurface.Width>sw*2 || _energySurface.Height>sh*2)
        {
            _energySurface?.Dispose();
            _energySurface=new Bitmap(sw,sh,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        }
        using(var lg=Graphics.FromImage(_energySurface))
        {
            lg.Clear(Color.Transparent);
            lg.SmoothingMode=SmoothingMode.AntiAlias;
            lg.SetClip(new Rectangle(0,0,bw,bh));
            foreach(var p in particles)
            {
                float y=p.target.Ink.Top+p.target.Ink.Height/2-bounds.Top;
                DrawEnergyMarker(lg,style,p.x-bounds.Left,y,p.target.Font*(p.target.Line==active?1f:0.78f),0,0,pos,
                    p.alpha*(p.target.Line==active?1f:0.80f),trailAge:p.age,particleSeed:p.seed,particleSpeed:p.speed);
            }
            foreach(var v in heads)
            {
                if(v.alpha<=0)continue;
                float f=Math.Max(1,v.target.Font*(v.target.Line==active?1f:0.78f));
                float angle=-MathF.Atan(v.speed/4f)*180f/MathF.PI;
                float y=v.target.Ink.Top+v.target.Ink.Height/2-bounds.Top;
                float x=v.x,w=f*2f;
                if(style==MelismaLyricAnimation.Electricity)
                {
                    w=Math.Min(w,v.target.Ink.Width);
                    x=LyricAnimationMotion.EnergyHeadX(x-w*0.25f,v.target.Ink.Left,v.target.Ink.Right,w*0.5f);
                }
                else if(style==MelismaLyricAnimation.Fireball || emitted)
                    x=LyricAnimationMotion.EnergyHeadX(x,v.target.Ink.Left,v.target.Ink.Right,f*0.25f);
                DrawEnergyMarker(lg,style,x-bounds.Left,y,f,w,angle,pos,v.alpha*(v.target.Line==active?1f:0.80f),
                    intensity:0.60f+0.40f*v.progress);
            }
        }
        // One composite for every core and historical particle, including
        // particles from the previous row. Alpha can never exceed 50%.
        using var attr=new System.Drawing.Imaging.ImageAttributes();
        attr.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix{Matrix33=0.5f*Math.Clamp(opacity,0,1)});
        g.DrawImage(_energySurface,Rectangle.Round(bounds),0,0,bw,bh,GraphicsUnit.Pixel,attr);
        // Sparkles only: a second bounded halo composite at 50% over the
        // existing 50% gives at most 75% combined alpha. All streaks stay
        // in the original layer. Feathered ignition highlights are painted last.
        if(sparkle && heads.Count>0)
        {
            var cores=new List<(float x,float y,float r,float halo,float alpha)>();
            foreach(var v in heads)
            {
                if(v.alpha<=0)continue;
                float f=Math.Max(1,v.target.Font*(v.target.Line==active?1f:0.78f));
                float x=LyricAnimationMotion.EnergyHeadX(v.x,v.target.Ink.Left,v.target.Ink.Right,f*0.25f);
                float y=v.target.Ink.Top+v.target.Ink.Height/2;
                float radius=Math.Min(f*0.145f,v.target.Ink.Width*0.22f);
                float halo=Math.Min(f*0.24f,v.target.Ink.Width*0.45f);
                if(radius<=0 || halo<=0)continue;
                cores.Add((x,y,radius,halo,Math.Clamp(v.alpha*(v.target.Line==active?1f:0.80f),0,1)));
            }
            if(cores.Count>0)
            {
                using(var hg=Graphics.FromImage(_energySurface))
                {
                    hg.Clear(Color.Transparent);
                    hg.SmoothingMode=SmoothingMode.AntiAlias;
                    hg.SetClip(new Rectangle(0,0,bw,bh));
                    foreach(var v in cores)
                    {
                        float x=v.x-bounds.Left,y=v.y-bounds.Top,r=v.halo;
                        using var shape=new GraphicsPath();
                        shape.AddEllipse(x-r,y-r,2*r,2*r);
                        using var glow=new PathGradientBrush(shape)
                        {
                            CenterColor=Color.FromArgb((int)(255*v.alpha),Color.White),
                            SurroundColors=[Color.FromArgb(0,Color.White)]
                        };
                        hg.FillPath(glow,shape);
                    }
                }
                g.DrawImage(_energySurface,Rectangle.Round(bounds),0,0,bw,bh,GraphicsUnit.Pixel,attr);
                var coreClip=g.Save();
                try
                {
                    g.SetClip(bounds,CombineMode.Intersect);
                    foreach(var v in cores)
                    {
                        // White heat without a hard silhouette. A near-white
                        // center feathers continuously to zero, with subtle
                        // nonperiodic-looking shape variation on the playhead.
                        float phase=pos/1000f;
                        float rx=v.r*(0.93f+0.07f*MathF.Sin(phase*8.1f));
                        float ry=v.r*(0.89f+0.11f*MathF.Sin(phase*5.3f+1.7f));
                        float a=v.alpha*Math.Clamp(opacity,0,1);
                        Color White(float strength)=>Color.FromArgb((int)(255*a*strength),Color.White);
                        using var hotShape=new GraphicsPath();
                        hotShape.AddEllipse(v.x-rx,v.y-ry,2*rx,2*ry);
                        using var hot=new PathGradientBrush(hotShape)
                        {
                            InterpolationColors=new ColorBlend(6)
                            {
                                Colors=[White(0),White(0.06f),White(0.28f),White(0.72f),White(0.97f),White(1f)],
                                Positions=[0f,0.20f,0.43f,0.68f,0.90f,1f]
                            }
                        };
                        g.FillPath(hot,hotShape);
                    }
                }
                finally{g.Restore(coreClip);}
            }
        }
        AnimationDiagnostic+=$"; rendered {particles.Count} trail samples";
    }

    // Shared visual design with Android: soft radial falloff instead of
    // solid icons; branches, filaments and orbit traces above the glyphs.
    // Small precomputed fractal-density sprites. Generated once, then reused
    // for all renderers. The radial envelope is zero at the texture boundary.
    private static readonly Lazy<Bitmap[]> EnergyTextures = new(() =>
    {
        const int size=64;
        Color[] palette=[Color.FromArgb(255,82,12),Color.FromArgb(255,216,75),
            Color.FromArgb(52,146,255),Color.FromArgb(191,69,255),
            Color.FromArgb(255,68,153),Color.FromArgb(25,223,218),
            Color.FromArgb(255,178,43),Color.FromArgb(110,245,94),
            Color.FromArgb(145,158,177),Color.FromArgb(214,222,231)];
        float Hash(int x,int y,int seed)
        {
            unchecked {uint v=(uint)(x*374761393+y*668265263+seed*1274126177);
                v=(v^(v>>13))*1274126177u;return (v&65535u)/65535f;}
        }
        float Noise(float x,float y,int seed)
        {
            int ix=(int)MathF.Floor(x),iy=(int)MathF.Floor(y);
            float fx=x-ix,fy=y-iy;fx=fx*fx*(3-2*fx);fy=fy*fy*(3-2*fy);
            float a=Hash(ix,iy,seed),b=Hash(ix+1,iy,seed),
                c=Hash(ix,iy+1,seed),d=Hash(ix+1,iy+1,seed);
            return (a+(b-a)*fx)*(1-fy)+(c+(d-c)*fx)*fy;
        }
        var result=new Bitmap[palette.Length*3];
        for(int k=0;k<result.Length;k++)
        {
            var bmp=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            Color col=palette[k/3];int seed=k%3+11;
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float u=(x+0.5f)/size*2-1,v=(y+0.5f)/size*2-1;
                float env=Math.Clamp(1-u*u-v*v,0,1);
                float n=0.52f*Noise(u*3+8,v*3+8,seed)+
                    0.29f*Noise(u*7+19,v*7+19,seed+7)+
                    0.19f*Noise(u*15+37,v*15+37,seed+13);
                float density=Math.Clamp((n-0.18f)*1.65f,0,1);
                int alpha=(int)(255*env*env*density);
                float hot=Math.Clamp((n-0.60f)*1.9f,0,0.65f);
                bmp.SetPixel(x,y,Color.FromArgb(alpha,(int)(col.R+(255-col.R)*hot),
                    (int)(col.G+(255-col.G)*hot),(int)(col.B+(255-col.B)*hot)));
            }
            result[k]=bmp;
        }
        return result;
    });

    private static void DrawEnergyMarker(Graphics g, MelismaLyricAnimation style,
        float x,float y,float font,float width,float angle,long positionMs,float opacity,float trailAge=-1f,float intensity=1f,int particleSeed=0,float particleSpeed=0f)
    {
        var saved=g.Save();
        try
        {
            g.TranslateTransform(x,y);
            g.ScaleTransform(font,font);
            float time=positionMs/1000f;
            using var pen=new Pen(Color.Transparent);
            using var path=new GraphicsPath();
            pen.StartCap=pen.EndCap=LineCap.Round;
            pen.LineJoin=LineJoin.Round;
            Color Tint(int r,int gr,int b,int a)=>Color.FromArgb(
                Math.Clamp((int)(a*opacity),0,255),r,gr,b);
            Color[] colors=[Color.FromArgb(255,89,24),Color.FromArgb(255,188,87),
                Color.FromArgb(239,255,255),Color.FromArgb(37,157,255),Color.FromArgb(132,223,255)];
            using var glowPath=new GraphicsPath();
            glowPath.AddEllipse(-1f,-1f,2f,2f);
            using var light=new PathGradientBrush(glowPath);
            void Glow(float dx,float dy,float r,int kind,int a)
            {
                if(r<=0 || a<=0)return;
                Color c=colors[kind];
                int alpha=Math.Clamp((int)(a*opacity),0,255);
                light.ResetTransform();
                light.ScaleTransform(r,r,MatrixOrder.Append);
                light.TranslateTransform(dx,dy,MatrixOrder.Append);
                light.InterpolationColors=new ColorBlend(4)
                {
                    Colors=[Color.FromArgb(0,c),Color.FromArgb(alpha*22/255,c),
                        Color.FromArgb(alpha*114/255,c),Color.FromArgb(alpha,c)],
                    Positions=[0f,0.43f,0.78f,1f]
                };
                g.FillEllipse(light,dx-r,dy-r,2*r,2*r);
            }
            using var textureAlpha=new System.Drawing.Imaging.ImageAttributes();
            void Puff(float dx,float dy,float rx,float ry,int kind,int variant,float a,float rotation)
            {
                if(a<=0)return;
                var bmp=EnergyTextures.Value[kind*3+variant%3];
                textureAlpha.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix{
                    Matrix33=Math.Clamp(a*opacity,0,1)});
                var state=g.Save();
                try
                {
                    // Draw at native pixel scale within the normalized coordinate
                    // system to retain subpixel precision even for small puffs.
                    g.TranslateTransform(dx,dy);g.RotateTransform(rotation);
                    g.ScaleTransform(rx/32f,ry/32f);
                    g.DrawImage(bmp,new Rectangle(-32,-32,64,64),0,0,64,64,GraphicsUnit.Pixel,textureAlpha);
                }
                finally {g.Restore(state);}
            }
            void Cloud(float age,float fade,float phase)
            {
                float spread=0.85f+age*1.20f;
                for(int k=0;k<5;k++)
                {
                    float a=phase*1.6f+k*2.39996f+0.34f*MathF.Sin(phase*2.2f+k);
                    int color=3+((int)(phase*0.35f+10000)+k)%5;
                    Puff(MathF.Cos(a)*spread*0.95f,MathF.Sin(a)*spread*0.45f-age*0.35f,
                        spread*(0.88f+k%2*0.25f),spread*(0.42f+0.12f*MathF.Sin(a*1.7f)),color,k,
                        fade*0.88f,a*58f);
                }
            }
            void Stroke(Color c,float w)
            {
                pen.Color=c;pen.Width=w;g.DrawPath(pen,path);
            }
            float Ease(float t){t=Math.Clamp(t,0f,1f);return t*t*(3-2*t);}
            float Noise(int seed)
            {
                unchecked
                {
                    uint v=(uint)seed*1664525u+1013904223u;
                    v^=v>>16;v*=224682251u;v^=v>>13;
                    return (v&65535u)/32767.5f-1f;
                }
            }
            void SparkStroke(float x0,float y0,float x1,float y1,Color col,float strength,float thickness)
            {
                path.Reset();path.AddLine(x0,y0,x1,y1);
                Stroke(Tint(col.R,col.G,col.B,(int)(85*strength)),thickness*3.2f);
                Stroke(Tint(col.R,col.G,col.B,(int)(245*strength)),thickness);
                Stroke(Tint(255,255,255,(int)(255*strength)),thickness*(style==MelismaLyricAnimation.Sparkles?0.74f:0.52f));
            }
            float Unit(int seed)=>0.5f+0.5f*Noise(seed);
            if(style==MelismaLyricAnimation.Smoke)
            {
                float age=trailAge<0?0.04f:trailAge;
                float fade=LyricAnimationMotion.ParticleFade(age);
                float phase=trailAge<0?time:particleSeed*0.001f;
                for(int k=0;k<3;k++)
                {
                    float curl=phase*3+k*2.4f+age*5f;
                    float drift=(MathF.Sin(curl)+0.42f*MathF.Sin(curl*2.7f))*age*0.72f;
                    float radius=0.28f+age*0.85f;
                    Puff(drift-k*0.10f,-age*1.6f+MathF.Cos(curl)*age*0.45f,
                        radius*(1.35f+k*0.12f),radius*0.43f,8+k%2,k,
                        fade*(0.63f-k*0.08f),MathF.Sin(curl)*75);
                }
                return;
            }
            if(style is MelismaLyricAnimation.Sparkles or MelismaLyricAnimation.Fireworks)
            {
                bool firework=style==MelismaLyricAnimation.Fireworks;
                if(trailAge<0)
                {
                    // The moving ignition point stays small. The detached
                    // particles below own their birth position and lifetime.
                    if(firework)
                    {
                        Glow(0,0,0.24f,2,180);
                        Glow(0,0,0.075f,2,255);
                        using var core=new SolidBrush(Tint(255,255,255,255));
                        g.FillEllipse(core,-0.075f,-0.075f,0.15f,0.15f);
                    }
                    else
                    {
                        // Local white-hot nucleus, with a compact halo rather
                        // than a diffuse gray patch. The enclosing composite
                        // still caps total opacity at 50 percent.
                        Glow(0,0,0.50f,2,155);
                        Glow(0,0,0.30f,2,255);
                        SparkStroke(-0.29f,0,0.29f,0,Color.White,0.98f,0.034f);
                        SparkStroke(0,-0.25f,0,0.25f,Color.White,0.98f,0.030f);
                        SparkStroke(-0.16f,-0.16f,0.16f,0.16f,Color.White,0.90f,0.025f);
                        SparkStroke(-0.16f,0.16f,0.16f,-0.16f,Color.White,0.90f,0.025f);
                        // No solid disc beneath the feathered ignition pass.
                        Glow(0,0,0.17f,2,255);
                    }
                    return;
                }
                float age=Math.Clamp(trailAge,0,1);
                float fade=MathF.Pow(1f-age,firework?1.15f:1.05f);
                if(fade<=0)return;
                int seed=particleSeed;
                int shape=(int)(Unit(seed+17)*3.999f);
                int rays=firework?shape==1?44:40:11;
                if(firework && age<0.20f){Glow(0,0,0.42f*(1-age),2,(int)(255*(1-age/0.20f)));Glow(0,0,0.14f,2,(int)(255*(1-age/0.20f)));}
                Color[] palette=[Color.FromArgb(255,188,64),Color.FromArgb(255,85,100),
                    Color.FromArgb(72,176,255),Color.FromArgb(196,100,255),Color.FromArgb(85,255,175)];
                Color hue=palette[(int)(Unit(seed+23)*4.999f)];
                float extent=firework?1.85f/(1f+Math.Min(particleSpeed,12f)*0.035f):1.35f;
                float rotation=Unit(seed+41)*MathF.Tau;
                for(int k=0;k<rays;k++)
                {
                    int key=unchecked(seed+k*97);
                    float a=firework?rotation+MathF.Tau*k/rays+(Unit(key+1)-0.5f)*(shape==1?0.35f:0.95f):
                        Unit(key+1)*MathF.Tau;
                    float speed=firework?shape==1?0.78f+Unit(key+3)*0.22f:0.25f+Unit(key+3)*0.75f:0.35f+Unit(key+3)*0.65f;
                    float cx=MathF.Cos(a),cy=MathF.Sin(a);
                    float t0=Math.Max(0,age-(0.10f+Unit(key+15)*(firework?0.26f:0.32f)));
                    float gravity=firework?(shape==3?1.02f:0.42f):0.55f;
                    float Rad(float t)=>extent*speed*(1f-MathF.Exp(-2.5f*t));
                    float end=Rad(age),start=Rad(t0);
                    float x1=cx*end,y1=cy*end+gravity*age*age;
                    float x0=cx*start,y0=cy*start+gravity*t0*t0;
                    if(firework && shape==2){y0*=0.55f;y1*=0.55f;}
                    float strength=(0.45f+0.55f*Unit(key+7))*fade*(0.8f+0.2f*MathF.Sin(age*25+key%17));
                    float cooling=Math.Clamp((age-0.55f)/0.45f,0,1);
                    Color col=firework?hue:Color.FromArgb(255,255-(int)(cooling*74),255-(int)(cooling*185));
                    strength=Math.Min(1f,strength*(firework?1.55f:1.38f));
                    float thickness=(0.018f+0.026f*Unit(key+12))*(firework?1.20f:1f);
                    if(firework)
                    {
                        float mid=(t0+age)*0.5f,rm=Rad(mid);
                        float mx=cx*rm,my=cy*rm+gravity*mid*mid;
                        if(shape==2)my*=0.55f;
                        SparkStroke(x0,y0,mx,my,col,strength*0.65f,thickness*0.78f);
                        SparkStroke(mx,my,x1,y1,col,strength,thickness);
                    }
                    else SparkStroke(x0,y0,x1,y1,col,strength,thickness);
                    if(firework && k%7==0 && age>0.28f){float q=(age-0.28f)*0.35f;SparkStroke(x1,y1,x1+q*MathF.Cos(a+1.2f),y1+q*MathF.Sin(a+1.2f),col,strength*0.70f,0.018f);}
                    if(k%3==0 || !firework)
                    {
                        Glow(x1,y1,firework?0.15f:0.105f,2,(int)(255*strength));
                        if(firework){using var tip=new SolidBrush(Tint(255,255,255,(int)(255*strength)));g.FillEllipse(tip,x1-0.032f,y1-0.032f,0.064f,0.064f);}
                        if(k%3==0 && age>0.28f && age<0.66f)
                        {
                            float s=0.09f*strength;
                            SparkStroke(x1-s,y1,x1+s,y1,col,strength,0.014f);
                            SparkStroke(x1,y1-s,x1,y1+s,col,strength,0.014f);
                        }
                    }
                }
                return;
            }
            if(trailAge>=0f)
            {
                float age=Math.Clamp(trailAge,0,1),fade=(1-age)*(1-age);
                float phase=positionMs/1000f-age*0.48f;
                float drift=MathF.Sin(phase*13+age*17)*age*0.45f;
                if(style==MelismaLyricAnimation.ColorfulGasCloud) Cloud(age,fade,phase);
                else if(style==MelismaLyricAnimation.Fireball)
                {
                    Puff(drift,-age*0.8f,0.32f+age*0.40f,0.50f+age*0.20f,0,1,fade*0.85f,phase*40);
                    Puff(drift*0.6f,-age*0.62f,0.19f+age*0.15f,0.32f,1,2,fade*0.90f,phase*25);
                    for(int k=0;k<3;k++)
                    {
                        float a=k*2.4f+phase*9;
                        Glow(drift+MathF.Sin(a)*age*0.65f,-age*(0.5f+k*0.36f),
                            0.037f+0.025f*(1-age),k==0?2:1,(int)(220*fade));
                    }
                }
                else if(style==MelismaLyricAnimation.AtomicField)
                {
                    Puff(drift,0,0.35f+age*0.45f,0.30f+age*0.30f,2,1,fade*0.85f,phase*32);
                    for(int k=0;k<4;k++)
                    {
                        float a=phase*(3+k*0.35f)+k*1.6f;
                        float rx=0.20f+age*0.80f,ry=0.13f+age*0.44f;
                        float px=MathF.Cos(a)*rx,py=MathF.Sin(a)*ry;
                        Glow(px,py,0.10f,3,(int)(150*fade));
                        Glow(px,py,0.038f, k%2==0?2:1,(int)(245*fade));
                    }
                }
                else
                {
                    float a=phase*7.3f;
                    path.Reset();
                    path.AddLines(new PointF[]{new(-0.22f,0),new(-0.09f,MathF.Sin(a)*0.20f),
                        new(0.02f,-0.04f),new(0.12f,MathF.Cos(a)*0.23f),new(0.25f,0)});
                    Stroke(Tint(25,120,255,(int)(155*fade)),0.075f);
                    Stroke(Tint(205,245,255,(int)(215*fade)),0.014f);
                    Glow(0.12f,MathF.Cos(a)*0.23f,0.12f,3,(int)(180*fade));
                }
                return;
            }
            switch(style)
            {
                case MelismaLyricAnimation.Fireball:
                {
                    g.RotateTransform(angle);
                    float length=0.82f+Math.Abs(angle)/85f*1.35f;
                    for(int k=13;k>=0;k--)
                    {
                        float t=k/13f;
                        float wave=(MathF.Sin(t*8-time*8)+0.45f*MathF.Sin(t*19+time*5))*t*0.20f;
                        float r=(0.37f+0.18f*MathF.Sin(t*MathF.PI))*(1-t*0.72f);
                        Puff(wave,-length*t,r*1.45f,r*1.8f,0,k,0.90f*(1-t*0.75f),wave*80);
                        if(k%2==0)Puff(wave*0.6f,-length*t,r*0.85f,r*1.25f,1,k,0.95f*(1-t),wave*40);
                    }
                    Puff(0,-0.23f,0.23f,0.62f,1,2,1f,0); Glow(0,0,0.48f,1,255);Glow(0,0,0.27f,2,255);Glow(0,0,0.12f,2,255);
                    for(int tongue=0;tongue<3;tongue++){
                        float phase=time*9+tongue*2.1f;
                        float dx=MathF.Sin(phase)*0.21f;
                        Puff(dx,-0.38f-tongue*0.18f,0.16f,0.42f,1,tongue,0.95f,MathF.Sin(phase)*25);
                    }
                    for(int k=0;k<11;k++)
                    {
                        float t=(time*0.85f+k*0.091f)%1f;
                        Glow(MathF.Sin(k*2.4f+time*3)*t*0.34f,-length*t,
                            0.070f+0.050f*(1-t),k%3==0?2:1,(int)((1-t)*255));
                    }
                    break;
                }
                case MelismaLyricAnimation.Electricity:
                {
                    float half=Math.Clamp(width/font*0.46f,0.06f,7f);
                    float tick=time*9f;int epoch=(int)MathF.Floor(tick);
                    float blend=Ease(tick-epoch);
                    float Jitter(int k)
                    {
                        float n=Noise(epoch*131+k*37);
                        return n+(Noise((epoch+1)*131+k*37)-n)*blend;
                    }
                    // Multi-scale midpoint displacement produces irregular,
                    // branching lightning channels instead of repeating zigzags.
                    PointF[] Bolt(PointF a,PointF b,int depth,int seed,float rough)
                    {
                        int count=1<<depth;
                        var pts=new PointF[count+1];pts[0]=a;pts[count]=b;
                        for(int step=count;step>1;step/=2)
                        {
                            for(int k=0;k<count;k+=step)
                            {
                                var u=pts[k];var v=pts[k+step];
                                float dx=v.X-u.X,dy=v.Y-u.Y;
                                float jitter=Jitter(seed+k*19+step*71)*rough;
                                pts[k+step/2]=new PointF((u.X+v.X)*0.5f-dy*jitter,
                                    (u.Y+v.Y)*0.5f+dx*jitter);
                            }
                            rough*=0.84f;
                        }
                        return pts;
                    }
                    void Channel(PointF[] pts,float strength)
                    {
                        path.Reset();path.AddLines(pts);
                        Stroke(Tint(18,72,255,(int)(55*strength)),0.18f);
                        Stroke(Tint(31,133,255,(int)(135*strength)),0.065f);
                        Stroke(Tint(122,212,255,(int)(255*strength)),0.036f);
                        Stroke(Tint(255,255,255,(int)(255*strength)),0.015f+0.012f*strength);
                    }
                    var main=Bolt(new(-half,0.05f),new(half,-0.10f),6,17,0.34f);
                    Channel(main,0.78f+intensity*0.22f);
                    for(int b=0;b<6;b++)
                    {
                        int k=6+b*10;
                        PointF a=main[k];
                        float sign=b%2==0?-1f:1f;
                        var end=new PointF(Math.Clamp(a.X+half*Jitter(500+b)*0.55f,-half,half),
                            sign*(0.30f+0.20f*Math.Abs(Jitter(610+b))));
                        var branch=Bolt(a,end,4,133+b*71,0.48f);
                        Channel(branch,(0.25f+0.32f*intensity)*(0.8f+0.2f*MathF.Sin(time*15+b*2.3f)));
                        var tip=branch[8];
                        Channel(Bolt(tip,new PointF(Math.Clamp(tip.X+half*0.20f*Jitter(710+b),-half,half),
                            tip.Y-sign*0.24f),3,881+b*19,0.46f),0.43f);
                        Glow(end.X,end.Y,0.16f,3,155);
                        Glow(end.X,end.Y,0.045f,2,235);
                    }
                    for(int k=1;k<64;k+=7)
                    {
                        var a=main[k];
                        Glow(a.X,a.Y,0.18f,3,125);
                        Glow(a.X,a.Y,0.039f,2,210);
                    }
                    break;
                }
                case MelismaLyricAnimation.ColorfulGasCloud:
                    Cloud(0.12f,1f,time);break;
                case MelismaLyricAnimation.AtomicField:
                {
                    Puff(0,0,1.45f,0.96f,2,2,0.95f,time*18);
                    Glow(0,0,0.58f,3,230);
                    for(int k=0;k<7;k++)
                    {
                        float a=k*2.39996f+time*0.7f,r=0.045f+0.012f*k;
                        Glow(MathF.Cos(a)*r,MathF.Sin(a)*r,0.105f,k%2==0?1:4,135);
                    }
                    Glow(0,0,0.20f,2,255);
                    for(int orbit=0;orbit<4;orbit++)
                    {
                        var rotation=g.Save();
                        g.RotateTransform(orbit*47+time*12);
                        float rx=0.77f+orbit*0.07f,ry=0.26f+orbit*0.055f;
                        float phase=time*(2.4f+orbit*0.6f)+orbit*2.1f;
                        for(int k=0;k<18;k++)
                        {
                            float a=phase-k*0.22f,b=a-0.24f;
                            path.Reset();path.AddLine(MathF.Cos(a)*rx,MathF.Sin(a)*ry,
                                MathF.Cos(b)*rx,MathF.Sin(b)*ry);
                            float depth=0.5f+0.5f*MathF.Sin(a);
                            Stroke(Tint(255,126,63,(int)((100-k*5)*(0.45f+0.55f*depth))),0.075f);
                            Stroke(Tint(255,225,185,(int)((185-k*9)*(0.35f+0.65f*depth))),0.019f);
                        }
                        float ex=MathF.Cos(phase)*rx,ey=MathF.Sin(phase)*ry;
                        float depthScale=0.75f+0.35f*(0.5f+0.5f*MathF.Sin(phase));
                        Glow(ex,ey,0.30f*depthScale,3,235);Glow(ex,ey,0.165f*depthScale,2,255);
                        g.Restore(rotation);
                    }
                    for(int k=0;k<32;k++)
                    {
                        float phase=time*(0.45f+k*0.025f)+k*2.39996f;
                        Glow(MathF.Cos(phase)*(0.65f+k*0.035f),
                            MathF.Sin(phase)*(0.20f+k*0.022f),0.045f+k%3*0.017f,4,95+k%4*25);
                    }
                    break;
                }
            }
        }
        finally {g.Restore(saved);}
    }

    private void DrawActiveWordOverlay(Graphics g, TextLayout layout,
        float centerY, LrcLine line, AnimatedWord active,
        float emphasis, float opacity, MelismaLyricAnimation style, long positionMs)
    {
        if (line.Words is not { Count: > 0 } words) return;
        var visualRow = layout.Rows[active.RowIndex];
        int begin = active.Start - visualRow.Start;
        int length = active.End - active.Start;
        if (begin < 0 || length <= 0 ||
            begin + length > visualRow.Text.Length) return;

        // Preserve Android's target timing but transform the EXISTING
        // complete-row glyphs, not a newly sized and remeasured word.
        // That avoids the sideways "pull" visible in the v0.6.15 video.
        string springId = _revealedDocumentKey + "|" +
            line.AtMs + "|" + active.WordIndex;
        long now = Environment.TickCount64;
        if (_wordSpringIdentity != springId)
        {
            _wordSpringIdentity = springId;
            _wordSpring.Snap(1f);
            _wordFrameTick = now;
        }
        float dt = Math.Clamp((now - _wordFrameTick) / 1000f,
            0f, 1f / 15f);
        _wordFrameTick = now;
        _wordSpring.SetGoal(AndroidWordScale.Target(active.Pulse.Progress));
        float wordScale = Math.Clamp(_wordSpring.Step(dt), 0.92f, 1.12f);

        float top = centerY - layout.TotalHeight / 2f;
        float width = Math.Max(1f, LyricsArea.Width - 2f * SidePadding);
        var rowRect = new RectangleF(LyricsArea.Left + SidePadding,
            top + active.RowIndex * layout.RowHeight, width, layout.RowHeight);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = _display.Layout == MelismaViewMode.Lyrics
                ? StringAlignment.Center : StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };
        var inkBounds = WordInkBounds(g, visualRow.Text, layout.Font,
            rowRect, format, begin, length);
        if (inkBounds.IsEmpty) return;
        var pivot = ActiveWordGeometry.Pivot(inkBounds);
        var timing=words[active.WordIndex];
        long duration=timing.EndMs-timing.AtMs;
        float t=LyricAnimationMotion.RotationProgress(positionMs,timing.AtMs,timing.EndMs);
        float angle=LyricAnimationMotion.RotationAngle(style,t,duration);
        if (active.WordIndex+1<words.Count && words[active.WordIndex+1].AtMs>timing.AtMs)
        {
            long visualEnd=Math.Min(timing.EndMs,words[active.WordIndex+1].AtMs);
            t=LyricAnimationMotion.RotationProgress(positionMs,timing.AtMs,visualEnd);
            angle=LyricAnimationMotion.RotationAngle(style,t,visualEnd-timing.AtMs);
        }
        opacity = Math.Clamp(opacity, 0f, 1f);
        // Real perspective: project the active glyph path around its
        // fixed original centre rather than only squeezing it horizontally.
        if ((style is MelismaLyricAnimation.Swivel or MelismaLyricAnimation.Flip) && Math.Abs(angle)>0.001f)
        {
            using var glyphs=new GraphicsPath();
            using var centered=new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment=StringAlignment.Center, LineAlignment=StringAlignment.Center,
                FormatFlags=StringFormatFlags.NoWrap
            };
            glyphs.AddString(visualRow.Text.Substring(begin,length),layout.Font.FontFamily,
                (int)layout.Font.Style,layout.Font.SizeInPoints*g.DpiY/72f,inkBounds,centered);
            if(glyphs.PointCount>0)
            {
                var pts=glyphs.PathPoints; var types=glyphs.PathTypes;
                float rad=angle*MathF.PI/180f, cos=MathF.Cos(rad), sin=MathF.Sin(rad);
                float eye=Math.Max(inkBounds.Width,inkBounds.Height)*2.8f;
                bool yaw=style==MelismaLyricAnimation.Swivel;
                for(int i=0;i<pts.Length;i++)
                {
                    float x=(pts[i].X-pivot.X)*wordScale,y=(pts[i].Y-pivot.Y)*wordScale;
                    float z=yaw?-x*sin:y*sin;
                    float perspective=eye/Math.Max(eye*0.5f,eye-z);
                    pts[i]=new PointF(pivot.X+(yaw?x*cos:x)*perspective,pivot.Y+(yaw?y:y*cos)*perspective);
                }
                using var projected=new GraphicsPath(pts,types,glyphs.FillMode);
                using var brush=new SolidBrush(Color.FromArgb((int)(255*opacity),
                    Blend(Other,Highlight,_display.SmoothWordFill?active.Pulse.Progress:1f)));
                g.FillPath(brush,projected);
                return;
            }
        }
        using var shadow = new SolidBrush(Color.FromArgb(
            (int)(90f * opacity), 5, 9, 18));
        using var resting = new SolidBrush(Color.FromArgb(
            (int)(230f * opacity), Other));
        using var singing = new SolidBrush(Color.FromArgb(
            (int)(255f * opacity), Highlight));

        var saved = g.Save();
        try
        {
            // The matrix maps the original ink region onto itself at a
            // different scale, around one IMMUTABLE physical pivot.
            // Both X and Y scale symmetrically. No new font or word-width
            // calculation is performed when the scale changes.
            float sx=wordScale, sy=wordScale;
            if(style==MelismaLyricAnimation.Squeeze)sx*=LyricAnimationMotion.Squeeze(t);
            if(style==MelismaLyricAnimation.Spin)
            {
                float rad=angle*MathF.PI/180f;
                float extent=Math.Abs(MathF.Sin(rad))*inkBounds.Width+Math.Abs(MathF.Cos(rad))*inkBounds.Height;
                float fit=Math.Min(1f,inkBounds.Height*1.45f/Math.Max(1f,extent));
                sx*=fit;sy*=fit;
            }
            using var transform=new Matrix();
            transform.Translate(-pivot.X,-pivot.Y,MatrixOrder.Append);
            transform.Scale(sx,sy,MatrixOrder.Append);
            if(style is MelismaLyricAnimation.Spin or MelismaLyricAnimation.Rock)
                transform.Rotate(angle,MatrixOrder.Append);
            transform.Translate(pivot.X,pivot.Y,MatrixOrder.Append);
            g.MultiplyTransform(transform, MatrixOrder.Append);

            // Clip after applying the matrix so the clip expands WITH the
            // active word. Paint identical full-row glyphs under that clip.
            // This preserves original kerning, centering and baseline.
            g.SetClip(RectangleF.Inflate(inkBounds, 2f, 5f),
                CombineMode.Intersect);
            var shadowRect = rowRect;
            shadowRect.Offset(0.5f, 0.8f);
            g.DrawString(visualRow.Text, layout.Font, shadow,
                shadowRect, format);
            g.DrawString(visualRow.Text, layout.Font, resting,
                rowRect, format);

            float litFraction = _display.SmoothWordFill &&
                words[active.WordIndex].EndMs > words[active.WordIndex].AtMs
                    ? active.Pulse.Progress : 1f;
            if (litFraction > 0f)
            {
                var highlighted = g.Save();
                try
                {
                    var cyanRegion = RectangleF.FromLTRB(
                        inkBounds.Left - 2f, inkBounds.Top - 5f,
                        inkBounds.Left + inkBounds.Width *
                            Math.Clamp(litFraction, 0f, 1f) + 2f,
                        inkBounds.Bottom + 5f);
                    g.SetClip(cyanRegion, CombineMode.Intersect);
                    g.DrawString(visualRow.Text, layout.Font, singing,
                        rowRect, format);
                }
                finally { g.Restore(highlighted); }
            }
            if(style==MelismaLyricAnimation.Rainbow)
            {
                float mix=LyricAnimationMotion.RainbowMix(positionMs,timing.AtMs,timing.EndMs);
                // Fade the outgoing word before its geometry is released.
                if(duration>0)mix*=Math.Clamp((timing.EndMs-positionMs)/Math.Clamp(duration*0.60f,1f,140f),0f,1f);
                if(mix>0.005f)DrawRainbowInk(g,visualRow.Text,layout.Font,rowRect,format,inkBounds,positionMs,opacity*mix);
            }
        }
        finally { g.Restore(saved); }
    }

    private static void DrawRainbowInk(Graphics g,string text,Font font,RectangleF row,
        StringFormat format,RectangleF ink,long position,float opacity)
    {
        float width=Math.Max(1,ink.Width),x=ink.Left-width*LyricAnimationMotion.RainbowPhase(position);
        int a=(int)(255*Math.Clamp(opacity,0,1));
        using var rainbow=new LinearGradientBrush(new PointF(x,ink.Top),new PointF(x+width,ink.Top),
            Color.FromArgb(a,255,73,111),Color.FromArgb(a,255,73,111))
        {
            WrapMode=WrapMode.Tile,
            InterpolationColors=new ColorBlend(8)
            {
                Positions=[0f,1f/7,2f/7,3f/7,4f/7,5f/7,6f/7,1f],
                Colors=[Color.FromArgb(a,255,73,111),Color.FromArgb(a,255,181,71),
                    Color.FromArgb(a,249,243,90),Color.FromArgb(a,80,239,158),
                    Color.FromArgb(a,73,203,255),Color.FromArgb(a,139,140,255),
                    Color.FromArgb(a,223,119,255),Color.FromArgb(a,255,73,111)]
            }
        };
        g.DrawString(text,font,rainbow,row,format);
    }

    private void DrawLayout(Graphics g, TextLayout layout,
        float centerY, Color color, float? playedCharacters, float emphasis,
        float opacity = 1f, AnimatedWord? omitWord = null,
        MelismaLyricAnimation style=MelismaLyricAnimation.HighlightOnly,long positionMs=0)
    {
        // The row breaks and reserved height remain fixed. Only the actual
        // font size/color animate, so upcoming lyrics are already wrapped.
        // Fixed Android-style font metrics for all lines. Colour, word
        // emphasis and scrolling animate; the text block NEVER re-centres
        // because its font size changed.
        Font displayFont = layout.Font;
        bool centered = _display.Layout == MelismaViewMode.Lyrics;
        opacity = Math.Clamp(opacity, 0f, 1f);
        using var normalBrush = new SolidBrush(Color.FromArgb(
            (int)Math.Round(color.A * opacity), color));
        using var playedBrush = new SolidBrush(Color.FromArgb(
            (int)Math.Round(Highlight.A * opacity), Highlight));
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = centered ? StringAlignment.Center : StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };

        float top = centerY - layout.TotalHeight / 2f;
        float width = Math.Max(1f, LyricsArea.Width - 2f * SidePadding);
        for (int i = 0; i < layout.Rows.Count; i++)
        {
            var row = layout.Rows[i];
            var rect = new RectangleF(LyricsArea.Left + SidePadding,
                top + i * layout.RowHeight, width, layout.RowHeight);

            // Text effects use the original row coordinates; never change
            // advances or row height. Warp the glyph path around the fill edge.
            if(style is MelismaLyricAnimation.Warped or MelismaLyricAnimation.Outlined)
            {
                using var glyphs=new GraphicsPath();
                glyphs.AddString(row.Text,displayFont.FontFamily,(int)displayFont.Style,
                    displayFont.SizeInPoints*g.DpiY/72f,rect,format);
                if(glyphs.PointCount==0)continue;
                float played=playedCharacters.HasValue?Math.Clamp(playedCharacters.Value-row.Start,0,row.Text.Length):0;
                float rowWidth=TextWidth(g,row.Text,displayFont);
                float left=LyricRowAlignment.RowLeft(rect.Left,rect.Width,rowWidth,centered);
                int chars=(int)played;
                float edge=left+TextWidth(g,row.Text[..chars],displayFont);
                if(chars<row.Text.Length)
                    edge+=(TextWidth(g,row.Text[..(chars+1)],displayFont)-TextWidth(g,row.Text[..chars],displayFont))*(played-chars);
                bool moving=playedCharacters.HasValue && played>0 && played<row.Text.Length;
                float fontHeight=Math.Max(1,displayFont.GetHeight(g));
                GraphicsPath? warped=null;
                if(style==MelismaLyricAnimation.Warped && moving)
                {
                    var pts=glyphs.PathPoints;var types=glyphs.PathTypes;
                    float pivot=rect.Top+rect.Height*0.5f;
                    float taper=Math.Clamp(Math.Min(edge-left,left+rowWidth-edge)/(fontHeight*0.32f),0,1);
                    for(int n=0;n<pts.Length;n++)
                    {
                        float z=(pts[n].X-edge)/fontHeight;
                        float scale=1+(LyricAnimationMotion.WarpScale(z,positionMs/1000f)-1)*taper;
                        pts[n].Y=pivot+(pts[n].Y-pivot)*scale;
                    }
                    warped=new GraphicsPath(pts,types,glyphs.FillMode);
                }
                try
                {
                    var path=warped??glyphs;
                    g.FillPath(normalBrush,path);
                    if(played>0)
                    {
                        var clip=g.Save();
                        try
                        {
                            g.SetClip(RectangleF.FromLTRB(rect.Left,rect.Top-fontHeight,edge+1,rect.Bottom+fontHeight),CombineMode.Intersect);
                            g.FillPath(playedBrush,path);
                            if(style==MelismaLyricAnimation.Outlined && moving)
                            {
                                // Bright traveling contour with a fading-width
                                // band behind the fill, not a rectangular glow.
                                g.SetClip(RectangleF.FromLTRB(Math.Max(rect.Left,edge-fontHeight*1.8f),rect.Top-fontHeight,edge+1,rect.Bottom+fontHeight),CombineMode.Intersect);
                                using var pen=new Pen(Color.FromArgb((int)(127*opacity),224,255,250),Math.Max(1,fontHeight*0.052f)){LineJoin=LineJoin.Round};
                                g.DrawPath(pen,path);
                            }
                        }
                        finally{g.Restore(clip);}
                    }
                }
                finally{warped?.Dispose();}
                continue;
            }

            // With animated word emphasis, blank its original ink area in
            // both base and cyan layers BEFORE painting the enlarged word.
            // The actual backdrop stays intact; only the row's text paint
            // is clipped. This prevents the v0.6.6 double-glyph bug.
            GraphicsState? originalWordMask = null;
            if (omitWord is { } omitted && omitted.RowIndex == i)
            {
                int startChar = omitted.Start - row.Start;
                int endChar = omitted.End - row.Start;
                if (startChar >= 0 && endChar <= row.Text.Length &&
                    endChar > startChar)
                {
                    var ink = WordInkBounds(g, row.Text, displayFont,
                        rect, format, startChar, endChar - startChar);
                    if (!ink.IsEmpty)
                    {
                        originalWordMask = g.Save();
                        // Match the overlay's original source region rather
                        // than masking a separately measured string prefix.
                        g.SetClip(RectangleF.Inflate(ink, 2f, 5f),
                            CombineMode.Exclude);
                    }
                }
            }
            try
            {
            if (_display.DepthBlur && emphasis < 0.5f)
            {
                var shadowRect = new RectangleF(rect.X + 1.5f, rect.Y + 1.5f,
                    rect.Width, rect.Height);
                using var shadow = new SolidBrush(Color.FromArgb(
                    (int)(45f * opacity), 172, 190, 216));
                g.DrawString(row.Text, displayFont, shadow, shadowRect, format);
            }
            g.DrawString(row.Text, displayFont, normalBrush, rect, format);

            if (!playedCharacters.HasValue) continue;
            float playedInRow = Math.Clamp(playedCharacters.Value - row.Start,
                0f, row.Text.Length);
            if (playedInRow <= 0f) continue;
            if (playedInRow >= row.Text.Length)
            {
                g.DrawString(row.Text, displayFont, playedBrush, rect, format);
                continue;
            }

            // The clip is relative to this wrapped row, not the original LRC
            // line, so multi-row enhanced lyrics highlight correctly.
            float totalWidth = TextWidth(g, row.Text, displayFont);
            int wholeCharacters = Math.Clamp((int)MathF.Floor(playedInRow),
                0, row.Text.Length);
            float fraction = playedInRow - wholeCharacters;
            float playedWidth = TextWidth(g, row.Text[..wholeCharacters], displayFont);
            if (fraction > 0f && wholeCharacters < row.Text.Length)
            {
                float next = TextWidth(g, row.Text[..(wholeCharacters + 1)],
                    displayFont);
                playedWidth += Math.Max(0f, next - playedWidth) * fraction;
            }
            float left = LyricRowAlignment.RowLeft(rect.Left,
                rect.Width, totalWidth, centered);
            var saved = g.Save();
            g.SetClip(new RectangleF(left - 1f, rect.Top,
                playedWidth + 2f, rect.Height), CombineMode.Intersect);
            g.DrawString(row.Text, displayFont, playedBrush, rect, format);
            g.Restore(saved);
            }
            finally
            {
                if (originalWordMask != null)
                    g.Restore(originalWordMask);
            }
        }
    }
}

internal sealed class KaraokeDisplay : Form
{
    private readonly LyricsCanvas _canvas;
    // Driven by the controller's adaptive render clock, not a second timer.

    public KaraokeDisplay(Screen screen, Func<LyricFrame> frame, AlbumArtworkState artwork,
        MelismaDisplaySettings display, PlaybackIdleBackground idleBackground)
    {
        Text = "Melisma Karaoke · TV display";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = screen.Bounds;
        BackColor = Color.Black;
        KeyPreview = true;
        _canvas = new LyricsCanvas(frame, artwork, display, idleBackground) { Dock = DockStyle.Fill };
        Controls.Add(_canvas);
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        // One refresh per controller tick, avoiding duplicate TV paints.
    }
    public void Redraw() { if (!IsDisposed) _canvas.Invalidate(); }
}

internal readonly record struct DirectTimeline(
    int State, double PositionMs, double DurationMs, long TickMs, ulong Generation);

internal sealed class NativeTimelineReader : IDisposable
{
    private const string Name = @"Local\MelismaFoobarBridge_v1";
    private MemoryMappedFile? _mapping;
    private MemoryMappedViewAccessor? _view;

    public bool TryRead(out DirectTimeline sample)
    {
        sample = default;
        try
        {
            if (_view == null)
            {
                _mapping = MemoryMappedFile.OpenExisting(Name, MemoryMappedFileRights.Read);
                _view = _mapping.CreateViewAccessor(0, 48, MemoryMappedFileAccess.Read);
            }
            if (_view.ReadUInt32(0) != 0x4D454C49 || _view.ReadUInt32(4) != 1) return false;
            for (int i = 0; i < 3; i++)
            {
                int before = _view.ReadInt32(8);
                if ((before & 1) != 0) continue;
                int state = _view.ReadInt32(12);
                long pos = _view.ReadInt64(16);
                long dur = _view.ReadInt64(24);
                long tick = _view.ReadInt64(32);
                ulong generation = _view.ReadUInt64(40);
                int after = _view.ReadInt32(8);
                if (before != after || (after & 1) != 0) continue;
                if (state is < 0 or > 2 || pos < 0 || tick <= 0) return false;
                sample = new DirectTimeline(state, pos / 1000.0, dur / 1000.0, tick, generation);
                return true;
            }
            return false;
        }
        catch (IOException) { Dispose(); return false; }
        catch (UnauthorizedAccessException) { Dispose(); return false; }
        catch (ObjectDisposedException) { Dispose(); return false; }
    }
    public void Dispose()
    {
        _view?.Dispose();
        _mapping?.Dispose();
        _view = null;
        _mapping = null;
    }
}
