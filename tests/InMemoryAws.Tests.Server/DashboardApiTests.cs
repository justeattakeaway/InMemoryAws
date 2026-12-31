using InMemoryAws.Server;
using InMemoryAws.Sqs.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Shouldly;

namespace InMemoryAws.Tests.Server;

/// <summary>
/// Covers the dashboard's read and delete of a queue's messages, waiting or in flight, which go
/// through the queue's own <see cref="SqsQueueResource.Peek"/> and
/// <see cref="SqsQueueResource.RemoveMessage"/>.
/// </summary>
public class DashboardApiTests
{
    private const string AccountId = "000000000000";

    private static (CloudRegistry Registry, InternalSqsClient Sqs, string QueueUrl) CreateQueue(string queueName)
    {
        var registry = new CloudRegistry(AccountId, "us-east-1", new Uri("http://localhost:4566"));
        var sqs = new InternalSqsClient(registry.DefaultCloud);
        var queueUrl = sqs.CreateQueue(new CreateQueueRequest { QueueName = queueName }).QueueUrl!;
        return (registry, sqs, queueUrl);
    }

    private static string Send(InternalSqsClient sqs, string queueUrl, string body)
    {
        var response = sqs.SendMessage(new SendMessageRequest
        {
            QueueUrl = queueUrl,
            MessageBody = body
        });
        return response.MessageId!;
    }

