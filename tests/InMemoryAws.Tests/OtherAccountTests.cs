using System.Net;
using Amazon.Runtime;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using Shouldly;

namespace InMemoryAws.Tests;

/// <summary>
/// A cloud is one account. A request that names another account's queue or topic is refused, even when the cloud has
/// one of the same name, which such a request must never reach.
/// </summary>
public sealed class OtherAccountTests
{
    private const string Other = "333333333333";

    public static IEnumerable<Func<(string Operation, Func<AmazonSimpleNotificationServiceClient, string, Task> Call)>> TopicOperations() =>
    [
        () => ("Publish", (sns, arn) => sns.PublishAsync(arn, "hi")),
        () => ("Publish to a target", (sns, arn) => sns.PublishAsync(new PublishRequest { TargetArn = arn, Message = "hi" })),
        () => ("PublishBatch", (sns, arn) => sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = arn,
            PublishBatchRequestEntries = [new PublishBatchRequestEntry { Id = "1", Message = "hi" }],
        })),
        () => ("Subscribe", (sns, arn) => sns.SubscribeAsync(arn, "sqs", "arn:aws:sqs:us-east-1:000000000000:q")),
        () => ("GetTopicAttributes", (sns, arn) => sns.GetTopicAttributesAsync(arn)),
        () => ("SetTopicAttributes", (sns, arn) => sns.SetTopicAttributesAsync(arn, "DisplayName", "changed")),
        () => ("ListSubscriptionsByTopic", (sns, arn) => sns.ListSubscriptionsByTopicAsync(arn)),
        () => ("ConfirmSubscription", (sns, arn) => sns.ConfirmSubscriptionAsync(arn, "token")),
        () => ("TagResource", (sns, arn) => sns.TagResourceAsync(new() { ResourceArn = arn, Tags = [new() { Key = "k", Value = "v" }] })),
        () => ("ListTagsForResource", (sns, arn) => sns.ListTagsForResourceAsync(new() { ResourceArn = arn })),
        () => ("Unsubscribe", (sns, arn) => sns.UnsubscribeAsync($"{arn}:3c6d6b4a-0d0e-4d1a-9d3c-1b2a3c4d5e6f")),
        () => ("DeleteTopic", (sns, arn) => sns.DeleteTopicAsync(arn)),
    ];

    [Test]
    [MethodDataSource(nameof(TopicOperations))]
    public async Task ATopicArnOfAnotherAccountIsRefused(string operation, Func<AmazonSimpleNotificationServiceClient, string, Task> call)
    {
        var cloud = new InMemoryAwsCloud();
        using var sns = cloud.CreateSnsClient();
        var arn = (await sns.CreateTopicAsync("orders")).TopicArn;

        var refusal = await Should.ThrowAsync<AmazonServiceException>(() => call(sns, InAccount(cloud, arn, Other)), operation);

        refusal.ErrorCode.ShouldBe("InvalidClientTokenId");
        refusal.Message.ShouldBe("No account found for the given parameters");
        refusal.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await sns.ListTopicsAsync()).Topics.Select(topic => topic.TopicArn).ShouldBe([arn]);
    }

    [Test]
    public async Task ATopicArnWithoutAnAccountNamesNoTopic()
    {
        var cloud = new InMemoryAwsCloud();
        using var sns = cloud.CreateSnsClient();
        var arn = (await sns.CreateTopicAsync("orders")).TopicArn;
        var accountless = InAccount(cloud, arn, string.Empty);

        await Should.ThrowAsync<Amazon.SimpleNotificationService.Model.NotFoundException>(() => sns.PublishAsync(accountless, "hi"));
        await sns.DeleteTopicAsync(accountless);

        (await sns.ListTopicsAsync()).Topics.Select(topic => topic.TopicArn).ShouldBe([arn]);
    }

    [Test]
    public async Task ATopicArnOfAnotherRegionAndAccountIsRefusedForItsRegion()
    {
        var cloud = new InMemoryAwsCloud();
        using var sns = cloud.CreateSnsClient();

        var refusal = await Should.ThrowAsync<InvalidParameterException>(() => sns.PublishAsync($"arn:aws:sns:eu-west-1:{Other}:orders", "hi"));

        refusal.Message.ShouldBe("Invalid parameter: TopicArn");
    }

    [Test]
    [Arguments("https://sqs.us-east-1.amazonaws.com/333333333333/orders", "https://sqs.us-east-1.amazonaws.com/")]
    [Arguments("http://localhost:4566/333333333333/orders", "http://localhost:4566/")]
    [Arguments("https://sqs.us-east-1.amazonaws.com/queue-owner/orders", "https://sqs.us-east-1.amazonaws.com/")]
    [Arguments("/333333333333/orders", "https://sqs.us-east-1.amazonaws.com/")]
    public async Task AQueueUrlOfAnotherAccountIsRefused(string queue, string address)
    {
        using var sqs = new InMemoryAwsCloud().CreateSqsClient();
        var own = (await sqs.CreateQueueAsync("orders")).QueueUrl;

        foreach (var call in new Func<Task>[]
                 {
                     () => sqs.SendMessageAsync(queue, "hi"),
                     () => sqs.GetQueueAttributesAsync(queue, ["All"]),
                     () => sqs.DeleteQueueAsync(queue),
                 })
        {
            var refusal = await Should.ThrowAsync<AmazonSQSException>(call);
            refusal.ErrorCode.ShouldBe("InvalidAddress");
            refusal.Message.ShouldBe($"The address {address} is not valid for this endpoint.");
            refusal.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        (await sqs.GetQueueAttributesAsync(own, ["ApproximateNumberOfMessages"])).ApproximateNumberOfMessages.ShouldBe(0);
    }

    [Test]
    [Arguments("https://sqs.us-east-1.amazonaws.com/000000000000/orders")]
    [Arguments("https://sqs.us-east-1.amazonaws.com/000000000000/orders/")]
    [Arguments("https://queue.amazonaws.com/000000000000/orders")]
    [Arguments("http://localhost:4566/000000000000/orders")]
    [Arguments("http://localhost:4566/queue/us-east-1/000000000000/orders")]
    [Arguments("http://localhost:4566/orders")]
    [Arguments("/000000000000/orders")]
    [Arguments("000000000000/orders")]
    [Arguments("orders")]
    public async Task AQueueUrlOfTheCloudsAccountFindsTheQueueWhateverItsHost(string queue)
    {
        using var sqs = new InMemoryAwsCloud().CreateSqsClient();
        await sqs.CreateQueueAsync("orders");

        await sqs.SendMessageAsync(queue, "hi");
    }

    [Test]
    [Arguments("https://sqs.us-east-1.amazonaws.com/000000000000/orders/extra")]
    [Arguments("https://sqs.us-east-1.amazonaws.com/000000000000")]
    [Arguments("https://sqs.us-east-1.amazonaws.com")]
    public async Task AQueueUrlOfTheCloudsAccountThatNamesNoQueueFindsNone(string queue)
    {
        using var sqs = new InMemoryAwsCloud().CreateSqsClient();
        await sqs.CreateQueueAsync("orders");

        await Should.ThrowAsync<QueueDoesNotExistException>(() => sqs.SendMessageAsync(queue, "hi"));
    }

    [Test]
    public async Task GetQueueUrlFindsOnlyTheQueuesOfTheOwnerItNames()
    {
        var cloud = new InMemoryAwsCloud();
        using var sqs = cloud.CreateSqsClient();
        var own = (await sqs.CreateQueueAsync("orders")).QueueUrl;

        (await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = "orders", QueueOwnerAWSAccountId = cloud.CurrentAccountId })).QueueUrl.ShouldBe(own);
        await Should.ThrowAsync<QueueDoesNotExistException>(() =>
            sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = "orders", QueueOwnerAWSAccountId = Other }));
    }

    private static string InAccount(InMemoryAwsCloud cloud, string arn, string account) =>
        arn.Replace($":{cloud.CurrentAccountId}:", $":{account}:", StringComparison.Ordinal);
}
