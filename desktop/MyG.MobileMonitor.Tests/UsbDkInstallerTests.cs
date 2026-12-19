using MyG.MobileMonitor.Services;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class UsbDkInstallerTests
{
    [Theory]
    [InlineData(0, DriverInstallResult.Installed)]
    [InlineData(3010, DriverInstallResult.InstalledRebootRequired)]
    [InlineData(1641, DriverInstallResult.InstalledRebootRequired)]
    [InlineData(1602, DriverInstallResult.Cancelled)]
    [InlineData(1223, DriverInstallResult.Cancelled)]
    [InlineData(1603, DriverInstallResult.Failed)]
    public void Maps_msiexec_exit_codes(int code, DriverInstallResult expected) =>
        Assert.Equal(expected, UsbDkInstaller.MapExitCode(code));

    [Fact]
    public void Rejects_tampered_package() => Assert.False(UsbDkInstaller.HashMatches(new byte[] { 1, 2, 3 }));

    [Fact]
    public void Pinned_release_is_https_github() =>
        Assert.StartsWith("https://github.com/daynix/UsbDk/releases/download/", UsbDkInstaller.Url);
}
