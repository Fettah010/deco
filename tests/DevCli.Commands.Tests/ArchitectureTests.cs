using DevCli.Commands;
using DevCli.Core;

namespace DevCli.Commands.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void CommandsDoNotReferenceInfrastructure()
    {
        Assert.DoesNotContain(
            typeof(StoreJson).Assembly.GetReferencedAssemblies(),
            reference => reference.Name == "DevCli.Infrastructure");
    }

    [Fact]
    public void CoreDoesNotReferenceInfrastructure()
    {
        Assert.DoesNotContain(
            typeof(CliConstants).Assembly.GetReferencedAssemblies(),
            reference => reference.Name == "DevCli.Infrastructure");
    }
}
