using System.Buffers.Binary;

namespace Blimko.Core.Agent;

/// <summary>Reads SSH agent messages: a 4 byte length, then a type byte and its data.</summary>
public static class AgentMessage
{
    public const int MaxLength = 8192;

    public const byte Failure = 5, Success = 6, RequestIdentities = 11, IdentitiesAnswer = 12,
        SignRequest = 13, SignResponse = 14, Extension = 27;

    /// <summary>The answer for a request that could not be completed.</summary>
    public static byte[] FailureReply => [0, 0, 0, 1, Failure];
    public static byte[] SuccessReply => [0, 0, 0, 1, Success];

    public static byte Type(ReadOnlySpan<byte> message) => message.Length < 5 ? (byte)0 : message[4];

    /// <summary>Returns the next message including its length, or null when the client is done.</summary>
    /// <exception cref="InvalidDataException">The message is empty, too long or incomplete.</exception>
    public static async ValueTask<byte[]?> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        var header = new byte[4];
        var read = await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (read == 0) return null;
        if (read < 4) throw new InvalidDataException("The connection ended inside a message.");

        var length = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length is 0 or > MaxLength) throw new InvalidDataException($"A message of {length} bytes is not allowed.");

        var message = new byte[4 + length];
        header.CopyTo(message, 0);
        if (await stream.ReadAtLeastAsync(message.AsMemory(4), (int)length, throwOnEndOfStream: false, ct).ConfigureAwait(false) < length)
            throw new InvalidDataException("The connection ended inside a message.");
        return message;
    }
}
