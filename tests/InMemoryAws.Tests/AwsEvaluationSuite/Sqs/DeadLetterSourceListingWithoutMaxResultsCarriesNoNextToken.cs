// Translated from behavioral/sqs/check_dead_letter_source_listing_without_max_results_carries_no_next_token.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.dead-letter-source-listing-without-max-results-carries-no-next-token</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeadLetterSourceListingWithoutMaxResultsCarriesNoNextToken
{
    private const string Check = "dead-letter-source-listing-without-max-results-carries-no-next-token";
    private const int Sources = 3;

    /// <summary>
    /// Listing a dead-letter queue's sources without MaxResults returns every source and no NextToken;
    /// the same listing with MaxResults below the source count pages with a NextToken.
    /// </summary>
    [Test]
    [DisplayName("sqs.dead-letter-source-listing-without-max-results-carries-no-next-token")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-dlqsrc-");
        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = $"{stem}-dlq", Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(dlqUrl));
        var dlqArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = dlqUrl, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var redrive = JsonSerializer.Serialize(new Dictionary<string, object> { ["deadLetterTargetArn"] = dlqArn, ["maxReceiveCount"] = "3" });

        HashSet<string> expected = [];
        for (var i = 0; i < Sources; i++)
        {
            var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
            {
                QueueName = $"{stem}-src{i}", Attributes = new() { ["RedrivePolicy"] = redrive }, Tags = new() { ["sim2real"] = Check },
            })).QueueUrl;
            ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
            expected.Add(url);
        }

        // The source index is eventually consistent after the redrive policies are set.
        var deadline = FidelityTime.StartNew();
        var budget = TimeSpan.FromSeconds(Math.Min(120.0, Math.Max(10.0, ctx.TimeLeftSeconds - 60)));
        ListDeadLetterSourceQueuesResponse unpaged;
        HashSet<string> listed;
        while (true)
        {
            unpaged = await sqs.ListDeadLetterSourceQueuesAsync(new ListDeadLetterSourceQueuesRequest { QueueUrl = dlqUrl });
            listed = [.. unpaged.QueueUrls ?? []];
            if (listed.SetEquals(expected) || deadline.Elapsed > budget)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(listed.SetEquals(expected),
            $"the unpaged listing named {listed.Count} sources ({listed.Intersect(expected).Count()} of ours), " +
            $"expected exactly the {Sources} created");
        Ensure((unpaged.QueueUrls ?? []).Count == Sources,
            $"the unpaged listing repeated a source: {(unpaged.QueueUrls ?? []).Count} URLs for {Sources} queues");
        Ensure(unpaged.NextToken is null,
            $"a listing without MaxResults carried NextToken '{unpaged.NextToken}'");

        var first = await sqs.ListDeadLetterSourceQueuesAsync(new ListDeadLetterSourceQueuesRequest { QueueUrl = dlqUrl, MaxResults = Sources - 1 });
        Ensure(first.QueueUrls.Count == Sources - 1,
            $"MaxResults={Sources - 1} returned {first.QueueUrls.Count} URLs");
        Ensure(!string.IsNullOrEmpty(first.NextToken),
            $"MaxResults={Sources - 1} over {Sources} sources carried no NextToken: {string.Join(", ", first.QueueUrls)}");
        var rest = await sqs.ListDeadLetterSourceQueuesAsync(new ListDeadLetterSourceQueuesRequest
        {
            QueueUrl = dlqUrl, MaxResults = Sources - 1, NextToken = first.NextToken,
        });
        Ensure(rest.NextToken is null,
            $"the final page carried NextToken '{rest.NextToken}'");
        var walked = first.QueueUrls.Concat(rest.QueueUrls ?? []).ToList();
        Ensure(walked.Count == Sources && walked.ToHashSet().SetEquals(expected),
            $"the two pages named {walked.Count} URLs ({walked.ToHashSet().Intersect(expected).Count()} of ours), " +
            $"expected each of the {Sources} sources once");
    }
}
