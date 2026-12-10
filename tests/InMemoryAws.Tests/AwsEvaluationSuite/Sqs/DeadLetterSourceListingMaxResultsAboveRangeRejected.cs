// Translated from behavioral/sqs/check_dead_letter_source_listing_max_results_above_range_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.dead-letter-source-listing-max-results-above-range-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeadLetterSourceListingMaxResultsAboveRangeRejected
{
    private const string Check = "dead-letter-source-listing-max-results-above-range-rejected";
    private const string RangeMsg =
        "Value for parameter MaxResults is invalid. Reason: MaxResults must be an integer between 1 and 1000.";

    /// <summary>
    /// ListDeadLetterSourceQueues refuses MaxResults=1001 with InvalidParameterValue, while 1000 and 1
    /// both list the dead-letter queue's one source, and the refusal leaves the redrive wiring intact.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ListDeadLetterSourceQueues.html
    /// </summary>
    [Test]
    [DisplayName("sqs.dead-letter-source-listing-max-results-above-range-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-dlqmax-");
        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = $"{stem}-dlq", Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(dlqUrl));
        var dlqArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = dlqUrl, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var srcUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = $"{stem}-src",
            Attributes = new()
            {
                ["RedrivePolicy"] = JsonSerializer.Serialize(new Dictionary<string, object> { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = "2" }),
            },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(srcUrl));

        // The source index is eventually consistent after the redrive policy is set.
        var deadline = FidelityTime.StartNew();
        var budget = TimeSpan.FromSeconds(Math.Min(120.0, Math.Max(10.0, ctx.TimeLeftSeconds - 60)));
        ListDeadLetterSourceQueuesResponse atFloor;
        while (true)
        {
            atFloor = await sqs.ListDeadLetterSourceQueuesAsync(new ListDeadLetterSourceQueuesRequest { QueueUrl = dlqUrl, MaxResults = 1 });
            if ((atFloor.QueueUrls ?? []).SequenceEqual([srcUrl]) || deadline.Elapsed > budget)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure((atFloor.QueueUrls ?? []).SequenceEqual([srcUrl]),
            $"MaxResults=1 listed {(atFloor.QueueUrls ?? []).Count} URLs, expected the one source");
        var atCap = await sqs.ListDeadLetterSourceQueuesAsync(new ListDeadLetterSourceQueuesRequest { QueueUrl = dlqUrl, MaxResults = 1000 });
        Ensure((atCap.QueueUrls ?? []).SequenceEqual([srcUrl]),
            $"MaxResults=1000 listed {(atCap.QueueUrls ?? []).Count} URLs, expected the one source");
        Ensure(atCap.NextToken is null,
            $"MaxResults=1000 over one source carried NextToken '{atCap.NextToken}'");

        var got = await Refusal(() => sqs.ListDeadLetterSourceQueuesAsync(new ListDeadLetterSourceQueuesRequest { QueueUrl = dlqUrl, MaxResults = 1001 }));
        Ensure(got == ("InvalidParameterValue", RangeMsg),
            $"MaxResults=1001 was refused with {got}, expected InvalidParameterValue and the " +
            "range message");

        // The refusal changed nothing: the source is still listed and still redrives to this queue.
        var after = await sqs.ListDeadLetterSourceQueuesAsync(new ListDeadLetterSourceQueuesRequest { QueueUrl = dlqUrl });
        Ensure((after.QueueUrls ?? []).SequenceEqual([srcUrl]),
            $"after the refusal the listing named {(after.QueueUrls ?? []).Count} URLs, expected the one source");
        var policy = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = srcUrl, AttributeNames = ["RedrivePolicy"] })).Attributes["RedrivePolicy"];
        using var doc = JsonDocument.Parse(policy);
        Ensure(doc.RootElement.GetProperty("deadLetterTargetArn").GetString() == dlqArn,
            "the source's redrive policy no longer targets the dead-letter queue");
    }

    /// <summary>(code, message) of the error fn raises; an unexpected success raises too.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"expected the listing to be refused, but it answered {result}");
    }
}
