// Translated from behavioral/sns/check_set_topic_attributes_cross_account_feedback_role_rejected.py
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

/// <summary>sns.set-topic-attributes-cross-account-feedback-role-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SetTopicAttributesCrossAccountFeedbackRoleRejected
{
    private const string Check = "set-topic-attributes-cross-account-feedback-role-rejected";

    /// <summary>
    /// A *FeedbackRoleArn naming a role in another account is refused as a cross-account PassRole, whatever
    /// the role's path; the same attribute naming this account's own role is accepted.
    /// </summary>
    [Test]
    [DisplayName("sns.set-topic-attributes-cross-account-feedback-role-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var iam = ctx.Iam;
        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-sns-feedback-xacct-"),
            Tags = [new SnsTag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }));

        var otherAccount = ctx.Account != "123456789012" ? "123456789012" : "123456789013";
        var foreignRole = $"arn:aws:iam::{otherAccount}:role/sim2real-behav-sns-not-ours";
        var attr = "SQSFailureFeedbackRoleArn";
        var (code, msg) = await Error(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topic,
            AttributeName = attr,
            AttributeValue = foreignRole,
        }));
        Ensure(code == "AuthorizationError", $"expected AuthorizationError, got {Py.Repr(code)}: {Py.Repr(msg)}");
        Ensure(msg == "Cross-account pass role is not allowed.", $"the cross-account refusal must carry this exact message; got {Py.Repr(msg)}");
        Ensure(
            !((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes ?? []).ContainsKey(attr),
            "a rejected cross-account SetTopicAttributes must not set the attribute");

        // Positive control: the same attribute, naming a role this check owns in this account.
        var roleName = FidelityContext.UniqueName("sim2real-behav-sns-feedback-xacct-");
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
        Ensure(got == roleArn, $"this account's own role ARN must read back verbatim; got {Py.Repr(got)}");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
}
