using MyG.MobileMonitor.Devices;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class PairingConsentTrackerTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 19, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Nothing_is_new_without_a_window()
    {
        var t = new PairingConsentTracker(new ManualTime(T0));
        Assert.False(t.IsOpen);
        Assert.Empty(t.TakeNewlyPaired(["A"]));
    }

    [Fact]
    public void Window_expires()
    {
        var time = new ManualTime(T0);
        var t = new PairingConsentTracker(time);
        t.Begin([], TimeSpan.FromMinutes(2));
        time.Now = T0.AddMinutes(3);
        Assert.False(t.IsOpen);
        Assert.Empty(t.TakeNewlyPaired(["A"]));
    }

    [Fact]
    public void Extending_window_keeps_original_baseline()
    {
        var time = new ManualTime(T0);
        var t = new PairingConsentTracker(time);
        t.Begin(["OLD"], TimeSpan.FromMinutes(2));
        time.Now = T0.AddMinutes(1);
        t.Begin(["OLD", "B"], TimeSpan.FromMinutes(2));   // B ilk pencerede eşleşti
        Assert.Equal(new[] { "B" }, t.TakeNewlyPaired(["OLD", "B"]));
        time.Now = T0.AddMinutes(2.5);
        Assert.True(t.IsOpen);
    }

    [Fact]
    public void Cancel_closes_window()
    {
        var t = new PairingConsentTracker(new ManualTime(T0));
        t.Begin([], TimeSpan.FromMinutes(5));
        t.Cancel();
        Assert.Empty(t.TakeNewlyPaired(["A"]));
    }
}
