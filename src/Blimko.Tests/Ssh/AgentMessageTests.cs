using Blimko.Ssh;
using Blimko;

public class AgentMessageTests
{
    private static MemoryStream Bytes(params byte[] b) => new(b);

    [Fact]
    public async Task Reads_several_messages_one_after_the_other()
    {
        var s = Bytes(0, 0, 0, 1, 11, 0, 0, 0, 2, 13, 7);
        Assert.Equal([0, 0, 0, 1, 11], await AgentMessage.ReadAsync(s));
        Assert.Equal([0, 0, 0, 2, 13, 7], await AgentMessage.ReadAsync(s));
        Assert.Null(await AgentMessage.ReadAsync(s));
    }

    [Fact]
    public async Task Reads_a_message_that_arrives_byte_by_byte() =>
        Assert.Equal([0, 0, 0, 3, 11, 1, 2], await AgentMessage.ReadAsync(new Trickle([0, 0, 0, 3, 11, 1, 2])));

    [Theory]
    [InlineData(new byte[] { 0xff, 0xff, 0xff, 0xff, 11 })] // 4 GB announced
    [InlineData(new byte[] { 0, 0, 0x20, 0x01, 11 })]       // one byte over the limit
    [InlineData(new byte[] { 0, 0, 0, 0 })]                 // no type byte
    [InlineData(new byte[] { 0, 0 })]                       // cut off in the length
    [InlineData(new byte[] { 0, 0, 0, 9, 11, 1 })]          // cut off in the body
    public async Task Rejects_bad_messages(byte[] data) =>
        await Assert.ThrowsAsync<InvalidDataException>(async () => await AgentMessage.ReadAsync(Bytes(data)));

    [Fact]
    public async Task Accepts_the_largest_allowed_message()
    {
        var m = new byte[4 + 8192];
        m[2] = 0x20; m[4] = 11;
        Assert.Equal(m, await AgentMessage.ReadAsync(Bytes(m)));
    }

    private sealed class Trickle(byte[] data) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) => base.ReadAsync(b[..Math.Min(1, b.Length)], ct);
    }
}
