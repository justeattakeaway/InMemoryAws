// Translated from behavioral/sns__sqs/check_list_operations_treat_an_empty_next_token_as_the_first_page.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.list-operations-treat-an-empty-next-token-as-the-first-page</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListOperationsTreatAnEmptyNextTokenAsTheFirstPage
{
    private const string Check = "list-operations-treat-an-empty-next-token-as-the-first-page";

    private static readonly Regex SandboxRefusal = new(
        @"^Invalid parameter: The following parameters are null, empty or invalid: \['nextToken'\]");

    /// <summary>One page of a listing: its HTTP status, its items' keys, and its next token.</summary>
    private sealed record Page(int Status, List<string> Items, string? Token);

    /// <summary>
    /// Topic and subscription listings answer an empty NextToken with HTTP 200 and the same
    /// walk, own items included; the platform-application and opted-out listings answer it with
    /// HTTP 200; the sandbox and origination number listings refuse it, each with its own code.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.list-operations-treat-an-empty-next-token-as-the-first-page")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-xsvc-empty-token-");

        var (_, queueArn) = await NamedQueue(ctx, name, Check);

        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Tags = [new() { Key = "sim2real", Value = Check }] })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));
        EnsureTopicArn(ctx, topicArn, name);

        var subArn = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = subArn }), "NotFound"));
        EnsureSubscriptionArn(topicArn, subArn);

        await SameWalk(ctx, "ListTopics", "NextToken", async token =>
        {
            var page = await sns.ListTopicsAsync(new ListTopicsRequest { NextToken = token });
            return new Page((int)page.HttpStatusCode, (page.Topics ?? []).Select(t => t.TopicArn).ToList(), page.NextToken);
        }, own: [topicArn]);
        await SameWalk(ctx, "ListSubscriptions", "NextToken", async token =>
        {
            var page = await sns.ListSubscriptionsAsync(new ListSubscriptionsRequest { NextToken = token });
            return new Page((int)page.HttpStatusCode, (page.Subscriptions ?? []).Select(s => s.SubscriptionArn).ToList(), page.NextToken);
        }, own: [subArn]);
        var byTopic = await SameWalk(ctx, "ListSubscriptionsByTopic", "NextToken", async token =>
        {
            var page = await sns.ListSubscriptionsByTopicAsync(new ListSubscriptionsByTopicRequest { TopicArn = topicArn, NextToken = token });
            return new Page((int)page.HttpStatusCode, (page.Subscriptions ?? []).Select(s => s.SubscriptionArn).ToList(), page.NextToken);
        }, own: [subArn]);
        Ensure(byTopic.Count == 1 && byTopic.GetValueOrDefault(subArn) == 1,
            $"the topic lists {byTopic.Values.Sum()} subscription(s), expected exactly its one");
        // No own platform application or opted-out number can be created here, so these two
        // listings grade only the HTTP 200 answer to an empty token.
        await SameWalk(ctx, "ListPlatformApplications", "NextToken", async token =>
        {
            var page = await sns.ListPlatformApplicationsAsync(new ListPlatformApplicationsRequest { NextToken = token });
            return new Page((int)page.HttpStatusCode, (page.PlatformApplications ?? []).Select(a => a.PlatformApplicationArn).ToList(), page.NextToken);
        });
        await SameWalk(ctx, "ListPhoneNumbersOptedOut", "nextToken", async token =>
        {
            var page = await sns.ListPhoneNumbersOptedOutAsync(new ListPhoneNumbersOptedOutRequest { NextToken = token });
            return new Page((int)page.HttpStatusCode, page.PhoneNumbers ?? [], page.NextToken);
        });

        // The two SMS listings served by AWS End User Messaging refuse an empty token instead;
        // each answers the same call without the token. (boto3 always hands back a PhoneNumbers
        // list; the .NET SDK leaves an empty one null.)
        var sandbox = await sns.ListSMSSandboxPhoneNumbersAsync(new ListSMSSandboxPhoneNumbersRequest());
        Ensure(sandbox is not null, "no PhoneNumbers list: None");
        var (code, msg) = await Refusal(() => sns.ListSMSSandboxPhoneNumbersAsync(new ListSMSSandboxPhoneNumbersRequest { NextToken = "" }));
        Ensure(code == "InvalidParameter" && SandboxRefusal.IsMatch(msg ?? ""),
            $"ListSMSSandboxPhoneNumbers with an empty NextToken gave {Py.Repr((code, msg))}");

        var origination = await sns.ListOriginationNumbersAsync(new ListOriginationNumbersRequest());
        Ensure(origination is not null, "no PhoneNumbers list: None");
        var got = await Refusal(() => sns.ListOriginationNumbersAsync(new ListOriginationNumbersRequest { NextToken = "" }));
        Ensure(got == ("ValidationException", "Invalid parameter: NextToken"),
            $"ListOriginationNumbers with an empty NextToken gave {Py.Repr(got)}");
    }

    /// <summary>Follow every page from <paramref name="start"/> (null sends no token); return the first status and items.</summary>
    private static async Task<(int Status, Dictionary<string, int> Seen)> Walk(Func<string?, Task<Page>> call, string label, string? start)
    {
        var token = start;
        int? firstStatus = null;
        var seen = new Dictionary<string, int>();
        for (var i = 0; i < 50; i++)
        {
            var page = await call(token);
            firstStatus ??= page.Status;
            foreach (var item in page.Items)
            {
                seen[item] = seen.GetValueOrDefault(item) + 1;
            }

            if (string.IsNullOrEmpty(page.Token))
            {
                return (firstStatus.Value, seen);
            }

            token = page.Token;
        }

        throw Fail($"more than 50 pages from {label}");
    }

    /// <summary>Poll until the walk from an empty token equals the walk without one, holding <paramref name="own"/>.</summary>
    private static async Task<Dictionary<string, int>> SameWalk(
        FidelityContext ctx, string label, string tokenName, Func<string?, Task<Page>> call, HashSet<string>? own = null)
    {
        var budget = Budget(ctx, 20.0, 90.0, 30);
        var started = FidelityTime.StartNew();
        while (true)
        {
            var (status, fromEmpty) = await Walk(call, label, "");
            Ensure(status == 200, $"{label} with an empty {tokenName} answered HTTP {status}");
            var (_, fromNone) = await Walk(call, label, null);
            var same = fromEmpty.Count == fromNone.Count && fromEmpty.All(kv => fromNone.GetValueOrDefault(kv.Key) == kv.Value);
            if (same && (own is null || own.IsSubsetOf(fromNone.Keys)))
            {
                return fromNone;
            }

            if (started.Elapsed > budget)
            {
                throw Fail(
                    $"{label}: {fromEmpty.Count} item(s) from an empty {tokenName}, " +
                    $"{fromNone.Count} without one; own listed: " +
                    $"{Py.Repr(own is null || own.IsSubsetOf(fromEmpty.Keys))}/{Py.Repr(own is null || own.IsSubsetOf(fromNone.Keys))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
