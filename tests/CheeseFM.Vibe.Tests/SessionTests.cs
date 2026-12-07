using System.Globalization;
using System.Net;
using CheeseFM.App;
using CheeseFM.Core;
using CheeseFM.Library;
using CheeseFM.Library.Enrich;
using CheeseFM.Library.Tests;
using CheeseFM.Native;
using CheeseFM.Playback;
using CheeseFM.Vibe.Client;
using CheeseFM.Vibe.Host;
using CheeseFM.Vibe.Net;

namespace CheeseFM.Vibe.Tests;

/// <summary>A host and a listener in one process, over real TLS on loopback, with real-time silent outputs.</summary>
public sealed class SessionTests : IDisposable
{
    private readonly TempLibrary _hostLib = new(), _listenerLib = new();
    private readonly List<IDisposable> _dispose = new();

    public void Dispose()
    {
        foreach (var d in Enumerable.Reverse(_dispose)) d.Dispose();
        _hostLib.Dispose();
        _listenerLib.Dispose();
    }

    private static Dictionary<string, string> Tags(string title, int n) =>
        new() { ["title"] = title, ["artist"] = "X", ["album"] = "Y", ["track"] = n.ToString(CultureInfo.InvariantCulture) };

    private static async Task<IReadOnlyList<TrackInfo>> Album(TempLibrary lib, string prefix, int count, double seconds)
    {
        for (var i = 1; i <= count; i++) lib.MakeTrack($"{prefix}/{i:00}.flac", Tags($"{prefix}{i}", i), seconds);
        await lib.ScanAsync();
        return lib.Queries.AlbumTracks(lib.Queries.Albums().Single().ReleaseId);
    }

    private (PlayerService Player, History History) Player(TempLibrary lib)
    {
        var engine = new PlaybackEngine(OutputMode.Null);
        var history = new History(lib.Db);
        var player = new PlayerService(engine, history, lib.Queries);
        _dispose.Add(engine);
        _dispose.Add(player);
        return (player, history);
    }

    private static Invite Loopback(VibeHost host) => host.Invite with { Endpoints = [new IPEndPoint(IPAddress.Loopback, host.Port)] };

