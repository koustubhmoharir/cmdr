using Services.Core;

public class WindowsPublisherTests
{
    [Theory]
    [InlineData(@"C:\Program Files\Vendor\service.exe -run", @"C:\Program Files\Vendor\service.exe")]
    [InlineData("\"C:\\Program Files\\Vendor\\service.exe\" -run", @"C:\Program Files\Vendor\service.exe")]
    [InlineData(@"\\server\share\service.exe", null)]
    [InlineData(@"\\?\C:\service.exe", null)]
    [InlineData(@"C:\dir\..\service.exe", null)]
    [InlineData(@"service.exe", null)]
    [InlineData("\"C:\\service.exe\"extra", null)]
    public void ParsesOnlyAbsoluteLocalExecutablePaths(string input, string? expected) =>
        Assert.Equal(expected, WindowsPublisher.ExecutablePath(input));

    [Fact]
    public void ReadsOrdinaryExecutableAndRejectsAmbiguousCommand()
    {
        string? observed = null;
        string Company(string p) { observed = p; return "Vendor"; }
        Assert.Equal("Vendor", WindowsPublisher.Resolve(@"C:\Program Files\Vendor\svc.exe -x", () => null, Company, p => p.EndsWith("svc.exe")));
        Assert.Equal(@"C:\Program Files\Vendor\svc.exe", observed);
        Assert.Equal("", WindowsPublisher.Resolve(@"C:\Program Files\Vendor\svc.exe", () => null, Company, _ => true));
    }

    [Fact]
    public void HostedServiceUsesDllAndNeverFallsBackToHost()
    {
        string? observed = null;
        string Company(string p) { observed = p; return "Publisher"; }
        var host = @"C:\Windows\System32\svchost.exe -k example";
        Assert.Equal("", WindowsPublisher.Resolve(host, () => null, Company, _ => true));
        Assert.Null(observed);
        Assert.Equal("", WindowsPublisher.Resolve(host, () => @"\\remote\share\x.dll", Company, _ => true));
        Assert.Equal("Publisher", WindowsPublisher.Resolve(host, () => @"C:\Windows\System32\example.dll", Company, _ => true));
        Assert.Equal(@"C:\Windows\System32\example.dll", observed);
    }
    [Fact]
    public void SupportsSystemRootFormsAndFailsClosedOnUnsafePaths()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Assert.Equal(root + @"\System32\svchost.exe", WindowsPublisher.ExecutablePath(@"\SystemRoot\System32\svchost.exe -k test"));
        Assert.Equal(root + @"\System32\svchost.exe", WindowsPublisher.ExecutablePath(@"%SystemRoot%\System32\svchost.exe -k test"));
        Assert.Equal("", WindowsPublisher.Resolve(@"Z:\service.exe", () => null, _ => "bad", _ => false));
        Assert.Equal("", WindowsPublisher.Resolve(@"C:\Program Files\service.exe", () => null, _ => "bad", _ => true, _ => true));
    }

    [Fact]
    public async Task PublisherFlowsToServiceRow()
    {
        var control = new PublisherControl();
        var manager = new WindowsServices((_, _, _) => throw new InvalidOperationException(), control);
        var row = Assert.Single(await manager.ListAsync(ServiceScope.System, default));
        Assert.Equal("Example company", row.Publisher);
    }

    private sealed class PublisherControl : IWindowsServiceControl
    {
        public IReadOnlyList<WindowsServiceSnapshot> List(CancellationToken ct) =>
            new[] { new WindowsServiceSnapshot("svc", "Service", 0x10, 4, 1, 0, "manual", "", Publisher: "Example company") };
        public IWindowsServiceHandle Open(string name, ServiceAction action) => throw new InvalidOperationException();
    }
}
