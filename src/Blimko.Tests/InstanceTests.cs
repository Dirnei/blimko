using Blimko.Ssh;
using Blimko;

public class InstanceTests
{
    [Fact]
    public void Test_instance_shares_no_name_with_the_installation()
    {
        var real = Instance.Default;
        var test = Instance.Named("t1");
        foreach (var p in typeof(Instance).GetProperties().Where(p => p.PropertyType == typeof(string) && p.GetMethod!.IsPublic))
            Assert.NotEqual(p.GetValue(real), p.GetValue(test));
    }

    [WindowsFact]
    public void Pipes_have_the_name_of_the_windows_user()
    {
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        Assert.Equal("blimko-ssh-" + me.User, Instance.Default.AgentPipe); // pipe names are shared by all users of the PC
        Assert.Equal("blimko-control-" + me.User, Instance.Default.ControlPipe);
    }

    [Fact]
    public void Instance_argument_is_removed_from_the_arguments()
    {
        string[] args = ["status", "--instance", "t1", "--x"];
        Assert.Equal(Instance.Named("t1").AgentPipe, Instance.FromArgs(ref args).AgentPipe);
        Assert.Equal(["status", "--x"], args);
    }
}
