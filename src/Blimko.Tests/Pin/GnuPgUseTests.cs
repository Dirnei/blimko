using System.IO.MemoryMappedFiles;
using System.Net.Sockets;
using System.Net;
using Blimko.Pin;
using Blimko;

public class GnuPgUseTests
{
    [WindowsFact]
    public void Shared_memory_of_other_pageant_clients_is_found()
    {
        var name = Guid.NewGuid().ToString("N");
        Assert.DoesNotContain(GnuPgUse.SharedMemory()!, n => n.Contains(name));
        using var map = MemoryMappedFile.CreateNew("BlimkoTest-" + name, 100);
        Assert.Contains("BlimkoTest-" + name, GnuPgUse.SharedMemory()!);
        Assert.True(GnuPgUse.IsPageantRequest("PageantRequest00001234"));
        Assert.True(GnuPgUse.IsPageantRequest("WSLPageantRequest"));
        Assert.False(GnuPgUse.IsPageantRequest("BlimkoRequest-1"));
    }

    [WindowsFact]
    public async Task Connection_from_another_program_counts_but_not_one_to_itself()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        // Not this process, because the test host has connections of its own.
        Assert.False(GnuPgUse.HasClient(int.MaxValue));
        using var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe",
            ["-NoProfile", "-NonInteractive", "-Command", $"$c = New-Object Net.Sockets.TcpClient('127.0.0.1', {port}); [void]$c.GetStream().ReadByte()"]) { CreateNoWindow = true, UseShellExecute = false })!;
        using (var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(20)))
        {
            Assert.True(GnuPgUse.HasClient(other.Id));
            Assert.True(GnuPgUse.HasClient(Environment.ProcessId));
        }
        await other.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(GnuPgUse.HasClient(other.Id));
    }

    [Fact]
    public void Program_finds_the_installation_it_belongs_to()
    {
        var test = Instance.Named("test-x1");
        Assert.Equal(test, Instance.OfProgram(test.PinExe));
        Assert.Equal(Instance.Default, Instance.OfProgram(Instance.Default.PinExe));
        Assert.Null(Instance.OfProgram(@"C:\Elsewhere\Blimko\bin\blimko-pin.exe"));
        Assert.Null(Instance.OfProgram(test.AppExe));
    }
}
