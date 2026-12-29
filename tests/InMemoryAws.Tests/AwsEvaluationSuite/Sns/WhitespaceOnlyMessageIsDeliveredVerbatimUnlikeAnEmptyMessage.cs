// Translated from behavioral/sns/check_whitespace_only_message_is_delivered_verbatim_unlike_an_empty_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.whitespace-only-message-is-delivered-verbatim-unlike-an-empty-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class WhitespaceOnlyMessageIsDeliveredVerbatimUnlikeAnEmptyMessage
{
    private const string Tag = "sns-whitespace-body";

    private static readonly string[] BlankBodies = [" ", "\t", "\n", " \r\n\t "];

    /// <summary>
    /// A Message of only spaces, tabs or line breaks is not empty: Publish accepts it and a raw
    /// subscriber receives those exact characters, while an empty Message is refused.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_Publish.html
    /// </summary>
    [Test]
    [DisplayName("sns.whitespace-only-message-is-delivered-verbatim-unlike-an-empty-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-blank-", Tag);
        var (url, queueArn) = await QueueNamed(ctx, FidelityContext.UniqueName("sim2real-blank-q-"), Tag,
            gone: ["AWS.SimpleQueueService.NonExistentQueue"]);
        await AllowTopic(ctx, url, queueArn, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var got = await RefusedOr("the publish was expected to be refused but was accepted",
            () => sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = "" }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Empty message"), $"an empty Message was refused as {Py.Repr(got)}");

        // Each body is tagged by an attribute, since the bodies themselves carry no visible text.
        for (var index = 0; index < BlankBodies.Length; index++)
        {
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, Message = BlankBodies[index],
                MessageAttributes = new() { ["case"] = StringAttribute(index.ToString(CultureInfo.InvariantCulture)) },
            });
        }

        var budget = BoundedWait(ctx, floor: 20.0, cap: 120.0, reserve: 60.0);
        var started = FidelityTime.StartNew();
        var received = new Dictionary<int, string>();
        while (received.Count < BlankBodies.Length)
        {
            Ensure(started.Elapsed.TotalSeconds < budget,
                $"only cases {Py.Repr(received.Keys.Order())} of {BlankBodies.Length} blank bodies arrived");
            foreach (var msg in await ReceiveAndDelete(ctx, url, waitSeconds: 1, messageAttributeNames: ["All"]))
            {
                var @case = msg.MessageAttributes?.GetValueOrDefault("case")?.StringValue;
                Ensure(@case is not null, $"a delivered message lost its case attribute: {Py.Repr(msg.Body)}");
                received[int.Parse(@case, CultureInfo.InvariantCulture)] = msg.Body;
            }
        }

        for (var index = 0; index < BlankBodies.Length; index++)
        {
            Ensure(received[index] == BlankBodies[index],
                $"blank body {Py.Repr(BlankBodies[index])} arrived as {Py.Repr(received[index])}");
        }
    }
}
