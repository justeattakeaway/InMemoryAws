// Translated from behavioral/sns/check_create_topic_with_an_unheld_attribute_is_refused_and_leaves_the_topic_unchanged.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.create-topic-with-an-unheld-attribute-is-refused-and-leaves-the-topic-unchanged</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTopicWithAnUnheldAttributeIsRefusedAndLeavesTheTopicUnchanged
{
    private const string Check = "create-topic-with-an-unheld-attribute-is-refused-and-leaves-the-topic-unchanged";

    /// <summary>
    /// CreateTopic on an existing name with a DisplayName the topic does not hold is refused as
    /// different attributes, and the topic keeps its empty DisplayName.
    /// </summary>
    [Test]
    [DisplayName("sns.create-topic-with-an-unheld-attribute-is-refused-and-leaves-the-topic-unchanged")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-behav-sns-unheld-");
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Tags = [new() { Key = "sim2real", Value = Check }] })).TopicArn;
        ctx.OnCleanup(SnsFidelity.Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));

        var again = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name })).TopicArn;
        Ensure(again == arn, $"an identical CreateTopic returned {Py.Repr(again)}, expected {Py.Repr(arn)}");
        var (code, message) = await SnsFidelity.Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = new() { ["DisplayName"] = "set-by-create" },
        }));
        Ensure((code, message) == ("InvalidParameter", "Invalid parameter: Attributes Reason: Topic already exists with different attributes"),
            $"CreateTopic with an attribute the topic does not hold gave {Py.Repr(code)} {Py.Repr(message)}");
        var display = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes.GetValueOrDefault("DisplayName");
        Ensure(display == "", $"the refused CreateTopic changed DisplayName to {Py.Repr(display)}");
    }
}
