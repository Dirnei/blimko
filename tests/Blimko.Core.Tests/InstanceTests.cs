using Blimko.Core;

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

    [Fact]
    public void Instance_argument_is_removed_from_the_arguments()
    {
        string[] args = ["status", "--instance", "t1", "--x"];
        Assert.Equal("blimko-ssh-t1", Instance.FromArgs(ref args).AgentPipe);
        Assert.Equal(["status", "--x"], args);
    }
}
