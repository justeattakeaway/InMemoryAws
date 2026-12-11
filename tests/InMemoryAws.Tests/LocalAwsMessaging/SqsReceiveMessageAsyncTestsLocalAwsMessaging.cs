using Microsoft.Extensions.Time.Testing;

namespace InMemoryAws.Tests.LocalAwsMessaging;

[InheritsTests]
public class SqsReceiveMessageAsyncTestsLocalAwsMessaging : SqsReceiveMessageAsyncTests
{
    private readonly InMemoryAwsCloud _cloud;

    public SqsReceiveMessageAsyncTestsLocalAwsMessaging()
    {
        TimeProvider = new FakeTimeProvider();
        _cloud = new InMemoryAwsCloud
        {
            TimeProvider = TimeProvider
        };
        AccountId = _cloud.CurrentAccountId;
        Sqs = _cloud.CreateSqsClient();
    }

    protected override Task WaitForLongPollsAsync(int expectedCount, CancellationToken cancellationToken) =>
        _cloud.WaitForWaitingReceivesAsync(expectedCount, cancellationToken);

    protected override async Task SettleAsync(CancellationToken cancellationToken) =>
        await Task.Yield();
}
