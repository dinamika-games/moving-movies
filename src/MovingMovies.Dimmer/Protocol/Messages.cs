using System.Text.Json;
using System.Text.Json.Nodes;
using MovingMovies.Core.Engine;
using MovingMovies.Core.Pose;

namespace MovingMovies.Dimmer.Protocol;

/// <summary>
/// The messages between the recorder (the phone) and the dimmer: JSON text over the data
/// channel. The recorder's side is web/recorder/protocol.js; keep the two in sync.
/// </summary>
/// <remarks>
/// <code>
/// recorder → dimmer
///   { type: 'hello', token, userAgent }       first message: the pairing's token
///   { type: 'poses', t, w, h, poses: [{ b: [x0, y0, x1, y1], s, k: [x, y, s, … × 17] }], info? }
///       every processed frame. t: seconds on the phone's monotonic clock; w, h: frame size;
///       coordinates in pixels of the mirrored frame. info, now and then: how the phone fares.
///   { type: 'ping', n, at }                   every second, so the dimmer knows the phone is there
///   { type: 'log', text }                     the phone's log and errors, for the dimmer's log
/// dimmer → recorder
///   { type: 'welcome' }                       the token was right
///   { type: 'pong', n, at }                   the answer to a ping (the phone measures the round trip)
///   { type: 'state', people: [{ id, seat, seen, energy, k }], ghosts: [k, …] }
///       about 15 times a second. energy: 0..1, how much of the most a person can bank is left;
///       k as above, smoothed.
/// </code>
/// </remarks>
public static class Messages
{
    /// <summary>A message from the phone; <see cref="Type"/> is null if it isn't valid JSON.</summary>
    public sealed record Incoming(string? Type, JsonElement Root)
    {
        public string? GetString(string name) =>
            Root.ValueKind == JsonValueKind.Object && Root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;
    }

    public static Incoming Parse(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement.Clone();
            var type = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString()
                : null;
            return new Incoming(type, root);
        }
        catch (JsonException)
        {
            return new Incoming(null, default);
        }
    }

    /// <summary>The poses of one frame from the phone.</summary>
    public sealed record PosesFrame(double Time, int Width, int Height, IReadOnlyList<PoseDetection> Poses, JsonElement? Info);

    /// <summary>Reads a 'poses' message. Throws <see cref="FormatException"/> on malformed input.</summary>
    public static PosesFrame DecodePoses(JsonElement root)
    {
        try
        {
            double t = root.GetProperty("t").GetDouble();
            int w = root.GetProperty("w").GetInt32();
            int h = root.GetProperty("h").GetInt32();
            if (w <= 0 || h <= 0 || !double.IsFinite(t)) throw new FormatException("bad frame size or time");
            var poses = new List<PoseDetection>();
            foreach (var p in root.GetProperty("poses").EnumerateArray())
            {
                var b = p.GetProperty("b");
                var k = p.GetProperty("k");
                if (b.GetArrayLength() != 4 || k.GetArrayLength() != 3 * PoseDetection.KeypointCount)
                    throw new FormatException("malformed pose");
                var box = new Box(b[0].GetSingle(), b[1].GetSingle(), b[2].GetSingle(), b[3].GetSingle());
                var kps = new Keypoint[PoseDetection.KeypointCount];
                for (int i = 0; i < kps.Length; i++) kps[i] = new Keypoint(k[3 * i].GetSingle(), k[3 * i + 1].GetSingle(), k[3 * i + 2].GetSingle());
                poses.Add(new PoseDetection(box, p.GetProperty("s").GetSingle(), kps));
            }

            JsonElement? info = root.TryGetProperty("info", out var i0) && i0.ValueKind == JsonValueKind.Object ? i0 : null;
            return new PosesFrame(t, w, h, poses, info);
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new FormatException("malformed poses message", e);
        }
    }

    public static string Welcome() => """{"type":"welcome"}""";

    /// <summary>The answer to a ping: its n and at, sent back as they came.</summary>
    public static string Pong(JsonElement ping)
    {
        var pong = new JsonObject { ["type"] = "pong" };
        if (ping.TryGetProperty("n", out var n)) pong["n"] = JsonNode.Parse(n.GetRawText());
        if (ping.TryGetProperty("at", out var at)) pong["at"] = JsonNode.Parse(at.GetRawText());
        return pong.ToJsonString();
    }

    /// <summary>The 'state' message from an engine snapshot.</summary>
    public static string EncodeState(EngineSnapshot snapshot)
    {
        var people = new JsonArray();
        foreach (var p in snapshot.People)
        {
            people.Add(new JsonObject
            {
                ["id"] = p.TrackId,
                ["seat"] = p.SeatNumber,
                ["seen"] = p.SeenNow,
                ["energy"] = Math.Round(p.CreditFraction, 3),
                ["k"] = Flatten(p.Pose.Keypoints),
            });
        }

        var ghosts = new JsonArray();
        foreach (var g in snapshot.GhostPoses) ghosts.Add(Flatten(g.Keypoints));
        return new JsonObject { ["type"] = "state", ["people"] = people, ["ghosts"] = ghosts }.ToJsonString();
    }

    private static JsonArray Flatten(Keypoint[] kps)
    {
        var a = new JsonArray();
        foreach (var q in kps)
        {
            a.Add(Math.Round(q.X, 1));
            a.Add(Math.Round(q.Y, 1));
            a.Add(Math.Round(q.Score, 2));
        }

        return a;
    }
}
