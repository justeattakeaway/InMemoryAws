using Amazon.SQS;
using Amazon.SQS.Model;
using Shouldly;

namespace InMemoryAws.Tests.SdkClient;

/// <summary>What a queue's encryption attributes read after they are set, where the evaluation suite's checks don't say.</summary>
public sealed class SqsQueueEncryptionTests
{
    private const string Key = "alias/aws/sqs";

    [Test]
    public async Task ClearingTheKeyOfAQueueWithoutOne_ChangesNothing()
    {
        using var sqs = new InMemoryAwsCloud().CreateSqsClient();
        var url = (await sqs.CreateQueueAsync("plain")).QueueUrl;

        await sqs.SetQueueAttributesAsync(url, new() { ["KmsMasterKeyId"] = "" });

        (await Encryption(sqs, url)).ShouldBe(["SqsManagedSseEnabled=true"]);
    }

    [Test]
    public async Task CreatingAQueueWithAnEmptyKey_IsCreatingItWithoutOne()
    {
        using var sqs = new InMemoryAwsCloud().CreateSqsClient();
        var request = new CreateQueueRequest { QueueName = "empty", Attributes = new() { ["KmsMasterKeyId"] = "" } };

        var url = (await sqs.CreateQueueAsync(request)).QueueUrl;

        (await Encryption(sqs, url)).ShouldBe(["SqsManagedSseEnabled=true"]);
        (await sqs.CreateQueueAsync(request)).QueueUrl.ShouldBe(url);
    }

    [Test]
    public async Task ClearingTheKey_DropsAReusePeriodThatWasSet()
    {
        using var sqs = new InMemoryAwsCloud().CreateSqsClient();
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = "period",
            Attributes = new() { ["KmsMasterKeyId"] = Key, ["KmsDataKeyReusePeriodSeconds"] = "120" },
        })).QueueUrl;
        (await Encryption(sqs, url)).ShouldBe([$"KmsDataKeyReusePeriodSeconds=120", $"KmsMasterKeyId={Key}", "SqsManagedSseEnabled=false"]);

        await sqs.SetQueueAttributesAsync(url, new() { ["KmsMasterKeyId"] = "" });

        (await Encryption(sqs, url)).ShouldBe(["SqsManagedSseEnabled=false"]);
    }

    [Test]
    public async Task ReplacingTheKeyWithSqsOwnInOneRequest_IsAllowed()
    {
        using var sqs = new InMemoryAwsCloud().CreateSqsClient();
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = "swap", Attributes = new() { ["KmsMasterKeyId"] = Key } })).QueueUrl;

        await sqs.SetQueueAttributesAsync(url, new() { ["KmsMasterKeyId"] = "", ["SqsManagedSseEnabled"] = "true" });

        (await Encryption(sqs, url)).ShouldBe(["SqsManagedSseEnabled=true"]);
    }

    private static async Task<List<string>> Encryption(AmazonSQSClient sqs, string url) =>
        (await sqs.GetQueueAttributesAsync(url, ["KmsMasterKeyId", "KmsDataKeyReusePeriodSeconds", "SqsManagedSseEnabled"])).Attributes
            .Select(pair => $"{pair.Key}={pair.Value}")
            .Order(StringComparer.Ordinal)
            .ToList();
}
