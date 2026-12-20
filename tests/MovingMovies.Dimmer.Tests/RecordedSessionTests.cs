using MovingMovies.Core.Config;
using MovingMovies.Core.Engine;
using MovingMovies.Dimmer.Protocol;

namespace MovingMovies.Dimmer.Tests;

/// <summary>The messages a real recorder sent (data/recorder-session.jsonl, see data/README.md).</summary>
public class RecordedSessionTests
{
    /// <summary>The token of the recorded hello.</summary>
    internal static readonly byte[] Token = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();

    internal static IReadOnlyList<string> Messages() =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "data", "recorder-session.jsonl"))
            .Where(l => l.Length > 0)
            .ToList();

    [Fact]
    public void Starts_with_the_hello_and_its_token()
    {
        var hello = Protocol.Messages.Parse(Messages()[0]);
        Assert.Equal("hello", hello.Type);
        Assert.True((Pairing.Pairing.Create() with { Token = Token }).Accepts(hello.GetString("token")));
        Assert.Contains("Mozilla", hello.GetString("userAgent"));
    }

    [Fact]
    public void Every_message_is_understood()
    {
        var types = new Dictionary<string, int>();
        foreach (var text in Messages())
        {
            var message = Protocol.Messages.Parse(text);
            Assert.NotNull(message.Type);
            types[message.Type] = types.GetValueOrDefault(message.Type) + 1;
            switch (message.Type)
            {
                case "poses":
                    var frame = Protocol.Messages.DecodePoses(message.Root);
                    Assert.Equal((640, 480), (frame.Width, frame.Height));
                    break;
                case "log":
                    Assert.NotNull(message.GetString("text"));
                    break;
                case "ping":
                    Assert.Contains("\"type\":\"pong\"", Protocol.Messages.Pong(message.Root));
                    break;
                case "hello":
                    break;
                default:
                    Assert.Fail($"unknown message type {message.Type}");
                    break;
            }
        }

        Assert.Equal(1, types["hello"]);
        Assert.True(types["poses"] >= 100);
        Assert.True(types["ping"] >= 5);
        Assert.True(types["log"] >= 1);
    }

    [Fact]
    public void Some_frames_tell_how_the_phone_fares()
    {
        var infos = Messages().Select(Protocol.Messages.Parse).Where(m => m.Type == "poses")
            .Select(m => Protocol.Messages.DecodePoses(m.Root).Info).Where(i => i is not null).ToList();
        Assert.NotEmpty(infos);
        Assert.True(infos[0]!.Value.TryGetProperty("fps", out _));
    }

    [Fact]
    public void The_engine_finds_the_person_and_counts_the_moves()
    {
        var engine = new MotionEngine(new Settings());
        double? last = null;
        EngineSnapshot snapshot = EngineSnapshot.Empty;
        foreach (var message in Messages().Select(Protocol.Messages.Parse).Where(m => m.Type == "poses"))
        {
            var frame = Protocol.Messages.DecodePoses(message.Root);
            engine.OnPoses(frame.Poses, frame.Width, frame.Height, frame.Time);
            snapshot = engine.Tick(last is null ? 0 : frame.Time - last.Value);
            last = frame.Time;
        }

        var person = Assert.Single(snapshot.People);
        Assert.Equal(1, person.SeatNumber);
        // The astronaut goes up and down every 2 s: that counts as exercise.
        Assert.True(person.Reps.Values.Sum() > 0);
    }
}
