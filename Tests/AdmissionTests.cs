using Gatekeeper;

public class AdmissionTests
{
    [Fact]
    public void DenialsDoNotAccumulateDebt()
    {
        var s = new Schedule(2, 100);
        Assert.Equal(0, s.Delay(0));
        Assert.Equal(0, s.Delay(0));
        Assert.Equal(100, s.Delay(0));
        Assert.Equal(1, s.Delay(99));
        Assert.Equal(0, s.Delay(100));
        Assert.Equal(0, s.Delay(10000));
    }

    [Fact]
    public void NoOverAdmissionAtOneInstant()
    {
        var s = new Schedule(23, 100);
        int granted = 0;
        Parallel.For(0, 5000, i => { if (s.Delay(5) == 0) Interlocked.Increment(ref granted); });
        Assert.Equal(23, granted);
    }
}
