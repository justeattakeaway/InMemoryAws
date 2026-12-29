// Translated from behavioral/sqs/check_list_queues_prefix_wildcard_or_overlong_lists_nothing_and_is_not_refused.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.list-queues-prefix-wildcard-or-overlong-lists-nothing-and-is-not-refused</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListQueuesPrefixWildcardOrOverlongListsNothingAndIsNotRefused
{
    private const string Check = "list-queues-prefix-wildcard-or-overlong-lists-nothing-and-is-not-refused";
    private const int NameMax = 80;

    /// <summary>
    /// QueueNamePrefix is a literal prefix that ListQueues never validates: '*' and '?' match no
    /// queue, and a prefix longer than any queue name lists nothing, all answered with an empty list.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ListQueues.html
    /// </summary>
    [Test]
    [DisplayName("sqs.list-queues-prefix-wildcard-or-overlong-lists-nothing-and-is-not-refused")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-lqwild-") + "-target";
        var url = await Create(ctx, sqs, name, Check);
        Ensure(FullMatch($"https://[^/]+/{ctx.Account}/{Regex.Escape(name)}", url),
            $"CreateQueue returned QueueUrl '{url}', not the account and queue name path");

        var stem = name[..^"-target".Length];
        var budget = Budget(ctx, 5.0, 60.0, 30);
        var clock = FidelityTime.StartNew();
        while (!(await Listed(sqs, stem)).Contains(url))
        {
            Ensure(clock.Elapsed.TotalSeconds < budget, $"ListQueues('{stem}') never listed the queue");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        List<string> got;
        foreach (var wild in new[] { stem + "*", stem + "-t?rget", stem + "-*" })
        {
            got = await Listed(sqs, wild);
            Ensure(got.Count == 0, $"ListQueues('{wild}') listed {got.Count} queue(s); no name holds that prefix");
        }

        var full = await Listed(sqs, name);
        Ensure(full.SequenceEqual([url]), $"the full name as prefix listed {full.Count} queue(s), expected only its own");
        var overlong = (name + new string('x', NameMax))[..(NameMax + 1)];
        got = await Listed(sqs, overlong);
        Ensure(got.Count == 0, $"an {overlong.Length}-character prefix listed {got.Count} queue(s)");
    }

    /// <summary>Every queue URL ListQueues returns for <paramref name="prefix"/>, following NextToken.</summary>
    private static async Task<List<string>> Listed(AmazonSQSClient sqs, string prefix)
    {
        List<string> urls = [];
        string? token = null;
        while (true)
        {
            var page = await sqs.ListQueuesAsync(new ListQueuesRequest
            {
                QueueNamePrefix = prefix, MaxResults = 1000, NextToken = string.IsNullOrEmpty(token) ? null : token,
            });
            urls.AddRange(page.QueueUrls ?? []);
            token = page.NextToken;
            if (string.IsNullOrEmpty(token))
            {
                return urls;
            }
        }
    }
}
