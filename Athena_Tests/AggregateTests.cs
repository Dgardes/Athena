using Athena_Experiment;

namespace Athena_Tests;

public class AggregateTests
{
    [Fact]
    public void SpreadUsesSampleDeviation()
    {
        var spread = Aggregate.Describe([2, 4, 9]);

        Assert.Equal(5, spread.Mean);
        Assert.Equal(Math.Sqrt(13), spread.Deviation, 6);
        Assert.Equal(2, spread.Min);
        Assert.Equal(9, spread.Max);
    }
}
