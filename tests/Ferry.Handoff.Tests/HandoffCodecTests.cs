using System.Buffers.Binary;
using System.Text;

namespace Ferry.Handoff.Tests;

public sealed class HandoffCodecTests
{
    private static HandoffJob Job(IReadOnlyList<string> sources, string target = "target", int version = HandoffCodec.CurrentVersion, HandoffMode mode = HandoffMode.Copy) =>
        new(version, Guid.NewGuid(), mode, sources, target);

    private static MemoryStream Frame(byte[] body)
    {
        byte[] bytes = new byte[sizeof(int) + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, body.Length);
        body.CopyTo(bytes, sizeof(int));
        return new MemoryStream(bytes);
    }

    private static MemoryStream FrameJson(string json) => Frame(Encoding.UTF8.GetBytes(json));

    private static string JobJson(string sourcesJson, string targetJson = "\"t\"", int version = 1) =>
        $"{{\"Version\":{version},\"JobId\":\"{Guid.NewGuid()}\",\"Mode\":\"Copy\",\"Sources\":{sourcesJson},\"Target\":{targetJson}}}";

    [Fact]
    public void Job_round_trips()
    {
        HandoffJob job = Job(["one", "two", "three"], "dest", mode: HandoffMode.Move);
        using MemoryStream ms = new();
        HandoffCodec.WriteJob(ms, job);
        ms.Position = 0;

        HandoffJob read = HandoffCodec.ReadJob(ms);

        Assert.Equal(job.Version, read.Version);
        Assert.Equal(job.JobId, read.JobId);
        Assert.Equal(HandoffMode.Move, read.Mode);
        Assert.Equal(job.Sources, read.Sources);
        Assert.Equal(job.Target, read.Target);
    }

    [Fact]
    public void Large_job_round_trips()
    {
        const int count = 50_000;
        string[] sources = new string[count];
        for (int i = 0; i < count; i++)
        {
            string head = "é漢🙂" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            sources[i] = head + new string('a', 300 - head.Length);
        }

        using MemoryStream ms = new();
        HandoffCodec.WriteJob(ms, Job(sources));
        Assert.True(ms.Length < HandoffCodec.MaxFrameBytes);
        ms.Position = 0;

        HandoffJob read = HandoffCodec.ReadJob(ms);

        Assert.Equal(sources, read.Sources);
    }

    [Fact]
    public void Unknown_version_is_refused()
    {
        using MemoryStream ms = FrameJson(JobJson("[\"a\"]", version: 2));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(ms));
        Assert.Throws<HandoffException>(() => HandoffCodec.WriteJob(new MemoryStream(), Job(["a"], version: 2)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(16 * 1024 * 1024 + 1)]
    public void Bad_frame_length_is_refused(int length)
    {
        // Only the four length bytes exist: reading or allocating a body would throw something else.
        byte[] prefix = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, length);
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(new MemoryStream(prefix)));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadReply(new MemoryStream(prefix)));
    }

    [Fact]
    public void Too_many_sources_is_refused()
    {
        string[] sources = Enumerable.Repeat("a", HandoffCodec.MaxSources + 1).ToArray();
        Assert.Throws<HandoffException>(() => HandoffCodec.WriteJob(new MemoryStream(), Job(sources)));

        string json = JobJson("[" + string.Join(',', sources.Select(_ => "\"a\"")) + "]");
        using MemoryStream ms = FrameJson(json);
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(ms));
    }

    [Fact]
    public void Empty_sources_or_empty_target_is_refused()
    {
        Assert.Throws<HandoffException>(() => HandoffCodec.WriteJob(new MemoryStream(), Job([])));
        Assert.Throws<HandoffException>(() => HandoffCodec.WriteJob(new MemoryStream(), Job(["a"], target: "")));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(FrameJson(JobJson("[]"))));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(FrameJson(JobJson("[\"a\"]", "\"\""))));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(FrameJson(JobJson("[\"\"]"))));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(FrameJson(JobJson("null"))));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(FrameJson(JobJson("[\"a\"]", "null"))));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(FrameJson(JobJson("[null]"))));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(FrameJson("null")));
    }

    [Fact]
    public void Path_longer_than_limit_is_refused()
    {
        string tooLong = new('a', HandoffCodec.MaxPathChars + 1);
        string atLimit = new('a', HandoffCodec.MaxPathChars);

        Assert.Throws<HandoffException>(() => HandoffCodec.WriteJob(new MemoryStream(), Job([tooLong])));
        Assert.Throws<HandoffException>(() => HandoffCodec.WriteJob(new MemoryStream(), Job(["a"], target: tooLong)));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(FrameJson(JobJson($"[\"{tooLong}\"]"))));
        Assert.Throws<HandoffException>(() => HandoffCodec.ReadJob(FrameJson(JobJson("[\"a\"]", $"\"{tooLong}\""))));

        using MemoryStream ms = new();
        HandoffCodec.WriteJob(ms, Job([atLimit]));
        ms.Position = 0;
        Assert.Equal(atLimit, HandoffCodec.ReadJob(ms).Sources[0]);
    }

    [Fact]
    public void Truncated_frame_throws_end_of_stream()
    {
        using MemoryStream full = new();
        HandoffCodec.WriteJob(full, Job(["abc"]));
        byte[] bytes = full.ToArray();

        Assert.Throws<EndOfStreamException>(() => HandoffCodec.ReadJob(new MemoryStream()));
        Assert.Throws<EndOfStreamException>(() => HandoffCodec.ReadJob(new MemoryStream(bytes, 0, 2)));
        Assert.Throws<EndOfStreamException>(() => HandoffCodec.ReadJob(new MemoryStream(bytes, 0, bytes.Length - 1)));
    }

    [Fact]
    public void Garbage_json_is_refused()
    {
        Random random = new(12345);
        for (int i = 0; i < 1_000; i++)
        {
            byte[] body = new byte[random.Next(1, 4096)];
            random.NextBytes(body);
            using MemoryStream valid = Frame(body);
            AssertOnlyExpectedFailure(() => HandoffCodec.ReadJob(valid));

            // A random (possibly lying) length with a random amount of data behind it.
            byte[] raw = new byte[sizeof(int) + random.Next(0, 4096)];
            random.NextBytes(raw);
            BinaryPrimitives.WriteInt32LittleEndian(raw, random.Next(-10, 5000));
            AssertOnlyExpectedFailure(() => HandoffCodec.ReadJob(new MemoryStream(raw)));
            AssertOnlyExpectedFailure(() => HandoffCodec.ReadReply(new MemoryStream(raw)));
        }
    }

    private static void AssertOnlyExpectedFailure(Action read)
    {
        try
        {
            read();
        }
        catch (Exception ex) when (ex is HandoffException or EndOfStreamException)
        {
            // expected
        }
    }

    [Theory]
    [InlineData(HandoffReplyKind.Ready, null, false)]
    [InlineData(HandoffReplyKind.Refused, "no", false)]
    [InlineData(HandoffReplyKind.Go, null, false)]
    [InlineData(HandoffReplyKind.Completed, null, false)]
    [InlineData(HandoffReplyKind.Completed, null, true)]
    public void Replies_round_trip(HandoffReplyKind kind, string? reason, bool complete)
    {
        HandoffReply reply = new(kind, reason, complete);
        using MemoryStream ms = new();
        HandoffCodec.WriteReply(ms, reply);
        ms.Position = 0;

        Assert.Equal(reply, HandoffCodec.ReadReply(ms));
    }
}
