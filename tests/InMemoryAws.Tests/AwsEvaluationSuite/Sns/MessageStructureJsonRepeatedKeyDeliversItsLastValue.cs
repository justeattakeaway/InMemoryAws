// Translated from behavioral/sns/check_message_structure_json_repeated_key_delivers_its_last_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.message-structure-json-repeated-key-delivers-its-last-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageStructureJsonRepeatedKeyDeliversItsLastValue
{
    private const string Label = "sns-structure-repeated-key";

    /// <summary>
    /// With MessageStructure=json a body naming the "sqs" or "default" key twice is accepted, and the
    /// SQS subscriber receives that key's last value, never the earlier one or both.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_Publish.html
    /// </summary>
    [Test]
    [DisplayName("sns.message-structure-json-repeated-key-delivers-its-last-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var tname = FidelityContext.UniqueName("sim2real-behav-sns-rkt-");
        var topic = await CreateTopicNamed(ctx, tname, Label);
        Ensure(IsArnOf(ctx, "sns", tname, topic),
            $"CreateTopic should return the ARN of topic {Py.Repr(tname)} in this account and Region, got {Py.Repr(topic)}");
        var (url, queueArn) = await QueueShouldBeNamed(ctx, "sim2real-behav-sns-rkq-", Label, topic);
        var sub = await Subscribe(ctx, topic, queueArn);
        Ensure(FullMatch($"{Regex.Escape(topic)}:[^:]+", sub),
            $"the subscription ARN should be the topic ARN followed by ':' and an id, got {Py.Repr(sub)}");

        var mark = FidelityContext.UniqueName("sim2real-behav-sns-rk-msg-");
        var bodies = new Dictionary<string, string>
        {
            // "sqs" given twice beside a default: the second sqs value is the one delivered.
            [$"{mark}-sqs-second"] =
                $$"""{"default": "{{mark}}-default-a", "sqs": "{{mark}}-sqs-first", "sqs": "{{mark}}-sqs-second"}""",

            // No sqs key, "default" given twice: the second default is the one delivered.
            [$"{mark}-default-second"] =
                $$"""{"default": "{{mark}}-default-first", "default": "{{mark}}-default-second"}""",
        };
        foreach (var body in bodies.Values)
        {
            var resp = await sns.PublishAsync(new PublishRequest { TopicArn = topic, MessageStructure = "json", Message = body });
            Ensure(FullMatch(UuidPattern, resp.MessageId),
                $"a structured body repeating a key should be accepted with a UUID MessageId, got {PublishRepr(resp)}");
        }

        var want = bodies.Keys.ToHashSet();
        var seen = new HashSet<string>();
        var budget = Within(ctx, 5.0, 90.0, 60.0);
        var start = FidelityTime.StartNew();
        while (!want.IsSubsetOf(seen))
        {
            Ensure(start.Elapsed.TotalSeconds < budget,
                $"after {Seconds(budget)}s the queue still lacks {Py.Repr(SortedSet(want.Except(seen)))}; saw {Py.Repr(SortedSet(seen))}");
            seen.UnionWith(await EnvelopeMessages(ctx, url, waitSeconds: 1));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Keep reading past the measured delivery time so an earlier value delivered as well is seen.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            seen.UnionWith(await EnvelopeMessages(ctx, url, waitSeconds: 1));
        }

        Ensure(seen.SetEquals(want),
            $"each publish should deliver only the repeated key's last value; extra {Py.Repr(SortedSet(seen.Except(want)))}");
    }
}
