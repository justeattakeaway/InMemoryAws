// Translated from behavioral/sqs/check_list_queues_next_token_under_another_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.list-queues-next-token-under-another-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListQueuesNextTokenUnderAnotherPrefixRejected
{
    private const string Check = "list-queues-next-token-under-another-prefix-rejected";
    private const string TokenRefused =
        "Invalid NextToken value. If you are passing in NextToken, you must not change the other request parameters.";

    /// <summary>
    /// A ListQueues NextToken issued for one QueueNamePrefix is refused under another prefix, while
    /// the same token under its own prefix pages on to the queues not yet listed.
    /// </summary>
    [Test]
    [DisplayName("sqs.list-queues-next-token-under-another-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-lq-tok-");
        var paged = Enumerable.Range(0, 3).Select(i => $"{stem}-a{i}").ToList();
        var other = $"{stem}-b0";
        var urls = new Dictionary<string, string>();
        foreach (var name in paged.Append(other))
        {
            var url = await Create(ctx, sqs, name, Check);
            Ensure(url.EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal),
                $"CreateQueue answered a URL of {url.Length} characters that does not end in the queue path");
            urls[name] = url;
        }

        var want = paged.Select(n => urls[n]).ToHashSet();
        var clock = FidelityTime.StartNew();
        HashSet<string> listed;
        while (true)
        {
            listed = ((await sqs.ListQueuesAsync(new ListQueuesRequest { QueueNamePrefix = $"{stem}-a", MaxResults = 1000 })).QueueUrls ?? []).ToHashSet();
            if (want.IsSubsetOf(listed) || clock.Elapsed.TotalSeconds > 60)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(listed.SetEquals(want), $"the paged prefix listed {listed.Count} queue(s), expected its {want.Count}");

        var first = await sqs.ListQueuesAsync(new ListQueuesRequest { QueueNamePrefix = $"{stem}-a", MaxResults = 1 });
        var token = first.NextToken;
        Ensure(!string.IsNullOrEmpty(token), $"a one-queue page of three carried NextToken '{token}'");

        var got = await SqsFidelity.Refusal(() => sqs.ListQueuesAsync(new ListQueuesRequest { QueueNamePrefix = $"{stem}-b", MaxResults = 1, NextToken = token }));
        Ensure(got == ("InvalidParameterValue", TokenRefused), $"the token under another prefix was answered {got}");

        var page = first.QueueUrls ?? [];
        Ensure(page.Count == 1 && want.IsSupersetOf(page),
            $"a MaxResults=1 page listed {page.Count} queue(s), expected one of the {want.Count} under the prefix");
        var rest = (await sqs.ListQueuesAsync(new ListQueuesRequest { QueueNamePrefix = $"{stem}-a", MaxResults = 1000, NextToken = token })).QueueUrls ?? [];
        var unlisted = want.Except(page).ToHashSet();
        Ensure(rest.Count == unlisted.Count && unlisted.SetEquals(rest),
            $"the continuation listed {rest.Count} queue(s), {rest.Distinct().Intersect(page).Count()} of them from the " +
            $"first page; expected exactly the {unlisted.Count} the first page did not list");
    }
}
