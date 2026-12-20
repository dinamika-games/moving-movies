using System.Runtime.InteropServices;
using System.Text.Json;
using MovingMovies.Core.Config;
using MovingMovies.Core.Engine;
using MovingMovies.Dimmer.Protocol;
using MovingMovies.Dimmer.WebRtc;

namespace MovingMovies.Dimmer.Tests;

public class ProtocolTests
{
    /// <summary>A pose message as the recorder sends it (protocol.js, encodePoses): one person, standing.</summary>
    internal static string PosesMessage(double t, float dy = 0, bool info = false)
    {
        float[] xs = [320, 325, 315, 330, 310, 345, 295, 355, 285, 360, 280, 335, 305, 335, 305, 335, 305];
        float[] ys = [100, 95, 95, 100, 100, 150, 150, 200, 200, 240, 240, 260, 260, 340, 340, 420, 420];
        var k = Enumerable.Range(0, 17).SelectMany(i => new[] { xs[i], ys[i] + dy, 0.9f });
        var infoPart = info ? "\"info\":{\"fps\":4.5,\"followMs\":140}," : "";
        return $$"""{{{infoPart}}"type":"poses","t":{{t}},"w":640,"h":480,"poses":[{"b":[270,80,370,{{430 + dy}}],"s":0.87,"k":[{{string.Join(',', k)}}]}]}""";
    }

    [Fact]
    public void Decodes_the_recorders_poses()
    {
        var message = Messages.Parse(PosesMessage(12.5, info: true));
        Assert.Equal("poses", message.Type);
        var frame = Messages.DecodePoses(message.Root);
        Assert.Equal(12.5, frame.Time);
        Assert.Equal((640, 480), (frame.Width, frame.Height));
        var pose = Assert.Single(frame.Poses);
        Assert.Equal(270, pose.Box.X0);
        Assert.Equal(430, pose.Box.Y1);
        Assert.Equal(0.87f, pose.Score);
        Assert.Equal(17, pose.Keypoints.Length);
        Assert.Equal(new Core.Pose.Keypoint(305, 420, 0.9f), pose.Keypoints[16]);
        Assert.NotNull(frame.Info);
    }

