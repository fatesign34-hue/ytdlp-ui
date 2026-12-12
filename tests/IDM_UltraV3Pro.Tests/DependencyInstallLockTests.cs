using IDM_UltraV3Pro.Services.Dependencies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class DependencyInstallLockTests
{
    [TestMethod]
    public async Task InstallLockCanBeReleasedAfterAnAsyncThreadSwitchAsync()
    {
        DependencyInstallLock installLock = await DependencyInstallLock.AcquireAsync(CancellationToken.None);

        await Task.Run(static () => Thread.Sleep(20));
        installLock.Dispose();

        using DependencyInstallLock next = await DependencyInstallLock.AcquireAsync(CancellationToken.None);
    }

    [TestMethod]
    public void DependencyProgressBindingIsExplicitlyOneWay()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string xamlPath = Path.Combine(projectRoot, "Views", "DependencyWindow.xaml");
        string xaml = File.ReadAllText(xamlPath);

        StringAssert.Contains(xaml, "Value=\"{Binding Progress, Mode=OneWay}\"");
    }

    [TestMethod]
    public void TaskLogBindingIsExplicitlyOneWay()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string xamlPath = Path.Combine(projectRoot, "Views", "TaskLogWindow.xaml");
        string xaml = File.ReadAllText(xamlPath);

        StringAssert.Contains(xaml, "Text=\"{Binding Log, Mode=OneWay}\"");
        Assert.IsFalse(xaml.Contains("Binding Log, Mode=TwoWay", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(xaml.Contains("Binding Log, Mode=OneWayToSource", StringComparison.OrdinalIgnoreCase));
    }
}
