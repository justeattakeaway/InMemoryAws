// Translated from behavioral/sns/check_create_topic_with_a_delivery_policy_over_3600_seconds_of_retries_rejected_and_creates_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.create-topic-with-a-delivery-policy-over-3600-seconds-of-retries-rejected-and-creates-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTopicWithADeliveryPolicyOver3600SecondsOfRetriesRejectedAndCreatesNothing
{
    private const string Check = "create-topic-with-a-delivery-policy-over-3600-seconds-of-retries-rejected-and-creates-nothing";

    /// <summary>
    /// CreateTopic carrying an HTTP retry policy of more than 3600 s of retries is refused and
    /// creates no topic; the same name with exactly 3600 s creates the topic holding that policy.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-message-delivery-retries.html
    /// </summary>
    [Test]
    [DisplayName("sns.create-topic-with-a-delivery-policy-over-3600-seconds-of-retries-rejected-and-creates-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-behav-sns-createdp-");
        var arn = $"arn:aws:sns:{ctx.Region}:{ctx.Account}:{name}";

        // Registered before the refused create, so an accepted one is still deleted.
        DeleteTopicAtEnd(ctx, arn);
        Task<CreateTopicResponse> CreateWith(string retryPolicy) => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Tags = [new() { Key = "sim2real", Value = Check }],
            Attributes = new() { ["DeliveryPolicy"] = $$$"""{"http": {"defaultHealthyRetryPolicy": {{{retryPolicy}}}}}""" },
        });

        var got = await Refusal(() => CreateWith("""{"minDelayTarget": 120, "maxDelayTarget": 120, "numRetries": 31, "numMinDelayRetries": 31}"""));
        Ensure(got == ("InvalidParameter",
                "Invalid parameter: Attributes Reason: DeliveryPolicy: " +
                "http.defaultHealthyRetryPolicy: Total policy retry time cannot be greater than 3600 seconds"),
            $"CreateTopic with 31 retries of 120 s was refused with {Py.Repr(got)}");
        got = await Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn }));
        Ensure(got == ("NotFound", "Topic does not exist"), $"the refused CreateTopic left a readable topic: {Py.Repr(got)}");

        const string atLimit = """{"minDelayTarget": 120, "maxDelayTarget": 120, "numRetries": 30, "numMinDelayRetries": 30}""";
        var created = (await CreateWith(atLimit)).TopicArn;
        Ensure(IsArnOf(ctx, "sns", name, created), $"CreateTopic returned {Py.Repr(created)}, not an ARN for topic {Py.Repr(name)}");
        Ensure(created == arn, $"CreateTopic returned {Py.Repr(created)}, not the ARN its name gives");
        var raw = (await TopicAttributes(ctx, created)).GetValueOrDefault("DeliveryPolicy");
        Ensure(!string.IsNullOrEmpty(raw), $"the topic reports no DeliveryPolicy: {Py.Repr(raw)}");
        var stored = JsonNode.Parse(raw)!["http"]!["defaultHealthyRetryPolicy"];
        Ensure(JsonNode.DeepEquals(stored, JsonNode.Parse(atLimit)), $"30 retries of 120 s were stored as {ReprJson(stored)}");
    }
}