    [Theory]
    [InlineData("""{"type":"poses","t":1,"w":0,"h":480,"poses":[]}""")]
    [InlineData("""{"type":"poses","t":1,"w":640,"h":480}""")]
    [InlineData("""{"type":"poses","t":1,"w":640,"h":480,"poses":[{"b":[1,2,3],"s":1,"k":[]}]}""")]
    [InlineData("""{"type":"poses","t":1,"w":640,"h":480,"poses":[{"b":[1,2,3,4],"s":1,"k":[1,2,3]}]}""")]
    [InlineData("""{"type":"poses","t":"soon","w":640,"h":480,"poses":[]}""")]
    public void Rejects_malformed_poses(string text) =>
        Assert.Throws<FormatException>(() => Messages.DecodePoses(Messages.Parse(text).Root));

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"token":"x"}""")]
    public void Messages_without_a_type_have_none(string text) => Assert.Null(Messages.Parse(text).Type);

    [Fact]
    public void Answers_a_ping_with_its_numbers()
    {
        var pong = JsonDocument.Parse(Messages.Pong(Messages.Parse("""{"type":"ping","n":7,"at":1234.5}""").Root)).RootElement;
        Assert.Equal("pong", pong.GetProperty("type").GetString());
        Assert.Equal(7, pong.GetProperty("n").GetInt32());
        Assert.Equal(1234.5, pong.GetProperty("at").GetDouble());
    }

    [Fact]
    public void State_has_what_the_recorder_draws()
    {
        var engine = new MotionEngine(new Settings());
        for (int i = 0; i < 30; i++)
        {
            var frame = Messages.DecodePoses(Messages.Parse(PosesMessage(i / 15.0)).Root);
            engine.OnPoses(frame.Poses, frame.Width, frame.Height, frame.Time);
        }

        var state = JsonDocument.Parse(Messages.EncodeState(engine.Tick(0.033))).RootElement;
        Assert.Equal("state", state.GetProperty("type").GetString());
        var person = Assert.Single(state.GetProperty("people").EnumerateArray());
        Assert.Equal(1, person.GetProperty("seat").GetInt32());
        Assert.True(person.GetProperty("seen").GetBoolean());
        Assert.InRange(person.GetProperty("energy").GetDouble(), 0, 1);
        Assert.Equal(51, person.GetProperty("k").GetArrayLength());
        Assert.Equal(JsonValueKind.Array, state.GetProperty("ghosts").ValueKind);
    }
}

public class SdpTests
{
    private const string Offer =
        "v=0\r\no=rtc 1 0 IN IP4 127.0.0.1\r\ns=-\r\nt=0 0\r\na=group:BUNDLE 0\r\n" +
        "m=application 50000 UDP/DTLS/SCTP webrtc-datachannel\r\nc=IN IP4 192.168.1.6\r\na=mid:0\r\n" +
        "a=ice-ufrag:abcdefgh\r\na=ice-pwd:abcdefghabcdefghabcdefgh\r\n" +
        "a=candidate:1 1 UDP 2122317823 192.168.1.6 50000 typ host\r\n" +
        "a=candidate:2 1 UDP 2122317567 127.0.0.1 50000 typ host\r\n" +
        "a=candidate:3 1 UDP 2122317311 fe80::1 50000 typ host\r\n" +
        "a=candidate:4 1 UDP 2122317055 172.17.0.1 50000 typ host\r\n" +
        "a=candidate:5 1 UDP 1686052607 85.1.2.3 50000 typ srflx raddr 0.0.0.0 rport 0\r\n";

    [Fact]
    public void Finds_the_mid() => Assert.Equal("0", Sdp.Mid(Offer));

    [Fact]
    public void Takes_the_IPv4_host_candidates_without_loopback() =>
        Assert.Equal(["192.168.1.6:50000", "172.17.0.1:50000"], Sdp.HostCandidates(Offer).Select(c => c.ToString()));

    [Fact]
    public void The_synthetic_answer_carries_the_phones_credentials()
    {
        var answer = Sdp.SyntheticAnswer("0", "pUfrag01", "phonePassword01234567890");
        Assert.Contains("a=ice-ufrag:pUfrag01\r\n", answer);
        Assert.Contains("a=ice-pwd:phonePassword01234567890\r\n", answer);
        Assert.Contains("a=setup:active\r\n", answer);
        Assert.Contains("a=mid:0\r\n", answer);
    }
}

public class NativeLayoutTests
{
    /// <summary>
    /// The structs must match rtc.h, as C lays them out on 64-bit platforms (sizeof and
    /// offsetof, measured with gcc against third-party/libdatachannel v0.25.0).
    /// </summary>
    [Fact]
    public void Structs_match_rtc_h()
    {
        Assert.Equal(88, Marshal.SizeOf<Rtc.Configuration>());
        Assert.Equal(72, (int)Marshal.OffsetOf<Rtc.Configuration>(nameof(Rtc.Configuration.PortRangeBegin)));
        Assert.Equal(84, (int)Marshal.OffsetOf<Rtc.Configuration>(nameof(Rtc.Configuration.DisableFingerprintVerification)));
        Assert.Equal(32, Marshal.SizeOf<Rtc.DataChannelInit>());
        Assert.Equal(16, (int)Marshal.OffsetOf<Rtc.DataChannelInit>(nameof(Rtc.DataChannelInit.Protocol)));
        Assert.Equal(26, (int)Marshal.OffsetOf<Rtc.DataChannelInit>(nameof(Rtc.DataChannelInit.Stream)));
        Assert.Equal(16, Marshal.SizeOf<Rtc.LocalDescriptionInit>());
    }
}