    [Test]
    public async Task GetQueueMessages_ReturnsWaitingMessagesWithoutConsumingThem()
    {
        var (registry, sqs, queueUrl) = CreateQueue("dashboard-queue");
        Send(sqs, queueUrl, "first");
        Send(sqs, queueUrl, "second");

        var result = DashboardApi.GetQueueMessages(registry, AccountId, null, "dashboard-queue")
            .ShouldBeOfType<JsonHttpResult<DashboardApi.QueueMessages>>();

        result.Value!.PendingMessages.Select(m => m.Body).ShouldBe(["first", "second"]);
        result.Value.InFlightMessages.ShouldBeEmpty();

        // Looking must not consume: the messages are still there to be received.
        var received = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queueUrl,
            MaxNumberOfMessages = 10
        });
        received.Messages!.Select(m => m.Body).ShouldBe(["first", "second"]);

        // ...and once received they move from waiting to in flight.
        var afterReceive = DashboardApi.GetQueueMessages(registry, AccountId, null, "dashboard-queue")
            .ShouldBeOfType<JsonHttpResult<DashboardApi.QueueMessages>>();
        afterReceive.Value!.PendingMessages.ShouldBeEmpty();
        afterReceive.Value.InFlightMessages.Select(m => m.Body).ShouldBe(["first", "second"], ignoreOrder: true);
    }

    [Test]
    public async Task DeleteMessage_RemovesOnlyThatMessageAndLeavesTheRestInOrder()
    {
        var (registry, sqs, queueUrl) = CreateQueue("dashboard-delete-queue");
        Send(sqs, queueUrl, "first");
        var second = Send(sqs, queueUrl, "second");
        Send(sqs, queueUrl, "third");

        DashboardApi.DeleteMessage(registry, AccountId, null, "dashboard-delete-queue", second)
            .ShouldBeOfType<NoContent>();

        var received = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queueUrl,
            MaxNumberOfMessages = 10
        });
        received.Messages!.Select(m => m.Body).ShouldBe(["first", "third"]);
    }

    [Test]
    public async Task DeleteMessage_UnknownMessageId_ReturnsNotFound()
    {
        var (registry, sqs, queueUrl) = CreateQueue("dashboard-missing-queue");
        Send(sqs, queueUrl, "first");

        DashboardApi.DeleteMessage(registry, AccountId, null, "dashboard-missing-queue", "no-such-message-id")
            .ShouldBeOfType<NotFound<string>>();

        var received = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queueUrl,
            MaxNumberOfMessages = 10
        });
        received.Messages!.ShouldHaveSingleItem().Body.ShouldBe("first");
    }

    [Test]
    public void GetState_ListsTheViewedRegionEvenWhenItIsEmpty()
    {
        var registry = new CloudRegistry(AccountId, "us-east-1", new Uri("http://localhost:4566"));
        var euSqs = new InternalSqsClient(registry.DefaultCloud, "eu-west-1");
        var queueUrl = euSqs.CreateQueue(new CreateQueueRequest { QueueName = "dashboard-eu-queue" }).QueueUrl!;
        euSqs.DeleteQueue(new DeleteQueueRequest { QueueUrl = queueUrl });

        // eu-west-1 holds nothing now, but the dashboard is still viewing it: the region selector
        // must keep offering it, or the viewer can no longer switch away from it.
        var state = DashboardApi.GetState(registry, AccountId, "eu-west-1")
            .ShouldBeOfType<JsonHttpResult<DashboardApi.CloudState>>().Value!;
        state.CurrentRegion.ShouldBe("eu-west-1");
        state.Regions.ShouldBe(["eu-west-1", "us-east-1"]);

        var home = DashboardApi.GetState(registry, AccountId, null)
            .ShouldBeOfType<JsonHttpResult<DashboardApi.CloudState>>().Value!;
        home.Regions.ShouldBe(["us-east-1"]);
    }

    [Test]
    public void GetIamAudit_AnswersAnAccountsEntriesAndClearIamAuditForgetsThem()
    {
        const string other = "111122223333";
        var registry = new CloudRegistry(AccountId, "us-east-1", new Uri("http://localhost:4566"));
        registry.GetOrCreate(other).Refuses("test", null, null, "because the cloud issued no such access key").ShouldBeFalse();

        IReadOnlyList<IamAuditEntry> Audit(string? account) => DashboardApi.GetIamAudit(registry, account)
            .ShouldBeOfType<JsonHttpResult<IReadOnlyList<IamAuditEntry>>>().Value!;

        Audit(null).ShouldBeEmpty();
        Audit(other).ShouldHaveSingleItem().Principal.ShouldBe("test");
        DashboardApi.ClearIamAudit(registry, other).ShouldBeOfType<NoContent>();
        Audit(other).ShouldBeEmpty();
    }

    [Test]
    public void GetState_ShowsWhoCalledAndWhatIamMadeOfIt()
    {
        var registry = new CloudRegistry(AccountId, "us-east-1", new Uri("http://localhost:4566"));
        var cloud = registry.DefaultCloud;
        var call = ApiCall.Begin(cloud).ShouldNotBeNull();
        call.Principal = "arn:aws:iam::000000000000:user/alice";
        call.Needs("sqs:ListQueues", "*");
        cloud.Refuses(call.Principal, "sqs:ListQueues", "*", "because of a test", call).ShouldBeFalse();
        call.Complete("sqs", "ListQueues", failure: null);

        var state = DashboardApi.GetState(registry, AccountId, null)
            .ShouldBeOfType<JsonHttpResult<DashboardApi.CloudState>>().Value!;

        var operation = state.RecentOperations.ShouldNotBeNull().ShouldHaveSingleItem();
        operation.Principal.ShouldBe(call.Principal);
        operation.Success.ShouldBeTrue();
        operation.Authorization.ShouldBe(ApiAuthorization.WouldBeRefused);
        operation.AuthorizationReason.ShouldBe("because of a test");
        state.IamEnforcement.ShouldBe(IamEnforcement.Audit);
        state.IamAuditCount.ShouldBe(1);
        state.IamAudit.ShouldHaveSingleItem().Action.ShouldBe("sqs:ListQueues");
    }

    [Test]
    public void ACloudKeepsOnlyItsLatestOperations()
    {
        var cloud = new CloudRegistry(AccountId, "us-east-1", new Uri("http://localhost:4566")).DefaultCloud;
        for (var i = 0; i <= CloudRegistry.MaxOperations; i++)
        {
            ApiCall.Begin(cloud).ShouldNotBeNull().Complete("sqs", $"Operation{i}", failure: null);
        }

        cloud.UsageTracker.Operations.Count.ShouldBe(CloudRegistry.MaxOperations);
        cloud.UsageTracker.Operations[0].Action.ShouldBe("Operation1");
    }

    private static (CloudRegistry Registry, InternalSqsClient Sqs, string QueueUrl) CreateFifoQueue(string queueName)
    {
        var registry = new CloudRegistry(AccountId, "us-east-1", new Uri("http://localhost:4566"));
        var sqs = new InternalSqsClient(registry.DefaultCloud);
        var queueUrl = sqs.CreateQueue(new CreateQueueRequest
        {
            QueueName = queueName,
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" }
        }).QueueUrl!;
        return (registry, sqs, queueUrl);
    }

    [Test]
    public async Task DeleteMessage_OfAnInFlightFifoMessage_UnlocksItsMessageGroup()
    {
        var (registry, sqs, queueUrl) = CreateFifoQueue("dashboard-fifo.fifo");
        foreach (var body in new[] { "first", "second" })
        {
            sqs.SendMessage(new SendMessageRequest { QueueUrl = queueUrl, MessageBody = body, MessageGroupId = "g" });
        }

        var first = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl })).Messages!.ShouldHaveSingleItem();
        first.Body.ShouldBe("first");

        DashboardApi.DeleteMessage(registry, AccountId, null, "dashboard-fifo.fifo", first.MessageId!)
            .ShouldBeOfType<NoContent>();

        // The group's in-flight message is gone, so the group delivers its next one.
        var next = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl });
        next.Messages!.ShouldHaveSingleItem().Body.ShouldBe("second");
    }

    [Test]
    public async Task DeleteMessage_OfAnInFlightMessage_RetiresItsReceiptHandle()
    {
        var (registry, sqs, queueUrl) = CreateQueue("dashboard-handle-queue");
        Send(sqs, queueUrl, "first");
        var received = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl })).Messages!.ShouldHaveSingleItem();

        DashboardApi.DeleteMessage(registry, AccountId, null, "dashboard-handle-queue", received.MessageId!)
            .ShouldBeOfType<NoContent>();

        // As after DeleteMessage: the handle's message no longer exists, so its visibility cannot change.
        var error = Should.Throw<InternalInvalidParameterValueException>(() => sqs.ChangeMessageVisibility(
            new ChangeMessageVisibilityRequest { QueueUrl = queueUrl, ReceiptHandle = received.ReceiptHandle, VisibilityTimeout = 10 }));
        error.Message.ShouldContain("Message does not exist or is not available for visibility timeout change.");
    }

    [Test]
    public void GetState_CountsTheMessagesWaitingInFifoGroups()
    {
        var (registry, sqs, queueUrl) = CreateFifoQueue("dashboard-count.fifo");
        sqs.SendMessage(new SendMessageRequest { QueueUrl = queueUrl, MessageBody = "a", MessageGroupId = "g1" });
        sqs.SendMessage(new SendMessageRequest { QueueUrl = queueUrl, MessageBody = "b", MessageGroupId = "g2" });

        var state = DashboardApi.GetState(registry, AccountId, null)
            .ShouldBeOfType<JsonHttpResult<DashboardApi.CloudState>>().Value!;
        state.Queues.ShouldHaveSingleItem().MessagesAvailable.ShouldBe(2);
    }
}
