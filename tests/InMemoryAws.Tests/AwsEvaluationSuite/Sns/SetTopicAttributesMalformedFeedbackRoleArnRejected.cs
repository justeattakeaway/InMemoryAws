// Translated from behavioral/sns/check_set_topic_attributes_malformed_feedback_role_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using SnsTag = Amazon.SimpleNotificationService.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.set-topic-attributes-malformed-feedback-role-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SetTopicAttributesMalformedFeedbackRoleArnRejected
{
    private const string Check = "set-topic-attributes-malformed-feedback-role-arn-rejected";

    /// <summary>
    /// A *FeedbackRoleArn that is not a syntactically valid IAM role ARN is rejected with a message naming
    /// the value; a role trusted by sns.amazonaws.com is accepted and reads back.
    /// </summary>
    [Test]
    [DisplayName("sns.set-topic-attributes-malformed-feedback-role-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var iam = ctx.Iam;
        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-sns-feedback-role-"),
            Tags = [new SnsTag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }));

        var attr = "SQSSuccessFeedbackRoleArn";
        var bad = "not-an-arn";
        var (code, msg) = await Error(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topic,
            AttributeName = attr,
            AttributeValue = bad,
        }));
        Ensure(code == "InvalidParameter", $"expected InvalidParameter, got {Py.Repr(code)}: {Py.Repr(msg)}");
        Ensure(
            msg == $"Invalid parameter: {attr}: {bad} is not a valid role to allow SNS to write to Cloudwatch Logs",
            $"the rejection message must name the attribute and the malformed value verbatim; got {Py.Repr(msg)}");
        Ensure(
            !((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes ?? []).ContainsKey(attr),
            "a rejected SetTopicAttributes must not set the attribute");

        // Positive control: a role this check owns, trusted by sns.amazonaws.com.
        var roleName = FidelityContext.UniqueName("sim2real-behav-sns-feedback-role-");
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        // A just-created role is not immediately recognized for iam:PassRole (IAM propagation), so
        // the AuthorizationError is retried until a deadline capped by the remaining run time.
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? 70 : Math.Min(70, left.Value));

        while (true)
        {
            try
            {
                await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topic, AttributeName = attr, AttributeValue = roleArn });
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AuthorizationError" || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        var got = ((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes ?? []).GetValueOrDefault(attr);
        Ensure(got == roleArn, $"a valid, owned role ARN must read back verbatim; got {Py.Repr(got)}");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
}
