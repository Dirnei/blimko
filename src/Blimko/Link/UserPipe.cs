using System.IO.Pipes;
using System.Security.Principal;

namespace Blimko.Link;

/// <summary>
/// Connects to a pipe of the bridge, but only if the bridge belongs to the same user. Another user of the PC
/// could have created a pipe with that name first. PipeOptions.CurrentUserOnly is too strict here: it refuses
/// a client that runs as administrator while the bridge does not.
/// </summary>
public static class UserPipe
{
    /// <exception cref="UnauthorizedAccessException">The pipe belongs to someone else.</exception>
    public static async Task<NamedPipeClientStream> ConnectAsync(string name, int milliseconds, CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            var socket = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await socket.ConnectAsync(milliseconds, ct).ConfigureAwait(false);
                return socket;
            }
            catch
            {
                await socket.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        // Identification only: a foreign server must not be able to act as this user.
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(milliseconds, ct).ConfigureAwait(false);
            using var me = WindowsIdentity.GetCurrent();
            var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (!IsTrusted(owner, me.User!)) throw new UnauthorizedAccessException($"The pipe {name} belongs to another user of this PC.");
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>The process that connected.</summary>
    internal static int ClientOf(NamedPipeServerStream pipe)
    {
        if (!OperatingSystem.IsWindows()) return Unix.ClientOf(pipe.SafePipeHandle);
        Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var process);
        return (int)process;
    }

    /// <summary>What a program creates as administrator belongs to the group of administrators.</summary>
    internal static bool IsTrusted(SecurityIdentifier? owner, SecurityIdentifier me) =>
        owner is not null && (owner == me || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
}
