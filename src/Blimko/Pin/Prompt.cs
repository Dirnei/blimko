using System.Security.Cryptography;
using Blimko.Install;
using Blimko.Ssh;

namespace Blimko.Pin;

public enum PromptKind { Pin, Confirm, Message }

public enum PromptResult { Ok, NotOk, Cancelled, TimedOut }

/// <summary>What gpg-agent wants to be shown. An underscore in a button's text marks the key that presses it.</summary>
public sealed record Prompt
{
    public PromptKind Kind { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    /// <summary>The text beside the PIN field.</summary>
    public string? Label { get; init; }
    public string? Error { get; init; }
    public string? Ok { get; init; }
    public string? NotOk { get; init; }
    public string? Cancel { get; init; }
    public TimeSpan? Timeout { get; init; }
}

/// <summary>What the user entered, as UTF-8 in memory that is never copied by the runtime and is overwritten after use.</summary>
public sealed class Secret : IDisposable
{
    private readonly byte[] _bytes;
    private int _length;

    public Secret(int capacity) => _bytes = GC.AllocateArray<byte>(capacity, pinned: true);

    /// <summary>Takes the bytes and overwrites the source.</summary>
    public static Secret From(Span<byte> source)
    {
        var s = new Secret(source.Length);
        source.CopyTo(s._bytes);
        s._length = source.Length;
        CryptographicOperations.ZeroMemory(source);
        return s;
    }

    /// <summary>Turns the characters into UTF-8 and overwrites them.</summary>
    public static Secret From(Span<char> source)
    {
        var s = new Secret(System.Text.Encoding.UTF8.GetMaxByteCount(source.Length));
        s._length = System.Text.Encoding.UTF8.GetBytes(source, s._bytes);
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(source));
        return s;
    }

    public ReadOnlySpan<byte> Bytes => _bytes.AsSpan(0, _length);
    internal bool IsCleared => _length == 0 && !_bytes.AsSpan().ContainsAnyExcept((byte)0);

    internal void Add(byte b) => _bytes[_length++] = b;
    internal void Add(ReadOnlySpan<byte> bytes) { foreach (var b in bytes) Add(b); }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_bytes);
        _length = 0;
    }
}

/// <param name="Pin">Set when a PIN was asked for and entered. The session clears it.</param>
public sealed record PromptAnswer(PromptResult Result, Secret? Pin = null)
{
    public static PromptAnswer Entered(Secret pin) => new(PromptResult.Ok, pin);
    public override string ToString() => Result.ToString(); // never the PIN
}

public interface IPromptWindow
{
    /// <summary>Shows the prompt and waits for the user. When it throws, the original PIN program takes over.</summary>
    /// <param name="stop">gpg-agent is gone, so nobody waits for the answer any more.</param>
    PromptAnswer Ask(Prompt prompt, CancellationToken stop);
}
