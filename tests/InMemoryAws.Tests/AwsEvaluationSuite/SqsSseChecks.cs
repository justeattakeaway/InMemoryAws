using Amazon.SQS;
using Amazon.SQS.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>The <c>_sse</c> and <c>_poll</c> helpers of the checks on how a queue is encrypted.</summary>
internal static class SqsSseChecks
{
    private static readonly string[] Keys = ["SqsManagedSseEnabled", "KmsMasterKeyId", "KmsDataKeyReusePeriodSeconds"];

    /// <summary>The queue's encryption attributes, of those it has.</summary>
    public static async Task<Dictionary<string, string>> Sse(AmazonSQSClient sqs, string url)
    {
        var attributes = (await sqs.GetQueueAttributesAsync(url, ["All"])).Attributes;
        return Keys.Where(attributes.ContainsKey).ToDictionary(key => key, key => attributes[key]);
    }

    public static bool Same(Dictionary<string, string> got, Dictionary<string, string> want) =>
        got.Count == want.Count && want.All(pair => got.GetValueOrDefault(pair.Key) == pair.Value);

    /// <summary>The first messages to arrive within 30 seconds.</summary>
    public static async Task<List<Message>> Poll(AmazonSQSClient sqs, string url, int maxMessages)
    {
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(30))
        {
            var messages = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = maxMessages,
                WaitTimeSeconds = 2,
            })).Messages ?? [];
            if (messages.Count > 0)
            {
                return messages;
            }
        }

        return [];
    }
}
