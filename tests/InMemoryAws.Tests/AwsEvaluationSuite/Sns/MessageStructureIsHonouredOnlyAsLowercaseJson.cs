// Translated from behavioral/sns/check_message_structure_is_honoured_only_as_lowercase_json.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.message-structure-is-honoured-only-as-lowercase-json</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageStructureIsHonouredOnlyAsLowercaseJson
{
    private const string Body = """{"default": "fallback-text", "sqs": "queue-text"}""";

    private static readonly string[] Structures = ["json", "JSON", "xml"];

    /// <summary>
    /// Only MessageStructure "json" selects a per-protocol body; "JSON" and "xml" deliver the
    /// Message text as sent. "json" and "JSON" both refuse a body that is not JSON; "xml" does not.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_Publish.html
    /// </summary>
    [Test]
    [DisplayName("sns.message-structure-is-honoured-only-as-lowercase-json")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = FidelityContext.UniqueName("sim2real-msgstruct-");
        var topicArn = await CreateTopicNamed(ctx, topic);
        Ensure(IsArnOf(ctx, "sns", topic, topicArn),
            $"CreateTopic must return the ARN of topic {Py.Repr(topic)} in this region and account, got {Py.Repr(topicArn)}");
        var (url, queueArn) = await QueueMustBeNamed(ctx, "sim2real-msgstruct-q-", topicArn);
        var subArn = await Subscribe(ctx, topicArn, queueArn);
        Ensure(FullMatch($"{Regex.Escape(topicArn)}:{UuidPattern}", subArn),
            $"Subscribe must return the topic ARN followed by a subscription UUID, got {Py.Repr(subArn)}");

        Task<PublishResponse> Publish(string message, string structure) =>
            sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = message, MessageStructure = structure });

        var sent = new Dictionary<string, string>();
        foreach (var structure in Structures)
        {
            sent[structure] = (await Publish(Body, structure)).MessageId;
            Ensure(FullMatch(UuidPattern, sent[structure]),
                $"Publish with MessageStructure {Py.Repr(structure)} must return a UUID MessageId, got {Py.Repr(sent[structure])}");
        }

        Ensure(sent.Values.Distinct().Count() == 3, $"each of the three publishes must return its own MessageId, got {Py.Repr(sent)}");

        var budget = Math.Min(120.0, ctx.TimeLeftSeconds / 2);
        var delivered = await BodiesByMessageId(ctx, url, sent.Values.ToHashSet(), budget);
        var got = delivered[sent["json"]];
        Ensure(got.SetEquals(["queue-text"]),
            $"MessageStructure 'json' must deliver the sqs key's value 'queue-text' to an SQS subscriber, got {Py.Repr(got)}");
        foreach (var structure in Structures.Where(s => s != "json"))
        {
            got = delivered[sent[structure]];
            Ensure(got.SetEquals([Body]),
                $"MessageStructure {Py.Repr(structure)} must deliver the Message text unchanged ({Py.Repr(Body)}), got {Py.Repr(got)}");
        }

        const string plain = "not a json document";
        foreach (var structure in Structures.Where(s => s != "xml"))
        {
            var refusal = await Refusal(() => Publish(plain, structure), PublishRepr);
            Ensure(refusal == ("InvalidParameter", "Invalid parameter: Message Structure - JSON message body failed to parse"),
                $"MessageStructure {Py.Repr(structure)} with a non-JSON body must be refused as " +
                $"InvalidParameter with the parse message, got {Py.Repr(refusal)}");
        }

        var accepted = (await Publish(plain, "xml")).MessageId;
        Ensure(FullMatch(UuidPattern, accepted) && !sent.ContainsValue(accepted),
            $"the accepted 'xml' publish must return a new UUID MessageId, got {Py.Repr(accepted)}");
        got = (await BodiesByMessageId(ctx, url, [accepted], budget))[accepted];
        Ensure(got.SetEquals([plain]),
            $"MessageStructure 'xml' with a non-JSON body must be accepted and delivered as {Py.Repr(plain)}, got {Py.Repr(got)}");
    }

    /// <summary>MessageId to the set of delivered Message values, read until every wanted id has arrived.</summary>
    private static async Task<Dictionary<string, HashSet<string>>> BodiesByMessageId(
        FidelityContext ctx, string url, HashSet<string> wanted, double budgetS)
    {
        var seen = new Dictionary<string, HashSet<string>>();
        var clock = FidelityTime.StartNew();
        while (!wanted.IsSubsetOf(seen.Keys))
        {
            if (Past(clock, budgetS))
            {
                throw Fail($"expected {wanted.Count} notifications within {Seconds(budgetS)}s, {wanted.Count(seen.ContainsKey)} arrived");
            }

            foreach (var envelope in await Envelopes(ctx, url))
            {
                var id = (string)envelope["MessageId"]!;
                if (!seen.TryGetValue(id, out var messages))
                {
                    seen[id] = messages = [];
                }

                messages.Add((string)envelope["Message"]!);
            }
        }

        return seen;
    }
}
