using Services.Core;

namespace Termex.Tests;

public class ServiceElevationTests
{
    [Theory]
    [InlineData("termex.exe")]
    [InlineData("dotnet.exe")]
    public void HelperUsesOnlyTheCurrentExecutableAndExactTarget(string exe)
    {
        string host = Path.GetFullPath(exe);
        string? dll = exe == "dotnet.exe" ? Path.GetFullPath("test folder/termex.dll") : null;
        var command = ServiceElevation.Command(host, dll, "Example & Worker", ServiceAction.Restart);
        Assert.Equal(host, command.FileName);
        Assert.True(command.UseShellExecute);
        Assert.Equal("runas", command.Verb);
        string[] args = [ServiceElevation.Flag, "Restart", "Example & Worker"];
        Assert.Equal(dll == null ? args : [dll, .. args], command.ArgumentList);
    }

    [Fact]
    public void RejectsInvalidHelperRequestsBeforeOpeningTheManager()
    {
        string flag = ServiceElevation.Flag;
        Assert.NotEqual(0, Program.Run([flag, "Restart", "invalid/name"]));
        Assert.NotEqual(0, Program.Run([flag, "1", "example"]));
        Assert.NotEqual(0, Program.Run([flag, "Start", "example", "extra"]));
        Assert.Throws<InvalidOperationException>(() => ServiceElevation.Command(
            Path.GetFullPath("dotnet.exe"), null, "example", ServiceAction.Start));
    }

    [Fact]
    public void PartialFailuresRetainTheirPhaseAndCannotTriggerAnotherElevation()
    {
        var result = ServiceElevation.Decode(ServiceElevation.Encode(new(Outcome.PartialFailure, "") { NativeError = 5 }));
        Assert.Equal(Outcome.PartialFailure, result.Outcome);
        Assert.Equal(5, result.NativeError);
        Assert.Contains("stopped", result.Message);
        Assert.Equal(Outcome.Error, ServiceElevation.Decode(-1).Outcome);
        Assert.Equal(Outcome.Success, ServiceElevation.Decode(0).Outcome);
        Assert.Equal(Outcome.Error, ServiceElevation.Decode(ServiceElevation.Encode(new(Outcome.Denied, "") { NativeError = 5 })).Outcome);
    }

    [Fact]
    public void DisabledSystemdUnitStillAllowsManualStart() =>
        Assert.True(new ServiceInfo("example.service", ServiceState.Stopped, "disabled", "", null, null, "").CanStart);
}
