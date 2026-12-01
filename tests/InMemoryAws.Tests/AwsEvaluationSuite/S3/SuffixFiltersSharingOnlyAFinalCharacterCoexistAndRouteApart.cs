// Translated from behavioral/s3/check_suffix_filters_sharing_only_a_final_character_coexist_and_route_apart.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.suffix-filters-sharing-only-a-final-character-coexist-and-route-apart</summary>
[Category("AwsEvaluationSuite")]
public sealed class SuffixFiltersSharingOnlyAFinalCharacterCoexistAndRouteApart
{
    private const string Check = "suffix-filters-sharing-only-a-final-character-coexist-and-route-apart";
    private const string Event = "s3:ObjectCreated:*";
    private const string OverlapMessage = "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the prefixes are overlapping for the same event type.";

    /// <summary>
    /// Suffixes '.jpg' and '.png' share only their last character, so both rules install for one
    /// event and each routes only its own keys; '.jpg' beside 'jpg' is refused as overlapping.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/notification-how-to-filtering.html
    /// </summary>
    [Test]
    [DisplayName("s3.suffix-filters-sharing-only-a-final-character-coexist-and-route-apart")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = FidelityContext.UniqueName("sim2real-sfxroute-");
        var queue = FidelityContext.UniqueName("sim2real-sfxroute-");

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new Dictionary<string, string> { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => S3Fidelity.NotificationDeleteQueue(sqs, url));
        Ensure(!string.IsNullOrEmpty(url), $"CreateQueue answered QueueUrl {Py.Repr(url)}, expected a non-empty string");
        var queueArn = await S3Fidelity.NotificationQueueArn(sqs, url);
        var arnShape = $"^arn:aws:sqs:{Regex.Escape(ctx.Region)}:{Regex.Escape(ctx.Account)}:{Regex.Escape(queue)}$";
        Ensure(
            Regex.IsMatch(queueArn, arnShape, RegexOptions.None, TimeSpan.FromSeconds(1)),
            "GetQueueAttributes answered a QueueArn that is not arn:aws:sqs:<region>:<account>:<queue> for this region, account and queue name");

        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject
                {
                    ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:s3:::{bucket}" },
                    ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account },
                },
            }),
        };
        await sqs.SetQueueAttributesAsync(url, new Dictionary<string, string> { ["Policy"] = policy.ToJsonString() });

        await S3Fidelity.PutQueueRulesOnceValidated(s3, bucket, [Rule("images-jpg", queueArn, ".jpg"), Rule("images-png", queueArn, ".png")], Math.Max(0, ctx.TimeLeftSeconds - 60));
        var stored = await S3Fidelity.StoredQueueRules(s3, bucket);
        var storedSuffixes = stored.Select(c => (c.Id, S3Fidelity.FilterRulesOf(c)[0].Value)).OrderBy(t => t.Id, StringComparer.Ordinal).ToList();
        Ensure(
            Py.Equal(storedSuffixes, new[] { ("images-jpg", ".jpg"), ("images-png", ".png") }),
            $"the stored queue rules are {Py.Repr(storedSuffixes)}, expected both suffix rules");

        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.PutQueueRules(s3, bucket, [Rule("images-jpg", queueArn, ".jpg"), Rule("bare-jpg", queueArn, "jpg")]),
            "the request was accepted");
        Ensure(got == ("InvalidArgument", OverlapMessage), $"suffixes '.jpg' and 'jpg' on one event answered {S3Fidelity.Repr(got)}");
        var kept = (await S3Fidelity.StoredQueueRules(s3, bucket)).Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(kept.SequenceEqual(["images-jpg", "images-png"]), $"the refused configuration replaced the stored rules: {Py.Repr(kept)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "notes.txt", ContentBody = "plain text" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "photo.jpg", ContentBody = "jpeg bytes" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "photo.png", ContentBody = "png bytes" });

        var want = new HashSet<(string, string)> { ("images-jpg", "photo.jpg"), ("images-png", "photo.png") };
        var seen = new List<(string, string)>();
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 90));
        while (!want.IsSubsetOf(seen))
        {
            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"the queue received {Py.Repr(seen)}, missing {Py.Repr(want.Except(seen).Order().ToList())}");
            }

            seen.AddRange(await Drain(sqs, url, bucket));
        }

        // The unmatched key's absence is held for three times the matched records' latency.
        var latency = clock.Elapsed.TotalSeconds;
        var tailEnd = clock.Elapsed.TotalSeconds + Math.Max(10.0, 3 * latency);
        while (clock.Elapsed.TotalSeconds < tailEnd)
        {
            seen.AddRange(await Drain(sqs, url, bucket));
        }

        Ensure(seen.ToHashSet().SetEquals(want), $"records routed as {Py.Repr(seen.Distinct().Order().ToList())}; expected only {Py.Repr(want.Order().ToList())}");
    }

    private static QueueConfiguration Rule(string id, string queueArn, string suffix) =>
        S3Fidelity.QueueRule(id, queueArn, [Event], ("suffix", suffix));

    /// <summary>
    /// <c>_drain(sqs, url, bucket)</c>: (configurationId, key) of every record in one receive, each proven
    /// an object-created event on <paramref name="bucket"/>.
    /// </summary>
    private static async Task<List<(string, string)>> Drain(IAmazonSQS sqs, string url, string bucket)
    {
        var output = new List<(string, string)>();
        foreach (var rec in await S3Fidelity.ReceiveEventRecords(sqs, url, 2))
        {
            var eventName = (string?)rec["eventName"] ?? string.Empty;
            Ensure(eventName.StartsWith("ObjectCreated:", StringComparison.Ordinal), $"a delivered record has eventName {Py.Repr(eventName)}, expected an ObjectCreated: event");
            var source = (string?)rec["s3"]?["bucket"]?["name"];
            Ensure(source == bucket, $"a delivered record names bucket {Py.Repr(source)}, expected {Py.Repr(bucket)}");
            output.Add(((string)rec["s3"]!["configurationId"]!, S3Fidelity.RecordKey(rec)));
        }

        return output;
    }
}
