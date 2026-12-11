// Translated from behavioral/sqs/check_number_attribute_outside_its_magnitude_range_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.number-attribute-outside-its-magnitude-range-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NumberAttributeOutsideItsMagnitudeRangeRejected
{
    private const string Check = "number-attribute-outside-its-magnitude-range-rejected";

    // Each refused magnitude sits one step past a legal neighbour that is sent alongside it.
    private static readonly string[] Inside = ["9.9E125", "-9.9E125", "1E-128", "-1E-128"];
    private static readonly string[] Outside = ["1E126", "-1E126", "1E-129", "-1E-129"];
    private const string Attr = "amount";

    // format(Decimal(value), "f"): the value written out in positional notation, as a stored Number reads back.
    private static readonly Dictionary<string, string> Plain = new()
    {
        ["9.9E125"] = "99" + new string('0', 124),
        ["-9.9E125"] = "-99" + new string('0', 124),
        ["1E-128"] = "0." + new string('0', 127) + "1",
        ["-1E-128"] = "-0." + new string('0', 127) + "1",
    };

    /// <summary>
    /// A Number attribute's magnitude must lie in [10^-128, 10^126): 10^126 and 10^-129 of either
    /// sign are refused with their exact message and enqueue nothing, while the nearest legal values
    /// are accepted and read back in positional notation.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-message-metadata.html
    /// </summary>
    [Test]
    [DisplayName("sqs.number-attribute-outside-its-magnitude-range-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-numrange-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        Task<SendMessageResponse> Send(string value) => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url,
            MessageBody = $"value {value}",
            MessageAttributes = new() { [Attr] = new MessageAttributeValue { DataType = "Number", StringValue = value } },
        });

        foreach (var value in Inside)
        {
            var sent = await Send(value);
            Ensure(!string.IsNullOrEmpty(sent.MessageId), $"legal Number '{value}' was not accepted: {sent}");
        }

        foreach (var value in Outside)
        {
            var got = await Refusal(() => Send(value));
            var want = ("InvalidParameterValue",
                $"Message (user) attribute '{Attr}' number value [{value}] must be between " +
                "10^-128 and 10^126.");
            Ensure(got == want, $"Number '{value}' answered {got}, expected {want}");
        }

        var stored = await Drain(sqs, url, Inside.Length);
        var expected = Inside.ToDictionary(v => $"value {v}", v => Plain[v]);
        Ensure(stored.Count == expected.Count && expected.All(p => stored.TryGetValue(p.Key, out var v) && v == p.Value),
            $"the queue held {Show(stored.Keys)} with values {Show(stored)}; expected exactly the legal " +
            $"values {Show(expected)} and none of the refused ones");
    }

    private static string Show(IEnumerable<string> keys) => "[" + string.Join(", ", keys.Order(StringComparer.Ordinal).Select(k => $"'{k}'")) + "]";

    private static string Show(Dictionary<string, string> values) =>
        "{" + string.Join(", ", values.Select(p => $"'{p.Key}': '{p.Value}'")) + "}";

    /// <summary>(code, message) of the error fn raises; a success raises, quoting the response.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"expected SendMessage to be refused, but it was accepted: {result}");
    }

    /// <summary>Body -> stored Number value for every message received, deleting each as it is read.</summary>
    private static async Task<Dictionary<string, string>> Drain(AmazonSQSClient sqs, string url, int want)
    {
        Dictionary<string, string> seen = [];
        for (var i = 0; i < 15; i++)
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageAttributeNames = ["All"],
            })).Messages ?? [];
            foreach (var msg in batch)
            {
                seen[msg.Body] = msg.MessageAttributes[Attr].StringValue;
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }

            if (seen.Count >= want && batch.Count == 0)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"received {Show(seen.Keys)} before the drain budget ran out");
    }
}
