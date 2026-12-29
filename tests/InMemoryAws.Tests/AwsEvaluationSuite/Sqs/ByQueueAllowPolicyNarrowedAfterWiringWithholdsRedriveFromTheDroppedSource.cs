// Translated from behavioral/sqs/check_by_queue_allow_policy_narrowed_after_wiring_withholds_redrive_from_the_dropped_source.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.by-queue-allow-policy-narrowed-after-wiring-withholds-redrive-from-the-dropped-source</summary>
[Category("AwsEvaluationSuite")]
public sealed class ByQueueAllowPolicyNarrowedAfterWiringWithholdsRedriveFromTheDroppedSource
{
    private const string Check = "by-queue-allow-policy-narrowed-after-wiring-withholds-redrive-from-the-dropped-source";
    private const int PastCountReceives = 4;
    private const int AbsenceReads = 3;

    /// <summary>
    /// Narrowing a DLQ's byQueue RedriveAllowPolicy after a source is wired stops that source's
    /// over-count messages from moving, while a still-listed source keeps dead-lettering; relisting it
    /// lets the withheld message move.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-dead-letter-queues.html
    /// </summary>
    [Test]
    [DisplayName("sqs.by-queue-allow-policy-narrowed-after-wiring-withholds-redrive-from-the-dropped-source")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-rap-narrow-");
        var (dlqUrl, dlqArn) = await Make(ctx, sqs, stem + "-dl");
        var (keptUrl, keptArn) = await Make(ctx, sqs, stem + "-kept");
        var (droppedUrl, droppedArn) = await Make(ctx, sqs, stem + "-dropped");

        await Allow(sqs, dlqUrl, [keptArn, droppedArn]);
        var redrive = SqsFidelity.RedrivePolicy(dlqArn, 1);
        foreach (var url in new[] { keptUrl, droppedUrl })
        {
            await SetAttribute(sqs, url, "RedrivePolicy", redrive);
        }

        await Allow(sqs, dlqUrl, [keptArn]);
        // The narrowing can take up to 60 s to apply: a message sent before then may still move, so a
        // fresh one is sent until one stays in the dropped source past its count.
        HashSet<string> taken = [];
        HashSet<string> movedEarly = [];
        var budget = Budget(ctx, 5.0, 150, 60.0);
        var clock = FidelityTime.StartNew();
        string droppedId;
        while (true)
        {
            droppedId = await Send(sqs, droppedUrl, "from-the-dropped-source", taken);
            if (await Survives(sqs, droppedUrl, droppedId))
            {
                break;
            }

            movedEarly.Add(droppedId);
            Ensure(clock.Elapsed.TotalSeconds < budget,
                "every message from the source dropped from the DLQ's allow policy still moved to the DLQ");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var keptId = await Send(sqs, keptUrl, "from-the-listed-source", taken);
        await DrainIntoDlq(ctx, sqs, keptUrl, keptId);
        var seen = await DlqIds(ctx, sqs, dlqUrl, [keptId], extraReads: AbsenceReads);
        Ensure(!seen.Contains(droppedId), "the DLQ took the dropped source's message despite its allow policy");
        var held = await Peek(sqs, droppedUrl);
        Ensure(held.Select(m => m.MessageId).SequenceEqual([droppedId]),
            $"the dropped source returned {Bodies(held)}; its over-count message should " +
            "still be there while the DLQ no longer lists the source");

        await Allow(sqs, dlqUrl, [keptArn, droppedArn]);
        await DrainIntoDlq(ctx, sqs, droppedUrl, droppedId);
        HashSet<string> want = [keptId, droppedId, .. movedEarly];
        var final = await DlqIds(ctx, sqs, dlqUrl, want, extraReads: 1);
        Ensure(final.SetEquals(want),
            $"the DLQ holds {final.Except(want).Count()} message(s) neither source sent, beside the {want.Count} redriven");
    }

    /// <summary>A tagged queue with its delete registered; its URL and shape-checked ARN.</summary>
    private static async Task<(string Url, string Arn)> Make(FidelityContext ctx, AmazonSQSClient sqs, string name)
    {
        var url = await Create(ctx, sqs, name, Check);
        Ensure(url.TrimEnd('/').EndsWith("/" + name, StringComparison.Ordinal), $"CreateQueue answered '{url}', which does not end in '{name}'");
        var arn = await SqsFidelity.QueueArn(sqs, url);
        Ensure(FullMatch($"arn:[^:]+:sqs:{Regex.Escape(ctx.Region)}:{ctx.Account}:{Regex.Escape(name)}", arn),
            $"QueueArn '{arn}' is not arn:<partition>:sqs:{ctx.Region}:<this account>:{name}");
        return (url, arn);
    }

    /// <summary>Send <paramref name="body"/> and return its MessageId, checked as a UUID no earlier send returned.</summary>
    private static async Task<string> Send(AmazonSQSClient sqs, string url, string body, HashSet<string> taken)
    {
        var mid = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body })).MessageId;
        Ensure(FullMatch(Uuid, mid) && !taken.Contains(mid),
            $"SendMessage returned MessageId '{mid}', expected a UUID distinct from the run's earlier ones");
        taken.Add(mid);
        return mid;
    }

    /// <summary>Set the DLQ's byQueue allow policy to <paramref name="sources"/> and read it back.</summary>
    private static async Task Allow(AmazonSQSClient sqs, string dlqUrl, string[] sources)
    {
        var doc = $"{{\"redrivePermission\": \"byQueue\", \"sourceQueueArns\": [{string.Join(", ", sources.Select(s => $"\"{s}\""))}]}}";
        await SetAttribute(sqs, dlqUrl, "RedriveAllowPolicy", doc);
        var raw = (await Attributes(sqs, dlqUrl, "RedriveAllowPolicy"))["RedriveAllowPolicy"];
        using var back = JsonDocument.Parse(raw);
        Ensure(back.RootElement.GetProperty("redrivePermission").GetString() == "byQueue"
                && back.RootElement.GetProperty("sourceQueueArns").EnumerateArray().Select(a => a.GetString()).Order(StringComparer.Ordinal)
                    .SequenceEqual(sources.Order(StringComparer.Ordinal)),
            $"RedriveAllowPolicy reads back {raw}, expected byQueue over {sources.Length} source(s)");
    }

    /// <summary>One single-message long poll that leaves what it returns visible.</summary>
    private static Task<List<Message>> Peek(AmazonSQSClient sqs, string url) =>
        Receive(sqs, url, max: 1, visibility: 0, wait: 2, system: ["ApproximateReceiveCount"]);

    /// <summary>Receive <paramref name="messageId"/> past maxReceiveCount 1; false once it stops coming back (redriven).</summary>
    private static async Task<bool> Survives(AmazonSQSClient sqs, string srcUrl, string messageId)
    {
        List<int> counts = [];
        for (var i = 0; i < PastCountReceives; i++)
        {
            var got = await Peek(sqs, srcUrl);
            if (got.Count == 0)
            {
                return false;
            }

            Ensure(got[0].MessageId == messageId, $"the source returned an unexpected '{got[0].Body}'");
            counts.Add(Count(got[0]));
        }

        Ensure(counts.SequenceEqual(counts.Order()) && counts[^1] >= PastCountReceives,
            $"the dropped source's message reported receive counts {Py.Repr(counts)}, expected a rising run " +
            $"reaching at least {PastCountReceives}, well past maxReceiveCount 1");
        return true;
    }

    /// <summary>Receive the source until <paramref name="messageId"/> stops coming back, as it does once it is redriven.</summary>
    private static async Task DrainIntoDlq(FidelityContext ctx, AmazonSQSClient sqs, string srcUrl, string messageId)
    {
        var budget = Budget(ctx, 5.0, 120, 60.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await Peek(sqs, srcUrl);
            if (got.Count == 0)
            {
                return;
            }

            Ensure(got[0].MessageId == messageId, $"the source returned an unexpected '{got[0].Body}'");
            Ensure(clock.Elapsed.TotalSeconds < budget,
                $"'{got[0].Body}' was still delivered from its source well past maxReceiveCount 1");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Peek the DLQ until every id in <paramref name="want"/> has shown, then <paramref name="extraReads"/> more; every id seen.</summary>
    private static async Task<HashSet<string>> DlqIds(FidelityContext ctx, AmazonSQSClient sqs, string dlqUrl, HashSet<string> want, int extraReads = 0)
    {
        HashSet<string> seen = [];
        var budget = Budget(ctx, 5.0, 60, 60.0);
        var clock = FidelityTime.StartNew();
        while (!want.IsSubsetOf(seen))
        {
            seen.UnionWith(await DlqRead(sqs, dlqUrl));
            Ensure(want.IsSubsetOf(seen) || clock.Elapsed.TotalSeconds < budget,
                $"the DLQ showed {want.Intersect(seen).Count()} of the {want.Count} redriven message(s)");
        }

        for (var i = 0; i < extraReads; i++)
        {
            seen.UnionWith(await DlqRead(sqs, dlqUrl));
        }

        return seen;
    }

    /// <summary>One long poll of the DLQ that leaves what it returns visible; the MessageIds returned.</summary>
    private static async Task<HashSet<string>> DlqRead(AmazonSQSClient sqs, string dlqUrl) =>
        (await Receive(sqs, dlqUrl, max: 10, visibility: 0, wait: 2)).Select(m => m.MessageId).ToHashSet();
}