    private static async Task Until(Func<bool> cond, double seconds, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!cond())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail("Timed out waiting for: " + what);
            await Task.Delay(20);
        }
    }

    /// <summary>Host minus listener, in what the speakers play (sampled together).</summary>
    private static TimeSpan Offset(PlayerService host, PlayerService listener) =>
        (host.Position - host.OutputLatency) - (listener.Position - listener.OutputLatency);

    /// <summary>The listener is (or gets) within 80 ms of the host. A busy machine can land a start or seek late;
    /// the follower then corrects it (Follower.Tolerance, after its cooldown), so this waits for that.</summary>
    private static async Task InSync(PlayerService host, PlayerService listener, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        double offset;
        while (Math.Abs(offset = Offset(host, listener).TotalMilliseconds) > 80)
        {
            if (DateTime.UtcNow > deadline) Assert.Fail($"{what}: still {offset:F0} ms apart");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Listener_follows_the_host_and_gets_its_own_queue_back()
    {
        Assert.SkipUnless(TempLibrary.HaveFfmpeg, "needs the ffmpeg CLI");
        // 7 s: after the seek to 3 s, room for a correction (Follower's cooldown) before track 2.
        var hostTracks = await Album(_hostLib, "h", 3, 7);
        var ownTracks = await Album(_listenerLib, "own", 2, 2);
        var (host, _) = Player(_hostLib);
        var (listener, listenerHistory) = Player(_listenerLib);
        listener.PlayTracks(ownTracks, 1);
        await Until(() => listener.State == PlaybackState.Playing, 5, "own track plays");
        await Task.Delay(300, TestContext.Current.CancellationToken);
        listener.Pause();
        await Until(() => listener.State == PlaybackState.Paused, 5, "own track paused");
        await Task.Delay(300, TestContext.Current.CancellationToken); // the device's last take plays out
        var ownPosition = listener.Position;

        host.PlayTracks(hostTracks, 0);
        await using var vibe = new VibeHost(host, "Host", port: 0);
        var cacheDir = Path.Combine(_listenerLib.Root, "vibe-cache");
        await using var client = await VibeClient.ConnectAsync(Loopback(vibe), "Friend", TestContext.Current.CancellationToken);
        var follower = new Follower(client, listener, cacheDir);
        try
        {
            await Until(() => vibe.Listeners.Count == 1, 5, "host sees the listener");
            Assert.Equal("Friend", vibe.Listeners.Single().Name);

            // Same item, same moment.
            await Until(() => listener.AudibleItem == host.Current!.Id && listener.State == PlaybackState.Playing, 10, "listener plays the host's track");
            Assert.Equal(host.Snapshot(out _).Select(i => i.Id), listener.Snapshot(out _).Select(i => i.Id));
            Assert.Equal("h1", listener.Current!.Track.Title);
            await Task.Delay(500, TestContext.Current.CancellationToken);
            await InSync(host, listener, "in sync after joining");

            // Listeners cannot steer.
            listener.Next();
            listener.Seek(TimeSpan.Zero);
            await Task.Delay(300, TestContext.Current.CancellationToken);
            Assert.Equal(host.Current!.Id, listener.AudibleItem);

            // The host seeks: the listener jumps along.
            host.Seek(TimeSpan.FromSeconds(3));
            // Close to the host and past the seek target: only a jump gets there (playing on would stay ~1.6 s
            // behind), however late the correction comes on a slow machine.
            await Until(() => listener.Position > TimeSpan.FromSeconds(2.9) && Math.Abs(Offset(host, listener).TotalMilliseconds) < 300, 5, "listener follows the seek");
            await Task.Delay(300, TestContext.Current.CancellationToken);
            await InSync(host, listener, "in sync after the seek");

            // The host moves on to the next track (gaplessly on both sides).
            await Until(() => host.Current!.Track.Title == "h2", 8, "host reaches track 2");
            await Until(() => listener.Current?.Track.Title == "h2", 5, "listener reaches track 2");
            await Task.Delay(300, TestContext.Current.CancellationToken);
            await InSync(host, listener, "in sync on track 2");

            // The host pauses and resumes.
            host.Pause();
            await Until(() => listener.State == PlaybackState.Paused, 5, "listener pauses");
            host.Play();
            await Until(() => listener.State == PlaybackState.Playing, 5, "listener resumes");
        }
        finally { await follower.DisposeAsync(); }

        // Back to our own queue, where we left it; the vibe left no trace in our history or disk.
        Assert.False(listener.IsFollowing);
        Assert.Equal(ownTracks.Select(t => t.TrackId), listener.Snapshot(out var idx).Select(i => i.Track.TrackId));
        Assert.Equal(1, idx);
        Assert.Equal(PlaybackState.Stopped, listener.State);
        Assert.InRange((listener.Position - ownPosition).Duration().TotalMilliseconds, 0, 50);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        // Only our own song may be in the history (on a slow machine its few hundred ms before the vibe can pass the
        // 1 s a listen needs); nothing the host played is.
        var own = ownTracks.Select(t => t.RecordingId.ToString()).ToHashSet();
        using (var conn = _listenerLib.Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT recording_id FROM play_event";
            using var r = cmd.ExecuteReader();
            while (r.Read()) Assert.Contains(r.GetString(0), own);
        }
        Assert.False(Directory.Exists(cacheDir));
    }

    [Fact]
    public async Task Listener_gets_covers_lyrics_and_who_is_there()
    {
        Assert.SkipUnless(TempLibrary.HaveFfmpeg, "needs the ffmpeg CLI");
        _hostLib.MakeTrack("c/1.flac", Tags("Covered", 1), 3, coverPng: _hostLib.MakePng());
        await _hostLib.ScanAsync();
        var tracks = _hostLib.Queries.AlbumTracks(_hostLib.Queries.Albums().Single().ReleaseId);
        Assert.NotNull(tracks[0].CoverPath);
        var (host, _) = Player(_hostLib);
        var (listener, _) = Player(_listenerLib);
        host.PlayTracks(tracks, 0);
        LyricsData? Lyrics(TrackInfo t) => t.Title == "Covered" ? new LyricsData("lrclib", LyricsFormat.Lrc, "[00:01.00]Hello\n[00:02.00]World") : null;
        await using var vibe = new VibeHost(host, "Host", port: 0, lyrics: (t, _) => Task.FromResult(Lyrics(t)));
        await using var client = await VibeClient.ConnectAsync(Loopback(vibe), "Friend", TestContext.Current.CancellationToken);
        var follower = new Follower(client, listener, Path.Combine(_listenerLib.Root, "vibe-cache"));
        try
        {
            await Until(() => listener.Current?.Track.CoverPath is { } p && File.Exists(p), 10, "the cover arrives");
            Assert.Equal(File.ReadAllBytes(tracks[0].CoverPath!), File.ReadAllBytes(listener.Current!.Track.CoverPath!));

            var lyrics = await follower.LyricsAsync(listener.Current!.Track, CancellationToken.None);
            Assert.NotNull(lyrics);
            Assert.True(lyrics.Synced);
            Assert.Equal(["Hello", "World"], lyrics.Lines.Select(l => l.Text));

            await Until(() => follower.People.Count == 2, 5, "presence");
            Assert.Equal(["Host", "Friend"], follower.People);
        }
        finally { await follower.DisposeAsync(); }
    }

    [Fact]
    public async Task A_broken_connection_reconnects_and_the_music_goes_on()
    {
        Assert.SkipUnless(TempLibrary.HaveFfmpeg, "needs the ffmpeg CLI");
        // Long enough that neither the host nor the listener runs out of music during the test, however slow the
        // runner: with 2 × 6 s the album could end inside the watch window (a 14 s run failed on macOS CI).
        var tracks = await Album(_hostLib, "r", 2, 30);
        var (host, _) = Player(_hostLib);
        var (listener, _) = Player(_listenerLib);
        host.PlayTracks(tracks, 0);
        await using var vibe = new VibeHost(host, "Host", port: 0);
        await using var service = new VibeService(listener, new AppPaths(Path.Combine(_listenerLib.Root, "home")));
        await service.JoinAsync(Loopback(vibe), "Friend", TestContext.Current.CancellationToken);
        await Until(() => listener.State == PlaybackState.Playing && listener.AudibleItem == host.Current!.Id, 10, "listening");

        var sawReconnecting = false;
        string? stopped = null;
        service.Changed += () => { if (service.Reconnecting) sawReconnecting = true; };
        var dropped = DateTime.UtcNow;
        await vibe.DropConnectionsAsync();
        // Two seconds by the clock, not by a count of delays: on a starved thread pool each delay runs long.
        var watch = Task.Run(async () =>
        {
            while (stopped is null && DateTime.UtcNow - dropped < TimeSpan.FromSeconds(2))
            {
                if (listener.State != PlaybackState.Playing)
                {
                    stopped = $"listener {listener.State} {(DateTime.UtcNow - dropped).TotalSeconds:F2} s after the drop; "
                        + $"host {host.State} at {host.Current?.Track.Title} {host.Position.TotalSeconds:F2} s";
                }

                await Task.Delay(20);
            }
        }, TestContext.Current.CancellationToken);
        await Until(() => sawReconnecting, 5, "noticing the break");
        await Until(() => !service.Reconnecting && vibe.Listeners.Count == 1, 10, "reconnecting");
        await watch;
        Assert.True(stopped is null, $"the music stopped while reconnecting: {stopped}");
        Assert.Equal(VibeRole.Listening, service.Role);
        // A fresh clock estimate, then (after the correction cooldown) the usual tolerance.
        var until = DateTime.UtcNow.AddSeconds(5);
        while (Math.Abs(Offset(host, listener).TotalMilliseconds) > 80 && DateTime.UtcNow < until) await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.InRange(Offset(host, listener).TotalMilliseconds, -80, 80);
    }

    [Fact]
    public async Task Nearby_vibes_are_found_on_the_network()
    {
        using var discovery = new LanDiscovery();
        var invite = new Invite([new IPEndPoint(IPAddress.Parse("192.168.1.5"), 47811)], new byte[32], new byte[16], "Party");
        using var cts = new CancellationTokenSource();
        var announce = LanAnnouncer.AnnounceAsync(() => invite, cts.Token);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (discovery.Vibes.Count == 0 && DateTime.UtcNow < deadline) await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.SkipWhen(discovery.Vibes.Count == 0, "no multicast on this machine");
            Assert.Equal("Party", discovery.Vibes.Single().HostName);
            Assert.Equal(invite.Endpoints, discovery.Vibes.Single().Invite.Endpoints);
        }
        finally { cts.Cancel(); await announce; }
    }

    [Theory]
    [InlineData("100.70.1.2", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("192.168.0.1", true)]
    [InlineData("172.20.1.1", true)]
    [InlineData("203.0.113.7", false)]
    [InlineData("8.8.8.8", false)]
    public void Carrier_nat_is_recognised(string external, bool behind) =>
        Assert.Equal(behind, new PortMapping(IPAddress.Parse(external), 47811, "UPnP").BehindCarrierNat);

    [Fact]
    public async Task Wrong_secret_is_rejected_and_ending_the_vibe_tells_listeners()
    {
        Assert.SkipUnless(TempLibrary.HaveFfmpeg, "needs the ffmpeg CLI");
        var (host, _) = Player(_hostLib);
        var vibe = new VibeHost(host, "Host", port: 0);
        try
        {
            var bad = Loopback(vibe) with { Secret = new byte[16] };
            var ex = await Assert.ThrowsAsync<VibeRejectedException>(() => VibeClient.ConnectAsync(bad, "Eve", TestContext.Current.CancellationToken));
            Assert.Contains("not valid", ex.Message);

            var wrongHost = Loopback(vibe) with { Fingerprint = new byte[32] };
            await Assert.ThrowsAsync<IOException>(() => VibeClient.ConnectAsync(wrongHost, "Eve", TestContext.Current.CancellationToken));

            await using var client = await VibeClient.ConnectAsync(Loopback(vibe), "Friend", TestContext.Current.CancellationToken);
            var ended = new TaskCompletionSource<string>();
            client.Ended += (r, byHost) => { if (byHost) ended.TrySetResult(r); };
            await Until(() => vibe.Listeners.Count == 1, 5, "joined");
            await vibe.DisposeAsync();
            Assert.Equal("The host ended the vibe.", await ended.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        }
        finally { await vibe.DisposeAsync(); }
    }
}
